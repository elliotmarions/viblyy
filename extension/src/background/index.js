/**
 * Viblyy — service worker
 *
 * In step 1 it does one thing only: finds tabs playing audio, injects
 * music-agent and sends commands to it. AI detection is wired up in step 2.
 *
 * The MV3 worker sleeps at any moment. Nothing important may live in a module
 * variable — everything that must survive lives in chrome.storage.session.
 */

import {
  initAiDetection, forgetTab, detectionStatus, noteUserSent, noteAborted, providerForTabUrl,
  noteDomGenerating, noteDomWriting, noteDomWorking, noteDomIdle, noteDomWaiting, listAiTabs, setPinnedAiTab,
  aiTabsForPicker,
} from './ai-detector.js';
import {
  initRegistryUpdates, registryInfo, musicProviderFor, aiDomains,
} from './registry.js';
import { note, noteDuck, seen, readEvents, readStats, EVENT_CODES } from './events.js';
import { tellDesktop, tellDesktopMusic, desktopAllowed, desktopStatus, desktopView, desktopSettings, openDesktop, reopenSettingsAfterReload, listenToDesktop, stopListening, tellDesktopSwitch } from './desktop.js';
import { isCallTab } from './calls.js';

const SESSION_KEY = 'vibly/session';

/**
 * The "turn down to" slider does not go to 0, and that is a product decision as much
 * as a technical one: 0 is not a duck but silence, and Viblyy already has a control for
 * silence — pause mode, which additionally does what the player expects instead of
 * letting it play on for deaf ears.
 *
 * Technically the floor removes the only route through the interface into the zero
 * trap: `chrome.tabs.query({ audible: true })` stops counting the tab only at EXACTLY
 * zero — measured in real Chromium 2026-08-20, 0.004 is still audible — and the tap's
 * `isPlaying` also only requires volume above zero. 1 % of a normal volume lands at
 * ~0.008 and therefore stays on the right side of both.
 *
 * The trap itself is fixed (`heldByPreview` in the tap, `alsoTabs` in `preview`), and
 * those fixes stand: the floor closes the route there, they remove the whole class. A
 * value can still reach 0 by a path that doesn't go through the slider — `duck()` with
 * a saved zero from an older version, for instance — and therefore the value is
 * floored on read and not only in the popup.
 */
const MIN_DUCK_VOLUME = 0.01;

const floorDuck = s => (
  typeof s.duckVolume === 'number' && s.duckVolume < MIN_DUCK_VOLUME
    ? { ...s, duckVolume: MIN_DUCK_VOLUME }
    : s
);

const DEFAULTS = {
  enabled: true,
  mode: 'duck',              // 'duck' | 'pause'

  // A proportion of the volume that is playing, not a level to lower to: 0.15 means
  // "turn down to 15 % of the current volume". See `duck()` in media-tap.js for why an
  // absolute floor doesn't work against players with a perceptual volume slider.
  duckVolume: 0.15,

  // Asymmetric on purpose, but less so than before. Going down into silence is
  // something you sink into, so it may take its time. Coming back up happens because
  // you just sent a message and want the music back — but 450 ms sounded like a switch
  // rather than a fade, especially next to the 900 on the way down. The rise is the one
  // you hear most: the ear notices sound arriving long before it notices sound leaving.
  fadeOutMs: 900,
  fadeInMs: 800,
  resumeMode: 'respect-manual',   // 'respect-manual' | 'always'
  target: 'all',             // 'all' | 'active-only'

  /*
    WHEN the music gets out of the way, which is a different question from `mode`
    above — that one is how (turn down or pause).

    'on-response-end' is what Viblyy has always done and stays the default, for new and
    existing installations alike: the drop is the notification that the answer is
    ready, which is what you want if you walked away from the screen. Existing users
    have no `duckAt` in storage and therefore take this value; nobody's behaviour
    changes by updating.

    'on-response-start' is the opposite use: you are sitting there reading as the
    answer is written, and the music is in the way for exactly that stretch. It costs
    a delayed restore — see RESTORE_DELAY_MS — because otherwise the volume rises on
    the send and falls again a fraction of a second later.

    Which one becomes the default later is a question for the numbers, not for taste:
    ducks are counted per mode in the stats.
  */
  duckAt: 'on-response-end',      // 'on-response-end' | 'on-response-start'

  // The interface's appearance: dark unless Light was chosen, as in Viblyy Desktop
  // since 2026-09-26 — see theme-init.js. It sits among the settings rather than in its
  // own key to get persistence and the message path for free; the worker itself doesn't
  // care about the value.
  theme: 'dark',             // 'light' | 'dark'
};

// ------------------------------------------------------------ state

async function getState() {
  const stored = await chrome.storage.session.get(SESSION_KEY);
  return { ...DEFAULTS, diagnostics: [], ...(stored[SESSION_KEY] ?? {}) };
}

/**
 * One change to the session state at a time.
 *
 * The same hazard as the turn state in ai-detector.js, in the file next to it, and it
 * had to be measured separately because the callers are different: eighteen of them,
 * one key, and `setState` merges over its OWN read. Two rounds that overlap therefore do
 * not merge with each other — the later write carries the earlier reader's copy of every
 * key it did not touch, and the first round's change is gone.
 *
 * What makes the collisions ordinary rather than rare is the trace. It is written on
 * nearly every action Viblyy takes, through this same function, so almost anything the
 * worker does has a second writer running alongside it.
 *
 * Measured in tools/verify-session-state-race.mjs against the version without a queue:
 * one of two diagnostics arriving during a duck was lost, and two ducks fired in one
 * tick both got past the debounce and reached the tabs twice over — rule 3 failing
 * exactly under the condition it exists for.
 *
 * `updateState` is for a change that depends on what is already there; `setState` is the
 * blind patch, and is now that same queued round with the merge done inside it. Nothing
 * that reads before it writes may use `setState` — the read has to happen in the
 * mutator, or it is reading a state the write will not be based on.
 */
let sessionQueue = Promise.resolve();

/*
  THE LAST FIFTEEN MINUTES OF THE MUSIC, for the curve in the popup — the same picture as
  the one in Viblyy Desktop's flyout, one dip per answer. Since 2026-09-26.

  Read off the state rather than told by each caller: the music is down exactly while a
  tab is held turned down or paused, and every one of the eighteen writers goes through
  `updateState`, so a dip opens and closes here whichever path moved the music. Times only
  — no tab, no service, no page — kept in `storage.session`, which Chrome keeps in memory
  and empties when it closes, and cut to the curve's fifteen minutes on every write.
*/
const DIP_WINDOW_MS = 15 * 60_000;

const isHolding = state => ((state.duckedTabs ?? []).length + (state.pausedTabs ?? []).length) > 0;

function recordDips(state, wasHolding, now = Date.now()) {
  const holding = isHolding(state);
  const dips = (state.dips ?? []).filter(d => d.end == null || now - d.end < DIP_WINDOW_MS);
  if (holding && !wasHolding) dips.push({ start: now, end: null });
  else if (!holding && wasHolding) {
    const open = dips.findLast(d => d.end == null);
    if (open) open.end = now;
  }
  state.dips = dips;
}

function updateState(mutate) {
  const next = sessionQueue.catch(() => {}).then(async () => {
    const state = await getState();
    const wasHolding = isHolding(state);
    const result = await mutate(state);
    recordDips(state, wasHolding);
    await chrome.storage.session.set({ [SESSION_KEY]: state });
    return result;
  });
  sessionQueue = next.catch(() => {});
  return next;
}

async function setState(patch) {
  return updateState(state => { Object.assign(state, patch); return state; });
}

/**
 * Keys the code owns and no interface can set.
 *
 * They ended up in storage anyway: the `settings` patch writes back the whole
 * DEFAULTS-filled object, so the first time anyone touched a button in the popup a
 * copy of the ramp lengths froze in chrome.storage.local. After that the copy beats
 * DEFAULTS forever, and a change here would not have been heard — a silent no-op of
 * the same kind as the `Math.min` duck on 2026-08-12.
 *
 * They are therefore cleared both on read (so old installations thaw) and before
 * write (so new ones don't freeze again).
 */
const CODE_OWNED = ['fadeOutMs', 'fadeInMs'];

async function readStoredSettings() {
  const stored = await chrome.storage.local.get('vibly/settings');
  const settings = { ...(stored['vibly/settings'] ?? {}) };
  for (const key of CODE_OWNED) delete settings[key];
  return settings;
}

async function persistSettings(next) {
  const clean = floorDuck({ ...next });
  for (const key of CODE_OWNED) delete clean[key];

  /*
    Only keys the settings object actually has. `patch` comes off a message, and until
    the guard on `vibly/control` a page could send one — so what landed in storage was
    whatever the last caller happened to put there, kept forever and merged over
    DEFAULTS on every read. Filtering against DEFAULTS rather than a second list means
    a new setting cannot be forgotten here: adding it above is what admits it.
  */
  for (const key of Object.keys(clean)) if (!(key in DEFAULTS)) delete clean[key];

  await chrome.storage.local.set({ 'vibly/settings': clean });
  const saved = { ...DEFAULTS, ...clean };
  // Every route to off saves here: the popup's switch and the keyboard shortcut alike.
  tellDesktopSwitch(saved.enabled);
  return saved;
}

/** The extension's own settings, as saved here. What a save starts from. */
async function ownSettings() {
  return floorDuck({ ...DEFAULTS, ...(await readStoredSettings()) });
}

/**
 * The settings in force: the extension's own, with Viblyy Desktop's over them while the
 * two are linked (desktop.js, `desktopSettings`). Every duck, restore and readout asks
 * this, so the tabs do what the app was told without a second path for it.
 *
 * The app's values are also kept as the extension's own (`onSettings`): they are one
 * choice in both products, and a choice that changed when the app closed would read as
 * the extension forgetting it.
 */
async function getSettings() {
  const own = await ownSettings();
  const fromApp = await desktopSettings().catch(() => null);
  return fromApp ? floorDuck({ ...own, ...fromApp }) : own;
}

/** What only the app may change while it is linked. The popup greys them out; this refuses them. */
const APP_OWNED = ['mode', 'duckVolume', 'duckAt'];

// ------------------------------------------------------------ music tabs

/**
 * Finds tabs that are actually playing audio right now.
 *
 * `audible` is not a sensitive field and therefore doesn't require the "tabs"
 * permission, which would have produced the install warning "Read your browsing
 * history". `url`, on the other hand, is only filled in for origins the user has
 * already granted us host permission for — which suits us: we never see addresses to
 */
async function findAudibleTabs() {
  let tabs = [];
  try {
    tabs = await chrome.tabs.query({ audible: true, muted: false });
  } catch (e) {
    log('could not list tabs', e);
    return { granted: [], blocked: [] };
  }

  // If host permission for a tab is missing, Chrome hides its url. That is the
  // difference between "nothing is playing" and "something is playing but we may not
  // touch it" — and the two cases must not look the same. Otherwise the user reads
  // "no music found" and never learns it is only about access.
  const granted = [], blocked = [];
  for (const t of tabs) {
    if (t.id == null) continue;
    // A call is people talking, not music: never ours to turn down (calls.js).
    if (t.url && isCallTab(t.url)) continue;
    if (t.url && /^https?:/.test(t.url)) granted.push(t);
    else blocked.push(t);
  }
  return { granted, blocked };
}

/**
 * Injects the agent. Idempotent — the agent itself refuses a double install, so it is
 * harmless to call it on every command instead of tracking which tabs already have it.
 * Tracking would not have survived the worker sleeping anyway.
 */
async function ensureAgent(tabId) {
  try {
    // The tap first: it has to exist before the bridge starts sending commands.
    await chrome.scripting.executeScript({
      target: { tabId, allFrames: true },
      files: ['src/content/media-tap.js'],
      world: 'MAIN',
    });
    await chrome.scripting.executeScript({
      target: { tabId, allFrames: true },
      files: ['src/content/music-agent.js'],
    });
    return true;
  } catch (e) {
    // Missing host permission, a chrome:// page, or a tab that just closed.
    // Rule 4: log quietly, do nothing.
    log(`could not inject into tab ${tabId}`, e?.message ?? e);
    return false;
  }
}

const TAP_ID = 'vibly-media-tap';
const BRIDGE_ID = 'vibly-music-agent';
const SENSOR_ID = 'vibly-ai-sensor';

/**
 * Registers the tap to run at document_start on every allowed origin.
 *
 * Injecting after the fact isn't enough: if we patch the prototypes only once the page
 * has already created its audio element, we don't catch it until the page happens to
 * touch it again. At document_start we are in place before anything the page does.
 *
 * Serialised. The function is called from five places — worker start, onInstalled,
 * onStartup and both permissions events — and at least two of them coincide as a rule,
 * because granting an origin wakes the worker. Two concurrent rounds read the same
 * empty list and both register, whereupon the second dies on "Duplicate script ID".
 * The queue makes that impossible. `catch` before `then` so a failed round doesn't
 * block the queue forever.
 */
let queue = Promise.resolve();

function syncRegisteredScripts() {
  queue = queue.catch(() => {}).then(syncNow);
  return queue;
}

async function syncNow() {
  const { origins } = await chrome.permissions.getAll();

  // Every granted origin is a site the user asked Viblyy to reach, so every one of them
  // is a site to inject into. That was not true while the loopback origin was in the
  // list: it was granted to reach the desktop app rather than to be scripted, and it
  // had to be filtered out or every local dev server would have got our content
  // scripts. Nothing is granted for a non-injection purpose any more.
  const matches = origins ?? [];

  // Only unregister what actually exists.
  //
  // unregisterContentScripts is atomic: list an ID that doesn't exist and it throws and
  // removes nothing. Then the following registration crashes on duplicates, both errors
  // are swallowed, and the old scripts stay. The net effect is that every NEW content
  // script file is never registered — silently, and the same for every future file.
  //
  try {
    const existing = await chrome.scripting.getRegisteredContentScripts();
    const ours = existing.filter(s => [TAP_ID, BRIDGE_ID, SENSOR_ID].includes(s.id)).map(s => s.id);
    if (ours.length) await chrome.scripting.unregisterContentScripts({ ids: ours });
  } catch (e) {
    log('could not unregister previous content scripts', e?.message ?? e);
  }

  if (!matches.length) return;

  try {
    await chrome.scripting.registerContentScripts([
      {
        id: TAP_ID,
        matches,
        js: ['src/content/media-tap.js'],
        runAt: 'document_start',
        world: 'MAIN',
        allFrames: true,
        persistAcrossSessions: true,
      },
      {
        id: BRIDGE_ID,
        matches,
        js: ['src/content/music-agent.js'],
        runAt: 'document_start',
        allFrames: true,
        persistAcrossSessions: true,
      },
      {
        id: SENSOR_ID,
        matches,
        js: ['src/content/ai-sensor.js'],
        // document_idle: the composer field doesn't exist at document_start, and the
        // sensor only needs to be in place before the user can start typing.
        runAt: 'document_idle',
        allFrames: false,
        persistAcrossSessions: true,
      },
    ]);
    log(`content scripts registered for ${matches.length} origin(s)`);
  } catch (e) {
    log('could not register content scripts', e?.message ?? e);
  }
}

/**
 * Chrome does not re-inject content scripts into open tabs when the extension is
 * updated, and `registerContentScripts` above only applies to future navigations. So
 * every open AI tab was left with an orphaned sensor whose every `sendMessage` throws
 * `Extension context invalidated`, and stayed that way until the user happened to
 * reload it. The only signal was a warning in the page console — see
 * [The extension reloaded after the page gives a deaf sensor](../../../docs/architecture.md).
 *
 * The music side never had the problem: `ensureAgent` injects before every command,
 * idempotently. The sensor has no command to hang off, so it gets the same treatment
 * once per update instead.
 *
 * **That this can work at all is measured, not reasoned.** The sensor opens with
 * `if (window.__viblyAiSensor) return`, and had a reloaded extension re-entered the
 * same isolated world, the flag left by the orphan would have blocked every
 * re-injection — a fix that looks done and does nothing. A reloaded extension gets a
 * FRESH world; `tools/probe-sensor-reinjection.mjs` asks a real Chromium rather than
 * the documentation.
 */
const SENSOR_BOOT_KEY = 'vibly/sensor-reinjected';

async function reinjectSensor() {
  // Once per load of the extension, on the same marker principle as the sweep above:
  // `storage.session` is emptied by a reload and survives the worker merely sleeping.
  // Hanging this on `onInstalled` alone would be the obvious alternative and is the
  // weaker one for the same reason given at BOOT_KEY — and injecting on every wake
  // instead would mean an executeScript per AI tab every time MV3 feels like it.
  const stored = await chrome.storage.session.get(SENSOR_BOOT_KEY);
  if (stored[SENSOR_BOOT_KEY]) return { injected: 0 };

  const { tabs } = await listAiTabs();

  // NOT spent on an empty list, and that is the whole difference between a pass that
  // works and one that looks like it does. Measured 2026-08-26: at the instant the new
  // worker runs this, `tabs.query` can still answer with nothing, and half a second
  // later it answers with the tab. Marking first — as the sweep does — burned the one
  // chance against an empty room, and the tab stayed deaf with the marker saying the
  // repair was done.
  //
  // Leaving it unspent costs one `tabs.query` per worker wake for a user with no AI tab
  // open, and nothing else.
  if (!tabs.length) return { injected: 0 };

  let injected = 0;
  for (const tab of tabs) {
    try {
      await chrome.scripting.executeScript({
        // `allFrames` belongs INSIDE target here. It sits at the top level in
        // registerContentScripts above, and mirroring that shape instead of
        // ensureAgent's threw `Unexpected property: 'allFrames'` on every tab — caught
        // by the quiet catch below and therefore invisible. The pass ran, logged
        // nothing anyone read, and repaired not one tab.
        target: { tabId: tab.id, allFrames: false },
        files: ['src/content/ai-sensor.js'],
      });
      injected++;
    } catch (e) {
      // Rule 4: a tab that just closed, or a page we may not touch. Quietly.
      log(`could not re-inject the sensor into tab ${tab.id}`, e?.message ?? e);
    }
  }

  // Marked after the work, not before. The sweep marks first because two rounds
  // restoring a volume at once is a real fault; injecting twice is not — the sensor's
  // own `if (window.__viblyAiSensor) return` makes the second one a no-op. Here the
  // greater risk is the opposite one: spending the mark on a round that did nothing.
  await chrome.storage.session.set({ [SENSOR_BOOT_KEY]: Date.now() });

  log(`sensor re-injected into ${injected} of ${tabs.length} AI tab(s)`);
  return { injected };
}

chrome.runtime.onInstalled.addListener(syncRegisteredScripts);
// Two triggers, one mark. onInstalled is what fires on a real update from the store;
// the call at the bottom of this file is what covers a browser start. Whichever gets
// there while the tabs are visible does the work, and the mark keeps the other quiet.
chrome.runtime.onInstalled.addListener(reinjectSensor);
chrome.runtime.onStartup.addListener(syncRegisteredScripts);
chrome.permissions.onAdded.addListener(syncRegisteredScripts);
chrome.permissions.onRemoved.addListener(syncRegisteredScripts);
// The switch for Viblyy Desktop is the permission itself (desktop.js). Turned on, the
// worker is reloaded before it can use it, and the port opens at that start.
chrome.permissions.onRemoved.addListener(({ permissions = [] }) => {
  if (permissions.includes('nativeMessaging')) stopListening();
});

async function command(tabId, payload) {
  try {
    return await chrome.tabs.sendMessage(tabId, { channel: 'vibly/music-cmd', ...payload });
  } catch (e) {
    trace(`the command did not reach tab ${tabId}: ${e?.message ?? e}`);
    return null;
  }
}

/**
 * Runs a command against every audible tab and collects the answers.
 *
 * Always tries to talk first and inject second. Previously executeScript ran twice per
 * tab before every command, which was waste in the normal case — the content scripts
 * are registered at document_start these days — and immediately noticeable when the
 * volume slider sends dozens of commands a second.
 */
/**
 * A paused tab makes no sound, and `audible: true` therefore never finds it again.
 * Pause mode becomes a one-way street if we only ask Chrome what is playing right now:
 * the music stops when the answer is done and never comes back, because `resume` is
 * sent to a list the pause itself emptied. Ducking escapes that only because a turned
 * down tab is still audible.
 *
 * Pause mode therefore carries its own tabs. They are looked up afresh rather than
 * trusting what we saved: a tab may have closed, and `url` is only filled in for
 * origins we have host permission to — the same rule as in findAudibleTabs.
 */
async function withPausedTabs(granted, ids) {
  if (!ids.length) return granted;

  const tabs = [...granted];
  const seen = new Set(granted.map(t => t.id));
  for (const id of ids) {
    if (seen.has(id)) continue;
    try {
      const tab = await chrome.tabs.get(id);
      if (tab?.url && /^https?:/.test(tab.url)) { tabs.push(tab); seen.add(id); }
    } catch { /* the tab no longer exists — rule 4 */ }
  }
  return tabs;
}

async function broadcast(payload, alsoTabs = []) {
  const { granted, blocked } = await findAudibleTabs();
  const results = [];
  for (const tab of await withPausedTabs(granted, alsoTabs)) {
    const forTab = await withProviderOptions(payload, tab);
    let res = await command(tab.id, forTab);
    if (res === null && await ensureAgent(tab.id)) {
      res = await command(tab.id, forTab);
    }
    if (res) results.push({ tabId: tab.id, origin: safeOrigin(tab.url), ...res });
  }

  // A status request is a question, not an action. Logging "no tab is playing audio"
  // made a reading indistinguishable from a failed duck — and since `viblyStatus()` goes
  // through the same path, debugging something else entirely looked like a music bug.
  // The silence here is therefore not cosmetic: the line claimed something about a
  // command that was never given.
  if (!results.length && payload.cmd !== 'status') {
    if (blocked.length) {
      log(`${blocked.length} tab(s) are playing audio but Vibly has no access to them. ` +
          `Open the settings and allow the service: chrome-extension://${chrome.runtime.id}/src/ui/options.html`);
    } else {
      log('no tab is playing audio');
    }
  }
  return results;
}

/**
 * Adds provider-specific values to a command.
 *
 * Knowledge about individual players belongs in the registry, not as constants in the
 * tap. `reassertWhileDucked` exists because www.youtube.com writes back its own saved
 * volume value after a duck — see the note in the registry entry — and that guard must
 * never apply to players that behave, because it means the tap takes the volume back
 * without looking at the value it landed on.
 *
 * Only `duck` carries the value. That is where the tap starts watching the element, and
 * sending it on restore would have set a flag nothing is going to use.
 */
async function withProviderOptions(payload, tab) {
  if (payload.cmd !== 'duck') return payload;
  try {
    const provider = await musicProviderFor(tab.url);
    if (provider?.reassertWhileDucked !== true) return payload;
    return { ...payload, reassertWhileDucked: true };
  } catch (e) {
    // Rule 4: the registry must never be able to stop a duck.
    log('could not read provider settings', e?.message ?? e);
    return payload;
  }
}

function safeOrigin(url) {
  try { return new URL(url).origin; } catch { return null; }
}

/**
 * A provider id as the domain a person recognises — `claude` → `claude.ai`.
 *
 * The report speaks in domains, because that is what the user can check against what
 * they had open. An id is our word for it, and an unresolvable one is left out rather
 * than guessed at: an empty detail column reads as "no service behind this line", which
 * is exactly what a manual duck from the popup is.
 */
async function hostForProvider(providerId) {
  if (!providerId) return '';
  try {
    return (await aiDomains()).find(d => d.ids.includes(providerId))?.host ?? '';
  } catch {
    return '';   // rule 4 — a log line is never worth an exception
  }
}

/**
 * Writes one line about a provider, and gets out of the way.
 *
 * Deliberately not `async`: the caller is a duck or a restore, and neither may wait for
 * a registry lookup and a storage write to find out what to call the service. The
 * lookup is memoised and the write is queued, so the line still lands in order — it
 * just lands after the music has already moved.
 */
function noteFor(code, providerId) {
  hostForProvider(providerId).then(host => note(code, host)).catch(() => {});
}

// ------------------------------------------------------------ public operations

/**
 * `source` is the provider whose turn ended, and it is written in the same `setState`
 * as the tabs it ducked.
 *
 * It exists because the popup cannot work it out afterwards. `duckedTabs` holds music
 * tab ids and says nothing about the cause, so the sub-line named `controllingTabId`
 * instead — which is the tab driving *now*, not the one that finished. Switch AI tab
 * while the music is down and the line credited the wrong service.
 *
 * Written together with the tabs, and cleared together with them, because the two must
 * never disagree: an attribution outliving its duck would name a turn that is over.
 * Null for the manual routes — `viblyDuck` and the popup's own command have no turn
 * behind them, and the popup then says nothing rather than guessing.
 */
/**
 * `mode` overrides the setting for one duck: Viblyy Desktop sends its own "What to do"
 * with the ducks it decides, so a tab follows the choice made in the app for Claude
 * Desktop and Claude Code. The restore needs no such thing — it takes back what the state
 * says was done, paused tabs and ducked tabs alike.
 */
async function duck(source = null, mode = null) {
  const s = await getSettings();
  if (!s.enabled) return [];

  if ((mode ?? s.mode) === 'pause') {
    const results = await broadcast({ cmd: 'pause' });

    // The only trail back to the tabs — see withPausedTabs. Only those that actually had
    // something to pause: a tab that was already stopped is not ours to start.
    await recordHeld('pausedTabs', results, source);

    // Pause mode counts as a duck in the report. The user asked for the music to get out
    // of the way and it did; which of the two mechanisms did it is a setting, and the
    // setting is on the line above in the same blob.
    noteDuck(s.duckAt);
    noteFor('duck', source);
    playingToDesktop();
    return results;
  }

  // `duckVolume` is a proportion of the tab's current volume, not an absolute floor.
  // The distinction mattered while a second layer read the same number the other way;
  // one reading is now the only reading.
  const results = await broadcast({ cmd: 'duck', volume: s.duckVolume, fadeMs: s.fadeOutMs });

  // The same trap as the pause and the preview, and the only one of the three that went
  // undetected: a tab we ducked can fall below Chrome's threshold for `audible`, and
  // then `restore` won't find it again. The risk grows with how deeply the user ducks —
  // at duckVolume 0 it is certain. The tabs are therefore recorded when we duck them.
  await recordHeld('duckedTabs', results, source);

  // Neither call is awaited, here or anywhere else the log is written: a duck that
  // waited for storage would be a duck that arrives late, and the log exists to explain
  // the music, never to hold it up.
  noteDuck(s.duckAt);
  noteFor('duck', source);
  playingToDesktop();
  return results;
}

/**
 * Adds the tabs a duck took to the record of what Viblyy holds, and names its cause.
 *
 * ADDED, NOT WRITTEN OVER. Until 2026-10-07 each duck wrote the list as the tabs IT had
 * affected, and a duck that arrives while the music is already down affects none: the tap
 * skips an element it holds, and a paused element is not playing. So a second duck wrote
 * an empty list over the first one's. In pause mode that list is the only way back to the
 * tab — a paused tab is not `audible` — so the next send resumed nothing and the music
 * stayed paused until someone pressed play. One way there: Pause, "As it arrives", and the
 * stop button pressed while the answer is being written, which `onIdle` carries out as a
 * duck. Turn-down mode lost its list the same way and was saved only by a tab at 15 %
 * still being audible. Measured in tools/verify-second-duck-keeps-the-pause.mjs.
 *
 * The read is inside the write, as everywhere a list is built from what is already there
 * (`updateState`). `restore` and `releaseAll` are what take ids out again.
 */
function recordHeld(list, results, source) {
  const taken = results.filter(r => r.affected > 0).map(r => r.tabId);
  return updateState(state => {
    state[list] = [...new Set([...(state[list] ?? []), ...taken])];
    state.duckedBy = source;
  });
}

/**
 * What plays in the tabs, by the names a person reads, to Viblyy Desktop's window
 * (desktop.js, `tellDesktopMusic`). Not awaited, like the log: the music never waits for it.
 *
 * WHEN IT STARTS, NOT WHEN IT IS TURNED DOWN. Until 2026-10-13 this ran at a duck and named
 * the tabs the duck had moved, so the app's window named a program the moment it played
 * and a tab only after the first answer (Elliot: "om det är YouTube så står det YouTube").
 * It is now called wherever the picture can change — a tab starts or stops, closes, a site
 * is allowed, the app links, a duck — and says something only when the names differ from
 * the last ones told.
 *
 * What plays is what a duck would take: the audible tabs Viblyy may see into, calls left
 * out (`findAudibleTabs`), and the tabs it holds down. Those are part of it because a
 * paused tab is silent to Chrome, and so is one turned far enough down; without them the
 * name would go the moment the music went down, which is when the window shows it.
 *
 * One at a time, in the order asked: two changes close together would otherwise race, and
 * the older picture could be the one told last.
 */
let toldPlaying = null;
let tellingPlaying = Promise.resolve();

function playingToDesktop({ again = false } = {}) {
  tellingPlaying = tellingPlaying.then(async () => {
    // Not linked, nothing is named, no page is asked and no icon is read: the privacy page
    // promises it.
    if (!(await desktopAllowed())) { toldPlaying = null; return; }
    if (again) toldPlaying = null;

    const playing = (await getSettings()).enabled ? await tabsPlaying() : [];
    const names = [];
    let first = null;
    for (const tab of playing) {
      const name = await nameOfTab(tab);
      if (!name || names.includes(name)) continue;
      names.push(name);
      first ??= tab.id;
    }

    const picture = JSON.stringify(names);
    if (picture === toldPlaying) return;
    toldPlaying = picture;
    tellDesktopMusic(names, first == null ? null : await faviconOf(first));
  }).catch(() => {});
}

/** The audible tabs a duck would take, then the ones Viblyy holds down that Chrome no longer hears. */
async function tabsPlaying() {
  const { granted } = await findAudibleTabs();
  const { duckedTabs = [], pausedTabs = [] } = await getState();
  const playing = [...granted];
  for (const id of new Set([...duckedTabs, ...pausedTabs])) {
    if (playing.some(t => t.id === id)) continue;
    try {
      const tab = await chrome.tabs.get(id);
      if (tab?.url && /^https?:/.test(tab.url) && !isCallTab(tab.url)) playing.push(tab);
    } catch { /* closed: `onRemoved` takes it out of the record */ }
  }
  return playing;
}

/** As long as a line in the app's window holds (NativeHost.NamesOf drops a longer one). */
const MAX_SITE_NAME = 40;

/**
 * What each site calls itself, kept for as long as the worker runs: a tab that starts and
 * stops all evening is asked once. Null is kept too, for a page that names nothing.
 */
const siteNames = new Map();

/**
 * The name a person knows the tab's site by: the registry's label (`YouTube`), else what the
 * site calls itself, else its host. Never the page's title and never its address.
 */
async function nameOfTab(tab) {
  const provider = await musicProviderFor(tab.url).catch(() => null);
  if (provider?.label) return provider.label;
  let origin, host;
  try {
    const url = new URL(tab.url);
    origin = url.origin;
    host = url.hostname.replace(/^www\./, '');
  } catch {
    return null;   // not a url we can read
  }
  if (!siteNames.has(origin)) siteNames.set(origin, await siteNameOf(tab.id));
  return siteNames.get(origin) ?? host;
}

/**
 * What a site outside the registry calls itself: `og:site_name`, else `application-name`.
 * "SVT Play" where the host says `svtplay.se` (2026-10-13). It is the site's name for
 * itself, the same on every one of its pages, and says nothing of what is watched there.
 *
 * The page chose the text, and it lands in another program's window: one line, no control
 * characters, and a name longer than the window holds is not a name, so the host stands.
 */
async function siteNameOf(tabId) {
  try {
    const [{ result } = {}] = await chrome.scripting.executeScript({
      target: { tabId },
      func: () =>
        document.querySelector('meta[property="og:site_name"]')?.content
        ?? document.querySelector('meta[name="application-name"]')?.content
        ?? null,
    });
    if (typeof result !== 'string') return null;
    // eslint-disable-next-line no-control-regex
    const name = result.replace(/[\u0000-\u001f\u007f]/g, ' ').replace(/\s+/g, ' ').trim();
    return name.length > 0 && name.length <= MAX_SITE_NAME ? name : null;
  } catch {
    return null;   // rule 4: a name is never worth an exception
  }
}

// A tab started or stopped, was muted, or closed; a site was allowed or taken back.
// `audible` and `mutedInfo` arrive for every tab, with or without the address.
chrome.tabs.onUpdated.addListener((_tabId, changeInfo) => {
  if ('audible' in changeInfo || 'mutedInfo' in changeInfo) playingToDesktop();
});
chrome.tabs.onRemoved.addListener(() => playingToDesktop());
chrome.permissions.onAdded.addListener(() => playingToDesktop());
chrome.permissions.onRemoved.addListener(() => playingToDesktop());

/** Larger than this, as a data URL, and the icon stays behind (Signal.MaxIcon in the app). */
const MAX_ICON = 12 * 1024;

/**
 * A tab's favicon as a data URL, from Chrome's own favicon cache (`_favicon`, the `favicon`
 * permission): nothing is fetched from the site. The page's URL is only the key into the
 * cache and goes nowhere; what leaves is the picture. Null when Chrome has none or it is
 * too large — the app then shows its music note.
 */
async function faviconOf(tabId) {
  try {
    const tab = await chrome.tabs.get(tabId);
    if (!tab?.url || !/^https?:/.test(tab.url)) return null;
    const url = new URL(chrome.runtime.getURL('/_favicon/'));
    url.searchParams.set('pageUrl', tab.url);
    url.searchParams.set('size', '32');
    const res = await fetch(url.toString());
    if (!res.ok) return null;
    const type = res.headers.get('content-type') || 'image/png';
    if (!type.startsWith('image/')) return null;
    const bytes = new Uint8Array(await res.arrayBuffer());
    let binary = '';
    for (const b of bytes) binary += String.fromCharCode(b);
    const data = `data:${type};base64,${btoa(binary)}`;
    return data.length <= MAX_ICON ? data : null;
  } catch {
    return null;   // rule 4: a missing icon is never worth an exception
  }
}

/**
 * Live preview from the slider in the popup.
 *
 * Its own function rather than inlined in the message listener, for the same reason
 * `viblyDuck` and `viblyRestore` exist: the preview path must be runnable from the
 * worker's console without the popup. Otherwise "the slider is wrong" cannot be told
 * from "the popup sends nothing", and that difference cost four debugging rounds 2026-08-15.
 */
let previewsSinceRelease = 0;
let previewsMissed = 0;

async function preview(volume) {
  previewsSinceRelease++;

  // The preview destroys its own search: a tab dragged below Chrome's threshold is no
  // longer `audible`. The bookkeeping existed for the release's sake, but the trap
  // springs mid-drag already — the next preview in the same drag searches a list the
  // drag just emptied, and the music doesn't come back up with it.
  //
  // Measured in real Chromium 2026-08-20: the flag lingers a good second after the
  // volume reaches zero and then flips. A drag that pauses at the bottom crosses that
  // line with room to spare, and `broadcast` then answers with an empty list.
  const { previewTabs = [] } = await getState();
  const results = await broadcast({ cmd: 'preview', volume }, previewTabs);

  // One line per preview would have drowned the log — they arrive one per animation
  // frame. That one of them found no recipient is exactly what the release line needs.
  if (!results.length) previewsMissed++;

  const ids = [...new Set([...previewTabs, ...results.map(r => r.tabId)])];
  if (ids.length !== previewTabs.length) await setState({ previewTabs: ids });
  return results;
}

/**
 * The slider was released. Does not go through `restore()`: that asks for the mode and
 * resumeMode, and a finished preview is neither a duck being taken back nor a pause
 * being released. It only hands back what it borrowed, per element.
 */
async function previewEnd() {
  const s = await getSettings();
  const { previewTabs = [] } = await getState();
  const results = await broadcast({ cmd: 'preview-end', fadeMs: s.fadeInMs }, previewTabs);

  // One line per release, and it answers the whole decision tree. If the line is absent
  // entirely, the release never arrived — then the popup died before it could send. If
  // it says 0 tab(s), broadcast found no recipient. If it says 0 elements, the command
  // arrived and the tap chose to do nothing. Three different failures that sound alike.
  const elements = results.reduce((n, r) => n + (r.affected ?? 0), 0);
  trace(`release after ${previewsSinceRelease} preview(s)` +
        `${previewsMissed ? ` (${previewsMissed} without a recipient)` : ''}: ` +
        `${results.length} tab(s), ${elements} element(s) restored`);
  previewsSinceRelease = 0;
  previewsMissed = 0;

  // Cleared whatever the outcome, for the same reason as pausedTabs: a preview we could
  // not end must not linger as a debt we pay forever.
  if (previewTabs.length) await setState({ previewTabs: [] });
  return results;
}

/**
 * Viblyy is turned off: hand back what we hold, don't touch what the user owns.
 *
 * Without this path a running duck stays when Viblyy is switched off. `restore()` begins
 * with `if (!s.enabled) return []`, and nothing listens for the setting changing — the
 * sweep that would have rescued it only runs at load. The music therefore stayed at the
 * ducked level until the user switched Viblyy back on and sent a message, or turned the
 * volume up by hand.
 *
 * Why not reuse `restore()`: it asks for `resumeMode`, and `always` would have taken
 * back even music the user paused themselves. Turning Viblyy off is cleaning up our own,
 * not an action Viblyy performs on the user's music — the same reason `sweepStrandedTabs`
 * hardcodes `respect-manual`. Both commands are sent for the same reason as in
 * `restore()`: a duck may have ended as a pause when the player refused to be lowered,
 * and the volume path doesn't reach there.
 */
async function releaseAll() {
  const s = await getSettings();

  const { duckedTabs = [], pausedTabs = [], duckedBy = null } = await getState();
  const held = [...new Set([...duckedTabs, ...pausedTabs])];

  let affected = 0;
  for (const payload of [
    { cmd: 'restore', fadeMs: s.fadeInMs, mode: 'respect-manual' },
    { cmd: 'resume', mode: 'respect-manual' },
  ]) {
    const results = await broadcast(payload, held);
    affected += results.reduce((n, r) => n + (r.affected ?? 0), 0);
  }

  // Cleared whatever the outcome, for the same reason as in `restore()`: a duck we could
  // not take back must not linger as a debt we keep trying to pay.
  // `duckedBy` is in the guard as well as the patch: a duck that reached no tab still
  // recorded its cause, and an attribution outliving its duck names a turn that is over.
  if (held.length || duckedBy != null) {
    noteFor('restore', duckedBy);
    await setState({ duckedTabs: [], pausedTabs: [], duckedBy: null });
  }

  toDesktop('release', duckedBy);
  trace(`Vibly off: ${affected} element(s) back in ${held.length} recorded tab(s)`);
  return { affected, held: held.length };
}

/**
 * The mode decides how the music gets out of the way. It does not decide what is taken
 * back — that is whatever was actually done, and it may have been done under the other
 * mode.
 *
 * Switch from Turn Down to Pause while the music is down, and the duck is still recorded
 * in `duckedTabs`. The pause branch used to send `resume` to `pausedTabs` alone — empty,
 * since nothing was paused — so the first send after the switch raised nothing. The
 * answer then paused the tab where it sat, at the ducked level, and only the second send
 * brought it back. Reported 2026-09-10. The opposite switch already worked, because the
 * duck branch has taken back `pausedTabs` ever since the fallback to pausing existed.
 *
 * So both lists are taken back under both modes. The list the current mode uses is
 * broadcast as before — to the audible tabs as well as the recorded ones — and the other
 * only when something is recorded in it: a send in pause mode must not start sending
 * volume commands to every tab that happens to be playing.
 */
async function restore() {
  const s = await getSettings();
  if (!s.enabled) return [];

  const pause = s.mode === 'pause';
  const { duckedTabs = [], pausedTabs = [], duckedBy = null } = await getState();

  const raised = !pause || duckedTabs.length
    ? await broadcast({ cmd: 'restore', fadeMs: s.fadeInMs, mode: s.resumeMode }, duckedTabs)
    : [];
  const resumed = pause || pausedTabs.length
    ? await broadcast({ cmd: 'resume', mode: s.resumeMode }, pausedTabs)
    : [];

  // Cleared whatever the outcome: a duck or a pause we could not take back must not
  // linger as a debt we keep trying to pay. The attribution goes with it — it belongs to
  // the turn that has just been undone, and the pair is what carries the meaning in a
  // report: a duck with no restore under it is the complaint "the music stayed down".
  //
  // Only the ids handled here are removed. A fallback pause landing while the broadcasts
  // ran is a new debt, not this one, and a blanket clear would have forgotten it.
  if (duckedTabs.length || pausedTabs.length || duckedBy != null) {
    noteFor('restore', duckedBy);
    await updateState(state => {
      state.duckedTabs = (state.duckedTabs ?? []).filter(id => !duckedTabs.includes(id));
      state.pausedTabs = (state.pausedTabs ?? []).filter(id => !pausedTabs.includes(id));
      state.duckedBy = null;
    });
  }
  return pause ? resumed : raised;
}

// ------------------------------------------------------------- after a reload

/**
 * Takes back ducks that were left standing when the extension was reloaded.
 *
 * Reloading an unpacked extension disconnects the content scripts already sitting in
 * open tabs, and the worker starts with an empty memory. No turn therefore ends, no
 * `restore` is sent, and a duck in progress is left standing — the music strands where
 * it is until the user drags the player's slider up themselves.
 *
 * Measured in real Chromium 2026-08-20 with `tools/probe-extension-reload.mjs`:
 *
 *   before reload:  volume 0.12, volumeBeforeDuck 0.80, duckedByUs true
 *   after reload:   the old bridge answers `Could not establish connection`, but the
 *                   tap in MAIN world lives on with exactly the same three values —
 *                   and a `restore` after fresh injection takes the music to 0.80
 *
 * That contradicts what the README claimed until today ("the new tap is empty"). MAIN
 * world is the page's own world and has no extension context to invalidate, so the tap
 * survives the reload with its whole memory. It only becomes unreachable until the
 * bridge is injected again. The value to go back to was there all along — what was
 * missing was someone to ask for it.
 *
 * Why we sweep instead of letting the next `duck` sort it out: the next duck only comes
 * when the user sends the next message, and `duck()` skips elements that are already
 * ducked. Until then the music sounds wrong, and it was that experience which cost
 * several debugging rounds 2026-08-15 — every attempt began with the music down from
 * the previous attempt.
 *
 * `respect-manual` in both commands: the tap then only touches elements it ducked or
 * paused itself. Elements the user owns are left alone, even when the sweep happens to
 * pass over their tab. For the same reason the sweep doesn't ask for `enabled` — it is
 * cleaning up our own, not an action Viblyy performs on the user's music.
 */
async function sweepStrandedTabs() {
  let tabs = [];
  try {
    tabs = await chrome.tabs.query({});
  } catch (e) {
    log('could not look for stranded ducks', e?.message ?? e);
    return { swept: 0, affected: 0 };
  }

  const s = await getSettings();
  let swept = 0, affected = 0;

  for (const tab of tabs) {
    // `url` is only filled in for origins we have host permission to — the same rule as
    // in findAudibleTabs, and the same limit on what we may touch. The sweep cannot go
    // by `audible`: a tab ducked to zero makes no sound, and a paused tab never does.
    if (tab.id == null || !tab.url || !/^https?:/.test(tab.url)) continue;

    // A discarded tab has no page left that plays. Injecting into it would have woken it
    // back to life for nothing.
    if (tab.discarded) continue;

    // Injection first, not talk first. After a reload the bridge in every open tab is
    // orphaned, so `command` would have answered null for all of them anyway.
    if (!await ensureAgent(tab.id)) continue;
    swept++;

    for (const payload of [
      { cmd: 'restore', fadeMs: s.fadeInMs, mode: 'respect-manual' },
      // A duck may have ended as a pause: the fallback pauses the tab when the player
      // refuses to be lowered. The volume path above doesn't reach there — a paused
      // element has the right volume and still doesn't play. Same pair as in `restore()`.
      { cmd: 'resume', mode: 'respect-manual' },
    ]) {
      const res = await command(tab.id, payload);
      affected += res?.affected ?? 0;
    }
  }

  // One line per load, always — even zero. It answers the whole decision tree: if the
  // line is absent the sweep never started, if it says 0 tab(s) we were not allowed to
  // touch any, and if it says 0 elements the command arrived and the tap had nothing to
  // hand back. The same lesson as the log line in `previewEnd`: three failures alike.
  trace(`sweep after reload: ${affected} element(s) back in ${swept} tab(s)`);
  return { swept, affected };
}

/**
 * The sweep should happen once per load of the extension, not every time the worker wakes.
 *
 * The marker lives in `chrome.storage.session`, because that is the only storage with
 * exactly that lifetime: measured 2026-08-20 in the same test as above,
 * `chrome.storage.session` is emptied after a reload while `chrome.storage.local`
 * remains. Sleep does not empty it — the whole `duckedTabs` bookkeeping rests on that.
 *
 * `chrome.runtime.onInstalled` would be the obvious alternative and did indeed fire
 * with `reason: "update"` in the test. But it doesn't fire at browser start, and the
 * reason to sweep is not that an install reason occurred but that the memory is empty
 * while the pages kept playing. The marker says exactly that, and says it without us
 * having to trust what reason Chrome chooses to call a reload.
 */
const BOOT_KEY = 'vibly/booted';

async function recoverAfterReload() {
  const stored = await chrome.storage.session.get(BOOT_KEY);
  if (stored[BOOT_KEY]) return { swept: 0, affected: 0 };

  // Written before the sweep, not after: two rounds must never sweep at the same time.
  await chrome.storage.session.set({ [BOOT_KEY]: Date.now() });
  return sweepStrandedTabs();
}

/**
 * The tab the popup was opened on, when it plays on a site Viblyy is not allowed on yet.
 *
 * ALLOW ON THIS SITE, since 1.1.0. A site outside the manifest used to be a dead end: the
 * popup said something was playing that Viblyy could not reach, and its button opened a
 * settings page whose field for adding a site had been parked before the first release.
 * Now the popup offers the site itself, and Chrome asks once (`optional_host_permissions`).
 *
 * The host is known only because the popup was opened: `activeTab` lets Viblyy read the
 * address of the tab it was clicked on, and no other. That is why a blocked tab in the
 * background is not offered by name — the popup can only take the person there, and the
 * offer appears when they open Viblyy on it. `allowed` is the lasting grant, not
 * `activeTab`'s, which ends when the tab navigates. A call site is never offered
 * (calls.js). Nothing here is logged or stored.
 *
 * THE NAME AND THE GRANT SAY THE SAME SITE. The button reads "Allow on svtplay.se", so a
 * `www.` host asks for `*://*.svtplay.se/*`: the site without www, with www, and its other
 * subdomains, which is what the name promises. A host without www is asked for exactly.
 * `allowed` asks about the tab's own host, so a grant made before 1.1.0 for the exact
 * `www.` host still counts and the site is not offered twice.
 */
async function activeSite() {
  try {
    const [tab] = await chrome.tabs.query({ active: true, lastFocusedWindow: true });
    if (!tab?.url || !/^https?:/.test(tab.url)) return null;
    const host = new URL(tab.url).hostname;
    const name = host.replace(/^www\./, '');
    return {
      tabId: tab.id,
      host,
      name,
      pattern: name === host ? `*://${host}/*` : `*://*.${name}/*`,
      audible: tab.audible === true,
      call: isCallTab(tab.url),
      allowed: await chrome.permissions.contains({ origins: [`*://${host}/*`] }),
    };
  } catch {
    return null;   // rule 4
  }
}

async function status() {
  const { granted, blocked } = await findAudibleTabs();
  const perTab = await broadcast({ cmd: 'status' });
  return {
    settings: await getSettings(),
    session: await getState(),
    audibleTabs: granted.map(t => ({ id: t.id, origin: safeOrigin(t.url), active: t.active })),
    // Tabs that make sound but that we have not been granted access to. The origin is
    // unknown precisely because the access is missing — we can only count them, and take
    // the person to one (`windowId`), where opening Viblyy shows what it is.
    blockedTabs: blocked.map(t => ({ id: t.id, windowId: t.windowId, needsPermission: true })),
    activeSite: await activeSite(),
    grantedOrigins: (await chrome.permissions.getAll()).origins ?? [],
    detection: await detectionStatus(),
    // The same list the picker in the popup is drawn from. It sits here so `viblyStatus()`
    // in the worker's console can answer "which tabs does Viblyy see?" — without it an
    // empty picker cannot be told from a broken one.
    aiTabs: await listAiTabs(),
    agents: perTab,
    // Viblyy Desktop: linked or not, and what it is doing, so the popup can say that the
    // music is following Claude Code or Claude Desktop rather than waiting for a tab.
    desktop: await desktopView(),
  };
}

/**
 * Everything a support report may contain — and, by being a separate payload, nothing
 * else.
 *
 * It would have been less code to hand the page `status()` and let it pick. That is the
 * version to avoid: `status()` carries tab titles (`aiTabs`), full URLs are one field
 * away, and every future addition to it would silently become something the user mails
 * to a stranger. The filter has to sit where the data is, once, so that adding a field
 * to `status()` cannot leak — and so that a test can read this function and see the
 * whole of what can ever leave.
 *
 * What that means concretely, per the rule at the top of events.js: domains, never URLs;
 * labels and counts, never titles; times, never contents. `listAiTabs()` is deliberately
 * reduced to labels here — its `title` field is the exact thing that must not travel.
 */
async function supportInfo() {
  const [settings, state, audible, permissions, domains, stats, events, ai, registry] =
    await Promise.all([
      getSettings(),
      getState(),
      findAudibleTabs(),
      chrome.permissions.getAll().catch(() => ({ origins: [] })),
      aiDomains().catch(() => []),
      readStats(),
      readEvents(),
      listAiTabs().catch(() => ({ tabs: [] })),
      registryInfo().catch(() => ({ active: null, bundled: null, lastCheckedAt: null })),
    ]);

  /*
    "Controllable" is not a guess about the player — it is the permission, which is the
    thing that actually decides. Chrome hides the url of a tab we have no host permission
    for, and that is what separates "nothing is playing" from "something is playing and
    we may not touch it". The two must not read the same in a report: the second has a
    fix the user can perform in thirty seconds on the page above.
  */
  const music = [];
  for (const tab of audible.granted) {
    const provider = await musicProviderFor(tab.url).catch(() => null);
    let host = '';
    try { host = new URL(tab.url).hostname; } catch { /* not a url we can read */ }
    music.push({ label: provider?.label ?? host, host, controllable: true });
  }
  for (const _ of audible.blocked) {
    // No label and no host, because we genuinely do not know them: the missing
    // permission is why. Writing "unknown" is the honest answer, and it is also the
    // symptom being reported.
    music.push({ label: 'unknown', host: '', controllable: false });
  }

  const seenAt = stats.seen ?? {};

  return {
    version: chrome.runtime.getManifest().version,

    // Three numbers, because they answer three questions and the difference between
    // them is the whole story: what shipped in the folder, what is actually in use, and
    // whether the twelve-hourly check is still happening at all. A machine sitting on
    // the bundled version with a check from three weeks ago is a machine that has been
    // offline or is being refused the update — and that is invisible from anywhere else,
    // now that the page says nothing about the registry.
    registry: {
      active: registry.active,
      bundled: registry.bundled,
      lastCheckedAt: registry.lastCheckedAt ?? null,
    },
    generatedAt: Date.now(),

    enabled: !!settings.enabled,
    mode: settings.mode,
    duckAt: settings.duckAt,
    holding: (state.duckedTabs ?? []).length + (state.pausedTabs ?? []).length > 0,

    music,
    aiTabs: (ai.tabs ?? []).map(t => t.label ?? t.providerId),

    /*
      `byMode` is the answer to "which of the two do people keep", and it is in the
      report rather than anywhere else because that is the only place a number about
      this installation is ever read by a person. The counts are cumulative and survive
      a mode change on purpose: someone who tried the other one for a day and went back
      is exactly the signal worth having.
    */
    ducks: {
      today: stats.ducksToday ?? 0,
      total: stats.ducksTotal ?? 0,
      lastAt: stats.lastDuckAt ?? null,
      byMode: stats.byMode ?? {},
    },

    // Observed, not supported. `lastSeen` is the newest sighting across the providers
    // sharing a domain — claude.ai carries three, and a report that split them would be
    // describing the registry rather than the machine.
    detection: domains.map(d => ({
      host: d.host,
      label: d.label,
      lastSeen: d.ids.reduce((newest, id) => Math.max(newest, seenAt[id] ?? 0), 0) || null,
    })),

    // Patterns reduced to hosts. `*://open.spotify.com/*` says the same thing as
    // `open.spotify.com` to everyone reading the report, and the second cannot be
    // mistaken for an address someone visited.
    //
    // The leading `*.` goes too, and the list is deduplicated after it. Bandcamp holds
    // two origins for one service — the apex and the artist subdomains — and a report
    // listing `bandcamp.com` and `*.bandcamp.com` on separate lines would be asking the
    // reader to know why. The question this list answers is which services Viblyy can
    // reach, and that is one line per service.
    granted: [...new Set((permissions.origins ?? [])
      .map(o => o.split('://').pop().split('/')[0])
      .map(host => host.startsWith('*.') ? host.slice(2) : host)
      .filter(Boolean))].sort(),

    events,
  };
}

// ------------------------------------------------------------ AI → music

const DEBOUNCE_MS = 250;

/**
 * How long the music waits before coming back after a send, under `on-response-start`.
 *
 * It exists for one situation: the send and the answer arriving are so close together
 * that raising the volume between them would be an audible bounce rather than music.
 * That is the case wherever the answer cannot be told apart from the turn — the duck
 * then follows the send by a fraction of a second, which is the flicker rule 3 exists
 * to stop. 2000 ms covers it against the measurements we have: cowork's stop button at
 * 268 and 380 ms, claude's first network signal at 71–4081 ms from Enter.
 *
 * IT DOES NOT APPLY WHERE THE ANSWER HAS ITS OWN SIGNAL. A provider with a measured
 * `dom.answerText` announces the answer separately from the turn, and the gap between
 * them is not a fraction of a second — on cowork it was 50.5 seconds. There is nothing
 * for the wait to protect against there, so it is skipped and the music comes back on
 * the send, as it does under `on-response-end`. Keeping it would be 2000 ms of silence
 * bought against a flicker that cannot happen.
 *
 * That leaves one case it does not cover: a provider WITH an answer signal that answers
 * a trivial question almost at once. The music would rise and fall a second or two
 * apart. That is a human interval rather than a glitch, and it has not been measured —
 * if it turns out to grate, the number belongs in the registry per provider, measured,
 * not guessed at here.
 *
 * Under `on-response-end` the constant is not used at all: the restore is immediate,
 * exactly as it has always been.
 */
const RESTORE_DELAY_MS = 2000;

/**
 * Did anything announce the answer in the turn now running?
 *
 * Read only by `onIdle`, and only to tell a short answer apart from a selector that has
 * stopped matching — see the third exception there. Cleared where a turn begins and set
 * where the answer is announced, by either route: the network on providers without a
 * measured container, `vibly/ai-writing` on the ones with.
 *
 * A single flag rather than one per provider, because rule 5 means one controlling AI
 * tab at a time and the turn it is in is the only one that ever reaches these handlers.
 * A worker torn down mid-turn loses it, and the cost of that is one duck at the end of
 * one turn — the same cost as the failure it guards against, and it does not compound.
 */
let answerAnnounced = false;

/**
 * Rule 3: several rapid messages must not make the volume flicker. We ignore an action
 * that repeats the previous one within the debounce window, but always let through a
 * direction that differs from the last one.
 *
 * `fromDesktop` is a decision Viblyy Desktop made and sent here. It is carried out like
 * any other, and not told back: the app already moved its own music for it.
 */
async function act(direction, fn, providerId = null, { fromDesktop = false } = {}) {
  /*
    THE READ AND THE WRITE ARE ONE STEP, and that is the whole of the rule working. Read
    first and write after, two actions in the same tick both see the state from before
    either wrote, both find no recent action of their kind, and both run — the volume
    flickers exactly where rule 3 was written to stop it. Measured: two ducks in one tick
    reached the tabs twice over.
  */
  const proceed = await updateState(state => {
    const now = Date.now();
    if (state.lastDirection === direction && now - (state.lastActionAt ?? 0) < DEBOUNCE_MS) {
      return false;
    }
    state.lastDirection = direction;
    state.lastActionAt = now;
    return true;
  });

  if (!proceed) return;
  if (!fromDesktop) toDesktop(direction, providerId);
  await fn();
}

/**
 * Viblyy Desktop's decisions, for music in the tabs: Claude Desktop or Claude Code has
 * answered, or someone sent there (desktop.js, `listenToDesktop`). The same rules as an
 * AI tab — the extension's own mode, level and resume setting — and the same rule 5: the
 * most recent send owns the music, wherever it was sent.
 *
 * `duckedBy` is `desktop`, so that the app going away takes back only what it put down.
 * An answer on claude.ai that ducked the tabs is not the app's to undo by quitting.
 */
const DESKTOP = 'desktop';

const desktopDecisions = {
  // The popup's switch, told to the app when the port opens (desktop.js, `tellDesktopSwitch`).
  enabled: async () => (await getSettings()).enabled,
  onDuck: (from, mode = null) => (async () => {
    await cancelScheduledRestore();
    await act('duck', async () => {
      trace(`Viblyy Desktop (${from}) → ${mode === 'pause' ? 'pausing' : 'ducking'}`);
      await duck(DESKTOP, mode);
    }, DESKTOP, { fromDesktop: true });
  })().catch(e => log('a duck from Viblyy Desktop failed', e?.message ?? e)),

  onRestore: from => (async () => {
    await cancelScheduledRestore();
    await act('restore', async () => {
      trace(`Viblyy Desktop (${from}) → music back`);
      await restore();
    }, DESKTOP, { fromDesktop: true });
  })().catch(e => log('a restore from Viblyy Desktop failed', e?.message ?? e)),

  /*
    THE MUSIC IS SET UP ONCE FOR BOTH PRODUCTS, since 2026-09-25. Everything the app
    decides for the tabs — "Turn down to", Turn down / Pause and "When the music goes
    down" — is kept as the extension's own too, so Chrome does the same after the app
    closes as it did while the app ran: 20 % in the app does not turn back into 15 % in
    the tabs, nor Pause into Turn down, nor "When it's done" into "As it arrives".
    Written only when something differs: the app sends its state on every change of any
    kind.

    From the app to the extension only. While the two are linked the extension cannot
    change these (`APP_OWNED`), and a choice made here with the app closed is the
    extension's own until the app links again, whose choice then wins: the app is where
    the music is set up whenever it is there.
  */
  onSettings: ({ level, mode, duckAt }) => (async () => {
    const own = await ownSettings();
    const next = { ...own };
    if (level) next.duckVolume = level / 100;
    if (mode) next.mode = mode;
    if (duckAt) next.duckAt = duckAt;
    if (APP_OWNED.every(key => next[key] === own[key])) return;
    await persistSettings(next);
    trace(`Viblyy Desktop's settings kept as the extension's own: ${next.mode === 'pause' ? 'pause' : `turn down to ${Math.round(next.duckVolume * 100)} %`}, ${next.duckAt}`);
  })().catch(e => log('the settings from Viblyy Desktop were not kept', e?.message ?? e)),

  // The app is there: it may have started a moment ago, with nothing in its window.
  onLinked: () => playingToDesktop({ again: true }),

  onGone: () => (async () => {
    // Whatever it was told, it has forgotten: the next one hears it all again.
    toldPlaying = null;
    if ((await getState()).duckedBy !== DESKTOP) return;
    await act('restore', async () => {
      trace('Viblyy Desktop closed → music back');
      await restore();
    }, DESKTOP, { fromDesktop: true });
  })().catch(() => {}),
};

/**
 * The same decision to Viblyy Desktop, for the music outside the browser (desktop.js).
 * Not awaited: the tabs must not wait for another program. Switched off means off for
 * the app too, except `release`, which is what switching off sends.
 */
function toDesktop(event, providerId) {
  (async () => {
    if (event !== 'release' && !(await getSettings()).enabled) return;
    tellDesktop(event, providerId, await hostForProvider(providerId));
  })().catch(() => {});
}

/**
 * Cancels a restore that has been scheduled but not yet run, and does it in storage
 * rather than with clearTimeout.
 *
 * The worker sleeps between events, and a timer id in a module variable does not
 * survive that — the callback would come back to a worker that has forgotten it was
 * ever cancelled. So every scheduled restore carries a sequence number, the callback
 * checks that the number is still its own, and cancelling is a bump. The same pattern
 * the detector uses for its pending sends, for the same reason.
 */
async function cancelScheduledRestore() {
  // Read and increment in one step. Two cancels that overlap otherwise both read N and
  // both write N+1 — one bump for two cancels — and a restore holding N+1 is no longer
  // cancelled by either of them. The music comes back in the middle of a turn, which is
  // the failure this whole sequence-number arrangement exists to make impossible.
  await updateState(state => { state.restoreSeq = (state.restoreSeq ?? 0) + 1; });
}

/**
 * @param mayBeImmediate  whether this caller is allowed to skip the wait entirely.
 *
 * TRUE for a send. FALSE for the tools resuming mid-turn: there the whole point of the
 * wait is that a tool block flickering inside a stretch of prose must not lift the
 * volume, and the next answer signal cancels it before it fires. Same machinery, and
 * after 2026-08-28 only that one caller still uses it.
 */
async function scheduleRestore(providerId, signal, mayBeImmediate = true) {
  /*
    THE SEND RESTORES NOW, on every provider.

    The wait used to apply to everyone without `dom.answerText`, and it made the mode
    unusable on the five providers that lack it. Measured on chatgpt 2026-08-28 with
    tools/inspect-ai-provider.js, over four turns: the SSE response headers — which are
    what `onResponseStarted` fires on — landed 430, 654, 730 and 1183 ms after Enter. The
    restore was scheduled 2000 ms out and cancelled every time, so the music went down on
    the first answer of the session and stayed down.

    Restoring at the end of the answer instead was tried and rejected by the person who
    reported it: it lifts the volume while the answer is being read, which is the one
    thing this mode exists to prevent.

    THE COST, stated because it is real and was accepted deliberately. On a fast provider
    the volume now rises and falls again inside about a second — the first answer text
    was measured at 914, 1035, 1204 and 1882 ms after the send, so the window is roughly
    0.9–1.9 s against an 800 ms fade. That is the flicker RESTORE_DELAY_MS was introduced
    to prevent, and it is being spent on purpose: a mode that never raises the volume is
    worse than one that raises it briefly. The requirement, in the words it was asked in:
    down as soon as the answer starts, up as soon as you send.
  */
  if (mayBeImmediate) {
    return act('restore', async () => {
      trace(`${providerId} → music back on the send (signal: ${signal})`);
      await restore();
    }, providerId);
  }

  // Claiming a number is the same read-and-increment as cancelling one, and has to be
  // the same single step: two schedules that overlap would otherwise both claim N+1, and
  // then cancelling one silently cancels the other too.
  const mine = await updateState(state => {
    state.restoreSeq = (state.restoreSeq ?? 0) + 1;
    return state.restoreSeq;
  });
  trace(`${providerId} → music back in ${RESTORE_DELAY_MS} ms unless the answer starts (signal: ${signal})`);

  setTimeout(async () => {
    // Superseded by a later send, or cancelled by an answer that began first.
    if (((await getState()).restoreSeq ?? 0) !== mine) return;
    await act('restore', async () => {
      trace(`${providerId} → music back, no answer within ${RESTORE_DELAY_MS} ms`);
      await restore();
    }, providerId);
  }, RESTORE_DELAY_MS);
}

initAiDetection({
  /*
    The turn is beginning. Under `on-response-end` that means the music comes back now,
    which is what Viblyy has always done — and it starts here rather than at the DOM send
    because, measured, it can take up to 4 s from Enter to the request going out.

    Under `on-response-start` the same moment only ARMS the restore. Every further sign
    that the turn is starting re-arms it, so the wait is measured from the most recent
    one rather than from the first.
  */
  onGenerating: async ({ providerId, signal }) => {
    seen(providerId);
    answerAnnounced = false;
    if ((await getSettings()).duckAt === 'on-response-start') {
      return scheduleRestore(providerId, signal);
    }
    return act('restore', async () => {
      trace(`${providerId} → music back (signal: ${signal})`);
      await restore();
    }, providerId);
  },

  /*
    The answer has started arriving. Only `on-response-start` acts on it, and the cancel
    comes first: a restore that fired between these two lines would be the up-and-down
    inside a second that the delay exists to prevent.
  */
  onResponseStart: async ({ providerId, signal }) => {
    if ((await getSettings()).duckAt !== 'on-response-start') return;
    await cancelScheduledRestore();
    answerAnnounced = true;
    seen(providerId);
    return act('duck', async () => {
      trace(`${providerId} → ducking as the answer arrives (signal: ${signal})`);
      await duck(providerId);
    }, providerId);
  },

  /*
    The tools are working again after a stretch of answer. The music comes back, through
    the cancellable schedule — now the only caller that still uses it: a tool block that
    flickers inside the prose is overtaken by the next answer signal before the restore
    ever fires. The send does not wait any more, but this must.
  */
  onWorking: async ({ providerId, signal }) => {
    if ((await getSettings()).duckAt !== 'on-response-start') return;
    return scheduleRestore(providerId, signal, false);
  },

  /*
    The answer is finished, and the two modes want opposite things from that.

    Under `on-response-end` it is the duck — the drop that says the answer is ready.

    Under `on-response-start` it is nothing at all. The music went down when the answer
    began and stays down until the next send, which restores it immediately — see
    `scheduleRestore`. An end-of-answer restore was tried on 2026-08-28 and taken out the
    same day: it raised the volume over the answer, while it was being read.

    TWO EXCEPTIONS, and they are why this reads the signal rather than the mode alone.

    `dom-send-rollback` does not mean an answer finished; it means the Enter the sensor
    reported was never a send, and the restore it caused has to be taken back. Under both
    modes the undo is a duck. The early return that used to sit here swallowed it, so
    under this mode a stray Enter in a composer raised the volume and nothing could lower
    it again.

    `abort-*` is the user pressing stop, and it is the second one. It reaches here as an
    idle because the turn is over, but it is not the end of an answer — it is the end of
    the WAIT for one, and the two want opposite things under this mode. When the answer
    had begun, the music is already down and this changes nothing. When it had not, the
    music is up, because the mode holds it up through the whole working phase — and after
    a stop nothing is ever going to bring it down: no answer is coming, and the only other
    way down is the next turn's answer. Reported on Claude Code, where a turn is minutes of
    tool work with the volume up, and pressing stop left it there.

    So a stop is treated as an answer arriving: the moment you stop reading the screen for
    what it is writing and start reading what it wrote. That is the same thing the duck is
    for, and it makes the modes agree about the stop button — under `on-response-end` an
    abort has ducked immediately, with no grace period, since long before this setting
    existed.

    THE CANCEL IS NOT OPTIONAL. Under this mode the tools resuming arms a restore
    `RESTORE_DELAY_MS` out, and a stop pressed during tool work lands inside that window
    far more often than not — the whole point of pressing it is that the tools are running.
    Without the bump the volume goes down on the stop and comes back up a second later,
    waiting for an answer that was cancelled. Same reason the cancel comes first in
    `onResponseStart`.
  */
  onIdle: async ({ providerId, signal, deferredToText }) => {
    const atStart = (await getSettings()).duckAt === 'on-response-start';
    const aborted = String(signal ?? '').startsWith('abort-');

    /*
      A THIRD EXCEPTION, added 2026-08-29 with the answer container on claude.

      Handing the duck to `dom.answerText` buys the whole point of the mode — the music
      stays up through a web search — and pays for it with a way to fail silently. If
      the selector stops matching, nothing announces the answer, and under this mode
      nothing else ever would: the music simply stays up for the life of the tab. That
      is exactly the shape that took Cowork down on 2026-08-26 and went unnoticed
      because the console went on printing `sent: enter` the whole time.

      So a turn that was deferred to the text and ended without the text ever speaking
      ducks here instead. The mode then degrades to `on-response-end` for that turn
      rather than to silence, which is a behaviour someone can hear and report.

      It costs the deliberate exemption for short answers: an answer under
      `answerMinChars` now ducks when it finishes rather than not at all. On claude that
      is the better trade, and only because claude HAS a completion signal — the network
      stream closing. Code and Cowork have none and never reach this branch, so their
      "a one-line answer is one nobody needs quiet to read" stands untouched.

      `deferredToText` comes from the detector rather than from a registry lookup here,
      because the turn has to be judged by what was true when it STARTED. A registry
      update landing mid-turn would otherwise make the two ends disagree.
    */
    const missedTheAnswer = atStart && deferredToText && !answerAnnounced;

    /*
      A FOURTH, added 2026-09-19: a question card. Under both modes it is the answer
      arriving and the turn ending at once — the model has stopped, and what is on screen
      is for you to read and answer. It writes no answer text, so under this mode nothing
      else would ever bring the music down for it. Reported on the chat, Code and Cowork
      alike, in both modes.
    */
    const question = signal === 'dom-question';
    // Prose before the card has already brought it down under this mode. The media tap
    // would not duck a held duck again, but the report would count two.
    if (question && atStart && answerAnnounced) return;
    if (question) answerAnnounced = true;

    if (atStart && signal !== 'dom-send-rollback' && !aborted && !missedTheAnswer && !question) return;
    if (missedTheAnswer) trace(`${providerId} → the answer never announced itself; ducking at the end of the turn`);

    if (atStart) await cancelScheduledRestore();

    seen(providerId);
    return act('duck', async () => {
      trace(`${providerId} → ducking (signal: ${signal})`);
      await duck(providerId);
    }, providerId);
  },
});

/**
 * A closed tab is the commonest explanation for behaviour that looks like a bug.
 *
 * Close the music tab mid-duck and there is nothing left to restore; close the AI tab
 * and the turn it was in never ends. Neither is visible afterwards — the tab is gone,
 * and the state it explains is a music player sitting at 15 % with no reason on screen.
 * Both are therefore written down as they happen, which is the only moment they can be.
 *
 * The detection state is read BEFORE `forgetTab` clears it: afterwards there is no way
 * to know whether the tab was an AI tab at all.
 */
chrome.tabs.onRemoved.addListener(async tabId => {
  try {
    const [{ duckedTabs = [], pausedTabs = [] }, detection] = await Promise.all([
      getState(), detectionStatus(),
    ]);

    if (duckedTabs.includes(tabId) || pausedTabs.includes(tabId)) {
      // No domain: the tab is closed, so its url is gone with it, and the recorded state
      // holds ids only. "tab closed" is the whole of what is known and the whole of what
      // is needed — the line before it in the log names the service.
      note('music-tab-lost', 'tab closed');
    }

    const wasAiTab = detection.tabs?.[String(tabId)]
      ?? (detection.activeAiTabId === tabId || detection.pinnedAiTabId === tabId ? {} : null);
    if (wasAiTab) noteFor('ai-tab-lost', wasAiTab.providerId);
  } catch { /* rule 4: a log line must never be able to stop the cleanup below */ }

  await forgetTab(tabId);
  await releaseIfStranded(tabId);
});

/**
 * A tab closed and left a duck nobody can take back.
 *
 * Closing the AI tab mid-turn is the one way a duck outlives everything that would end
 * it. The turn ends by the answer finishing or by the stop button, and both are read
 * from a page that no longer exists — so neither can ever arrive. The comment on the
 * listener above has described the result since the log line was added: a player sitting
 * at 15 % with no reason on screen. It only ever wrote it down.
 *
 * Observed in the field 2026-09-01, in a support report: duck at 19:25, `ai-tab-lost` at
 * 19:26, and nothing after it. The music stayed down until the extension was reloaded
 * and the boot sweep cleaned up, which is a repair that happens to arrive rather than one
 * anybody could ask for.
 *
 * THE TEST IS "NO AI TAB IS OPEN", not "an AI tab just closed", and the difference is a
 * hole rather than a nicety. Whether the closing tab was an AI tab is read from the
 * detector, which only knows a tab once a turn has run in it. Close the tab that ducked
 * while a second, never-used AI tab is still open and the release correctly waits; close
 * that second one and the detector has never heard of it, so the release would never
 * fire at all. Asking what is left open instead has no such gap: with no AI tab on the
 * screen no turn can end, so a turn's duck is stranded by definition.
 *
 * That is also why closing an unrelated window is not a false trigger. It is the same
 * question either way — is anything holding music that nothing can release — and the
 * answer does not depend on which tab prompted it.
 *
 * NOTHING HELD, NOTHING DONE, and it is the first line for two reasons. It is what "the
 * music is already up" has to cost, and it keeps the common case — closing any tab at
 * all, all day — to a single storage read instead of a `tabs.query` per close.
 *
 * The closing tab is subtracted explicitly rather than trusted to be gone from
 * `tabs.query`. It is, in every reading of the event order, but "the release happens only
 * if Chrome has already updated its own bookkeeping" is a race worth not having: losing
 * it leaves exactly the state this exists to prevent.
 *
 * `releaseAll` and not `restore`: this is Viblyy handing back what it holds rather than a
 * turn ending, the same shape as switching Viblyy off. It asks for no mode, so music the
 * user paused by hand is left alone.
 */
async function releaseIfStranded(closedTabId) {
  try {
    const { duckedTabs = [], pausedTabs = [] } = await getState();
    if (!duckedTabs.length && !pausedTabs.length) return;

    const { tabs = [] } = await listAiTabs();
    if (tabs.some(t => t.id !== closedTabId)) return;

    const { affected } = await releaseAll();
    log(`no AI tab is open and the music was still down — ${affected} element(s) back up`);
  } catch { /* rule 4 */ }
}

/**
 * claude.ai is an SPA: `/chat` and `/code` are two providers on the same origin, and
 * switching between them happens without a page load. Content scripts are only injected
 * at load, so the sensor was left with the wrong identity for the rest of the tab's life
 * — it could neither start listening for the stop button nor stop.
 *
 * `changeInfo.url` only arrives for tabs we have host permission to. Sites you haven't
 * allowed we still don't see the address of, which is the whole point of the permission
 * model.
 *
 * Measured 2026-07-31: on claude.ai this never fires. Every URL change we can reach
 * carries `status: "loading"`, including switching session inside Code — the page
 * reloads, and the injection handles the identity. The listener stays because the
 * asymmetry it covers is real: the sensor fetches its configuration once, the background
 * looks it up per message. The day claude.ai starts routing client-side they drift apart without it.
 */
chrome.tabs.onUpdated.addListener((tabId, changeInfo) => {
  if (!changeInfo.url) return;

  // Client-side navigation only. A real page load carries `status` with it and fires
  // and several times along the way at that — among others on intermediate addresses
  // like https://claude.ai/ before /code is in place. Without this line we looked the
  // provider up on the intermediate step and pushed `claude` on top of the correct
  // configuration the content script had just fetched. Page loads need no push: the
  // injection asks for itself, and it asks with the right URL.
  if (changeInfo.status) return;

  pushProviderConfig(tabId, changeInfo.url);
});

/**
 * Tell the sensor in this tab which provider it is sitting on now.
 *
 * THE URL IS READ FROM THE TAB, NOT FROM THE EVENT, and that is the whole of this
 * function. `changeInfo.url` is the address of one step, and a client-side navigation
 * arrives as several — including intermediate ones like https://claude.ai/ that match
 * only the broad `claude` entry. The lookup that follows is asynchronous, so two steps
 * race, and the one that resolves LAST wins. When that was the intermediate step, the
 * sensor was left as `claude` on a /code page for the rest of the tab's life, looking
 * for a composer that is not there.
 *
 * Reported 2026-08-28 from a real session: `composer not found —
 * div[data-testid="chat-input"]` on claude.ai/code, while a reload of the same tab
 * announced `active on /code/... (claude-code)`. Right at injection, wrong afterwards —
 * which is exactly the shape of a push that overwrote it.
 *
 * Reading the tab settles it without depending on the order two promises resolve in:
 * whichever step is being handled, the answer is computed from where the tab actually
 * is. `changeInfo.url` remains the fallback for the case where the tab cannot be read,
 * because a null config would put the sensor to sleep on a page it belongs on.
 *
 * The guard above still matters and is unchanged: a real page load carries `status`, and
 * there the injection asks for itself with the right URL. This path is for the day
 * claude.ai routes client-side — measured as never firing on 2026-07-31, and the report
 * above is the first sign that it does now.
 */
async function pushProviderConfig(tabId, eventUrl) {
  let settled = null;
  try {
    settled = (await chrome.tabs.get(tabId))?.url ?? null;
  } catch {
    return;   // the tab is gone; there is nobody to tell
  }

  const provider = await providerForTabUrl(settled ?? eventUrl ?? '');

  // The turn in progress belonged to the old provider. If the bookkeeping stayed, its
  // undo would fire in the middle of the next provider's turn.
  await forgetTab(tabId);

  const config = provider
    ? { id: provider.id, dom: provider.dom, completion: provider.completion ?? 'network' }
    : null;

  chrome.tabs.sendMessage(tabId, { channel: 'vibly/ai-config-changed', config })
    .catch(() => { /* no sensor in the tab yet — normal on a full page load */ });
}

// ------------------------------------------------------------ diagnostics

/**
 * The agent reports when a player works against us or when autoplay blocks play(). That
 * is the evidence for auto-degradation: "this service needs an adapter". No telemetry
 * leaves the machine — this is local only.
 */
async function recordDiagnostic(raw, tabId, tabUrl) {
  /*
    THE REASON IS NOT THE PAGE'S TO WRITE. This arrives from media-tap.js, which runs in
    the page's own world, over a CustomEvent any script on the page can dispatch — so
    `reason` is a string from the site, and two lines down it becomes a line in the
    support log. That log's whole promise is that the user can read it before mailing
    it, which a sentence a website chose is not: "Viblyy has detected a virus, call
    0900-…" would sit there among the ducks looking exactly as official as they do.

    `EVENT_CODES` is the list of what the log can say, and it is already the answer to
    "what can appear in a report". Anything outside it is an anomaly and is recorded as
    one — the event is kept, the wording is not. That differs on purpose from `note()`,
    which writes an unfamiliar code through: its callers are this file, and a caller's
    mistake is worth seeing. A page is not a caller.
  */
  /*
    NOR IS THE REST OF IT. `...raw` used to be kept whole, fifty deep, and the session
    state is one key in `storage.session`, which holds 10 MB: a page that sent fifty
    diagnostics of 200 KB each filled it, every write after that was refused, and Viblyy
    followed nothing until Chrome was started again. Found in the security review,
    2026-10-06. What is kept is the code and the numbers the tap sends with it
    (media-tap.js, `emit('diagnostic', …)`), and a number is a number or it is left out.
  */
  const entry = { reason: EVENT_CODES.includes(raw?.reason) ? raw.reason : 'anomaly' };
  for (const key of ['attempts', 'afterMs', 'windowMs', 'count']) {
    if (Number.isFinite(raw?.[key])) entry[key] = raw[key];
  }

  // The list is built from what is already there, so the read has to be inside the
  // write. Measured: one of two diagnostics arriving during a duck was lost.
  await updateState(state => {
    state.diagnostics = [{ ...entry, tabId, at: Date.now() }, ...(state.diagnostics ?? [])].slice(0, 50);
  });

  /*
    And into the support log, which is the half that survives the browser closing.

    `state.diagnostics` is session state: it exists so `fallbackToPause` can act on it
    and so the worker's console can be asked. It used to be drawn on the settings page,
    and that view is what the copied report replaced — so an anomaly that only lived
    there would now live nowhere a user could hand over. The reason is already a short
    code, which is what the log takes; the origin is reduced to its host, because a
    report carries domains and never addresses.
  */
  /*
    The domain comes from the SENDER, not from the message. Chrome fills `sender.tab.url`
    in itself and a page cannot touch it, whereas `origin` is a field in a payload that
    travelled through the page's own world. The message keeps the fallback because it is
    the only thing there when the sender has no tab — a diagnostic replayed from the
    worker's console, say — and a report that names no domain is worse than one that
    names an unverified one.
  */
  const origin = typeof raw?.origin === 'string' ? raw.origin.slice(0, 300) : '';
  const host = String(tabUrl ?? origin).replace(/^[^:]*:\/\//, '').replace(/\/.*$/, '');
  note(entry.reason ?? 'anomaly', host);

  if (entry.reason === 'ducking-unsupported' && tabId != null) await fallbackToPause(tabId);
}

/**
 * The player writes back its own volume, and the tap has given up after three attempts.
 * Then the volume path is closed for that tab, and all that remains is to pause —
 * blunter, but it never fails. The same step the app takes for a process it cannot
 * lower; this is the web layer's half of the same fallback.
 *
 * The tab is recorded as paused, because otherwise there is no way back to it: a paused
 * tab is not `audible`. That `restore` now takes care of the list is what makes this
 * line harmless in duck mode.
 */
async function fallbackToPause(tabId) {
  const s = await getSettings();

  // In pause mode the tab is already paused, and when off we should touch nothing.
  if (!s.enabled || s.mode === 'pause') return;

  const res = await command(tabId, { cmd: 'pause' });
  if (!res?.affected) return;

  await updateState(state => {
    const paused = state.pausedTabs ?? [];
    if (!paused.includes(tabId)) state.pausedTabs = [...paused, tabId];
  });
  trace(`the duck didn't bite in tab ${tabId} — paused instead`);
}

chrome.runtime.onMessage.addListener((msg, sender, sendResponse) => {
  if (msg?.channel === 'vibly/music-event') {
    if (msg.type === 'diagnostic') recordDiagnostic(msg, sender.tab?.id, sender.tab?.url);
    return;
  }

  // The DOM sensor asks which provider it is sitting on and which selectors apply.
  if (msg?.channel === 'vibly/ai-config') {
    providerForTabUrl(sender.tab?.url ?? msg.origin ?? '')
      .then(p => sendResponse(p ? { id: p.id, dom: p.dom, completion: p.completion ?? 'network' } : null));
    return true;
  }

  // The sensor sends these for any provider carrying a measured `dom.answerText`,
  // whatever its tier. That used to mean tier 2 only; since 2026-08-29 claude carries
  // one too, and there the headers stand down for the text rather than bidding against
  // it — see onResponseBegan in ai-detector.js.
  /*
    The answer has started being written. Only sent by a sensor whose provider carries a
    measured `dom.answerText`, and it is the signal `duckAt: on-response-start` acts on
    for those providers — the stop button says the turn is running, which on an agentic
    surface is a different thing entirely.
  */
  /*
    The tools started again mid-turn. Only `on-response-start` acts on it, and only for a
    provider whose registry entry carries a measured `workingText` — the field is absent
    on cowork on purpose.
  */
  if (msg?.channel === 'vibly/ai-working') {
    const tabId = sender.tab?.id;
    if (tabId != null) {
      providerForTabUrl(sender.tab?.url ?? '').then(p => {
        if (p) noteDomWorking(tabId, p.id);
      });
    }
    return;
  }

  if (msg?.channel === 'vibly/ai-writing') {
    const tabId = sender.tab?.id;
    if (tabId != null) {
      providerForTabUrl(sender.tab?.url ?? '').then(p => {
        if (p) noteDomWriting(tabId, p.id);
      });
    }
    return;
  }

  // A question card is up. Not gated on the completion tier: it is a fact about the page
  // whichever signal ends the turn, and the detector holds it to a turn that is running.
  if (msg?.channel === 'vibly/ai-waiting') {
    const tabId = sender.tab?.id;
    if (tabId != null) {
      providerForTabUrl(sender.tab?.url ?? '').then(p => {
        if (p) noteDomWaiting(tabId, p.id);
      });
    }
    return;
  }

  if (msg?.channel === 'vibly/ai-generating' || msg?.channel === 'vibly/ai-idle') {
    const tabId = sender.tab?.id;
    if (tabId != null) {
      providerForTabUrl(sender.tab?.url ?? '').then(p => {
        if (p?.completion !== 'dom') return;
        if (msg.channel === 'vibly/ai-generating') noteDomGenerating(tabId, p.id);
        else noteDomIdle(tabId, p.id);
      });
    }
    return;
  }

  // Both of these come from `ai-sensor.js`, which runs on every allowed origin and not
  // only on the AI services. The provider lookup is therefore not there to fetch
  // `confirmWithinMs` — it is the guard: `null` means the tab is not a known AI
  // service, and then it has nothing to do with the music. The sensor has had the same
  // guard since the same day; this one holds even if a content script is left over from
  // an older version after an update.
  if (msg?.channel === 'vibly/ai-stopped') {
    const tabId = sender.tab?.id;
    if (tabId != null) {
      providerForTabUrl(sender.tab?.url ?? '').then(p => {
        if (!p) return;
        noteAborted(tabId, 'dom', p.id);
      });
    }
    return;
  }

  /*
    The sensor fell back to "any editable field" because the registry's composer selector
    no longer matches the page. Viblyy still works — that is what the fallback is for — but
    with worse precision, and it is the first thing to check when someone reports a duck
    that came out of nowhere on one particular service. The registry entry is the fix,
    so the domain is what goes in the log.
  */
  if (msg?.channel === 'vibly/selector-miss') {
    providerForTabUrl(sender.tab?.url ?? '').then(p => {
      if (p) noteFor('selector-miss', p.id);
    });
    return;
  }

  if (msg?.channel === 'vibly/ai-sent') {
    const tabId = sender.tab?.id;
    if (tabId != null) {
      providerForTabUrl(sender.tab?.url ?? '').then(p => {
        if (!p) return;
        noteUserSent(tabId, p.send?.confirmWithinMs ?? 10000, p.id);
      });
    }
    return;
  }
  if (msg?.channel !== 'vibly/control') return;

  /*
    ONLY FROM AN EXTENSION PAGE. `vibly/control` is sent from popup.js and options.js and
    from nowhere else, and the commands behind this line are not a page's to give:
    `settings` turns Viblyy off and `duck` takes the volume.

    The route existed. music-agent.js forwards the tap's CustomEvent to the worker, and
    the page can dispatch that event itself; with the spread written last it could also
    choose the channel. That is fixed on its own line — this guard is what holds if the
    line is ever rearranged back. Measured in tools/verify-bridge-trust.mjs.

    THE QUESTION IS THE SENDER'S ORIGIN, NOT WHETHER IT SITS IN A TAB. This line read
    `if (sender?.tab) return` until 2026-09-05, on the stated belief that Chrome fills
    `sender.tab` in only for a content script. It does not — it fills it in for anything
    living in a tab, and `options_ui` is declared `open_in_tab: true`. The settings page
    therefore sent every command it had from a tab, and the guard threw all of them away:
    theme, duckAt, resumeMode and the support report. Silently, because the handler
    returns without calling `sendResponse` and options.js catches the failure and says
    nothing. The popup is not a tab and worked throughout, which is why it presented as a
    theme bug rather than as a settings page that had stopped saving.

    An extension page's `sender.url` is `chrome-extension://<id>/…`. A content script's is
    the address of the page it runs in, and a web page can forge neither — the field is
    filled in by the browser, not by the sender. That is the property this guard was
    always reaching for; `sender.tab` was only ever a proxy for it, and the wrong one.
  */
  if (!sender?.url?.startsWith(chrome.runtime.getURL(''))) return;

  (async () => {
    switch (msg.cmd) {
      case 'duck':     sendResponse(await duck()); break;
      case 'restore':  sendResponse(await restore()); break;
      case 'status':   sendResponse(await status()); break;
      case 'desktop-status': sendResponse(await desktopStatus()); break;
      case 'open-desktop': sendResponse(await openDesktop()); break;
      case 'settings': {
        // From the extension's own settings, never the ones in force: those carry the
        // app's values while linked, and saving them would make the app's choice the
        // extension's own for good.
        const before = await ownSettings();
        const patch = { ...(msg.patch ?? {}) };
        if (await desktopSettings().catch(() => null)) {
          for (const key of APP_OWNED) {
            if (key in patch) trace(`settings: ${key} is set in Viblyy Desktop while linked, not here`);
            delete patch[key];
          }
        }
        const after = await persistSettings({ ...before, ...patch });

        // The on → off transition is the only occasion anyone other than `restore()` needs
        // to release the duck. The condition reads the edge and not the end state: a save
        // that doesn't touch `enabled` must not touch the music.
        if (before.enabled && !after.enabled) await releaseAll();

        sendResponse(await getSettings());
        break;
      }
      // THE PREVIEW DESTROYS ITS OWN SEARCH, just as the pause did. `broadcast` looks up
      // up tabs with `tabs.query({ audible: true })`, and a tab dragged
      // below Chrome's threshold doesn't count as audible — the slider goes to 0. At the
      // release, preview-end would then have searched a list the drag had just emptied,
      // and the music would have stayed where it was dragged. The tabs are therefore
      // recorded during the drag and addressed explicitly afterwards, the same solution
      // as pause mode.
      // The popup has no console that survives the window being torn down. It therefore
      case 'log': trace(`[popup] ${msg.text}`); sendResponse({ ok: true }); break;
      case 'preview': sendResponse(await preview(msg.volume)); break;
      case 'preview-end': sendResponse(await previewEnd()); break;
      case 'ai-tabs': sendResponse(await aiTabsForPicker()); break;
      case 'pin-ai-tab': sendResponse(await setPinnedAiTab(msg.tabId ?? null)); break;
      /*
        The registry has no command of its own any more. It checked itself on an alarm
        even when it had a button, and the button, the URL field and the version line
        they sat under are gone: there was no failure behind them a person could act on.
        What is left of the registry's state is three numbers in the support report,
        which is where a thing nobody can fix belongs.
      */
      case 'support-info': sendResponse(await supportInfo()); break;
      default:         sendResponse({ ok: false, error: 'unknown command' });
    }
  })();
  return true;   // the answer comes asynchronously
});

chrome.commands?.onCommand.addListener(async cmd => {
  if (cmd !== 'toggle-enabled') return;
  const s = await ownSettings();
  const next = !s.enabled;
  await persistSettings({ ...s, enabled: next });

  // Same reason as in `case 'settings'`: the shortcut is the other route to off, and a
  // duck left standing sounds the same whichever route took it there.
  if (!next) await releaseAll();

  log(`Vibly ${next ? 'on' : 'off'}`);
});

// ------------------------------------------------------------ development

function log(...a) { console.log('[Vibly/bg]', ...a); }

/**
 * A log that survives the worker dying.
 *
 * `console.log` is not enough for failures that only happen when nobody is watching. MV3
 * tears the worker down after a while of stillness and takes the console with it, and
 * keeping DevTools open to avoid that keeps the worker awake — the measurement changes
 * what is measured, and time-dependent failures are exactly the ones left when the easy
 *
 * The lines therefore also land in `storage.session`, which lives as long as the browser
 * does. Run the test with everything closed, open the console afterwards and read it
 *
 * The writes are chained: it is read-modify-write against a shared object, and two lines
 * landing at once would otherwise have removed each other — which is exactly what a log
 * must not do with the line that explains the failure.
 */
const TRACE_MAX = 120;
let traceQueue = Promise.resolve();

function trace(text) {
  log(text);
  traceQueue = traceQueue
    .then(async () => {
      await updateState(state => {
        state.trace = [...(state.trace ?? []), { at: Date.now(), text }].slice(-TRACE_MAX);
      });
    })
    .catch(() => { /* a lost debug line must never fell a command */ });
  return traceQueue;
}

/**
 * Exposed for hand testing in the worker's devtools console.
 *
 * `viblyTabs` is the debugging path for the tab picker, and it exists as its own call for
 * two reasons. `viblyStatus()` talks to every music tab on the way, so the answer drowns
 * in other things and the question "which AI tabs does Viblyy see?" gets an answer about
 * music. And `chrome.runtime.sendMessage` won't do: a message from the worker is never
 * delivered to the worker's own listener, so that call looks like the extension is
 * broken when it is in fact the wrong way to ask.
 */
Object.assign(globalThis, {
  viblyDuck: duck, viblyRestore: restore, viblyStatus: status, viblyTabs: listAiTabs,
  // The slider's path, without the slider. If this works but the popup doesn't, the fault
  // is in the popup, and vice versa — a halving that wasn't possible before.
  viblyPreview: preview, viblyPreviewEnd: previewEnd,
  // The sweep without the start marker. `recoverAfterReload` runs once per load and is
  // therefore already spent when you want to try it by hand.
  viblyRecover: sweepStrandedTabs,

  /**
   * Prints the log that survived the worker dying.
   *
   * The order is the one you read in: oldest first, with seconds since the first line.
   * Run `viblyTraceClear()` before a test, do the test with everything closed, open the
   * console afterwards and run `viblyTrace()`. That is the only order that doesn't change
   * what is measured — DevTools keeps the worker awake just by being open.
   */
  viblyTrace: async () => {
    const { trace: rows = [] } = await getState();
    if (!rows.length) return log('the log is empty');
    const t0 = rows[0].at;
    console.log(rows
      .map(r => `+${((r.at - t0) / 1000).toFixed(2).padStart(7)}s  ${r.text}`)
      .join('\n'));
  },
  viblyTraceClear: async () => { await setState({ trace: [] }); return log('trace cleared'); },
});

// Runs every time the worker wakes, not only at installation. The registration is
// idempotent, and relying on onInstalled is not enough — it doesn't fire when the
// worker is restarted after sleeping.
syncRegisteredScripts();
initRegistryUpdates();

// These two, on the other hand, do their job once per load of the extension, and handle
// the difference from a worker that merely woke from sleep itself. One repairs the music
// the previous instance left turned down; the other repairs the tabs it left deaf.
recoverAfterReload();
reinjectSensor();
reopenSettingsAfterReload();
listenToDesktop(desktopDecisions).catch(() => {});

log('service worker started');
