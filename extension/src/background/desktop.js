/**
 * Viblyy — Viblyy Desktop, through Chrome's Native Messaging
 *
 * The extension reaches the music in its tabs and nothing outside them. Whoever plays in
 * the Spotify app, or anything else on the computer, gets nothing from it — that was the
 * plain sentence the boundary of 2026-09-03 left (architecture.md, "Two products, one
 * boundary"). With Viblyy Desktop installed, this passes on what the extension decided,
 * and the app moves the music outside the browser at the same moments.
 *
 * WHAT IS SENT IS THE DECISION, not the signals behind it: `duck`, `restore`, `release`.
 * The extension's duckAt, grace and exceptions have already chosen the moment, and the
 * app carries it out at once. One set of rules, so the tab and the app move together.
 * The app never ducks a browser's own audio, so nothing is ducked twice.
 *
 * NOT A SOCKET. The WebSocket to 127.0.0.1 was removed because any web page can open one.
 * Native Messaging has no such door: Chrome starts the app's exe itself, and only for an
 * extension id the app's manifest names. The browser does not own the app's lifetime
 * either — what Chrome starts is a relay that puts one word on the app's pipe and exits.
 *
 * OPTIONAL, and off until asked for. `nativeMessaging` is an optional permission, so
 * nobody who installed the extension is asked anything by an update; the switch in
 * Settings requests it, and the permission being granted is the setting.
 *
 * Nothing here may hold up the music in the tabs: every call is fire-and-forget, and a
 * missing app is the normal case rather than an error.
 *
 * AND BACK (`listenToDesktop`). Music in a tab should follow Claude Desktop and Claude
 * Code too, for whoever plays it in the browser rather than in an app. The app cannot
 * start anything in Chrome, so the extension keeps a port open to it: Chrome keeps the
 * relay running behind the port, the relay reads what the app decided, and the tabs
 * move through the same `act`, `duck` and `restore` as for an AI tab. What the browser
 * caused itself is never sent back (NativeHost.ForExtension), so nothing goes round.
 */

export const HOST = 'com.viblyy.desktop';
const STATUS_KEY = 'vibly/desktop-status';

/**
 * What the app says it is doing (NativeHost.StateForExtension): which surface, in which
 * phase, and whether its music is down or it is paused. Sent down the port when it changes
 * and when the port opens, so the popup can say "Claude Code is working" for someone who is
 * working there rather than "No AI tab is open yet". In `storage.session` like the rest of
 * the popup's picture, so its change listener redraws on it; removed when the app goes.
 */
const STATE_KEY = 'vibly/desktop-state';

// chatgpt and codex since 2026-09-28: the ChatGPT app and the Codex CLI, from Codex's session files.
const SURFACES = new Set(['claude-code', 'claude-desktop', 'chatgpt', 'codex']);
const PHASES = new Set(['working', 'waiting', 'answered']);
const MODES = new Set(['duck', 'pause']);
const DUCK_ATS = new Set(['on-response-start', 'on-response-end']);

/** The app's "Turn down to" range, the same as the popup's slider. */
const MIN_LEVEL = 1, MAX_LEVEL = 60;

/**
 * Only the known words through: this lands in the popup, and the app may be newer than it.
 * The settings are null when missing or unknown — an older app sends none, and then the
 * extension keeps its own.
 */
function stateFrom(message) {
  const level = Number.isInteger(message?.level) && message.level >= MIN_LEVEL && message.level <= MAX_LEVEL
    ? message.level
    : null;
  return {
    surface: SURFACES.has(message?.surface) ? message.surface : null,
    phase: PHASES.has(message?.phase) ? message.phase : null,
    ducked: message?.ducked === true,
    paused: message?.paused === true,
    mode: MODES.has(message?.mode) ? message.mode : null,
    level,
    duckAt: DUCK_ATS.has(message?.duckAt) ? message.duckAt : null,
  };
}

/**
 * THE APP SETS THE MUSIC UP WHILE THE TWO ARE LINKED, since 2026-09-25.
 *
 * "What to do", "Turn down to" and when the music goes down are chosen in Viblyy Desktop,
 * and the extension takes them for its tabs too: one place to set them, so a tab and a
 * player never do different things for the same answer. The popup and Settings show the
 * app's values and cannot change them; the worker refuses the change as well
 * (index.js, `APP_OWNED`), since a control that is only greyed out is a request away.
 *
 * Null when the app is not linked, or sent no settings (an older app): then the
 * extension's own settings hold, exactly as before.
 */
export async function desktopSettings() {
  const { linked, state } = await desktopView();
  if (!linked || !state?.mode || !state.level || !state.duckAt) return null;
  return { mode: state.mode, duckVolume: state.level / 100, duckAt: state.duckAt };
}

async function rememberState(state) {
  try {
    if (state) await chrome.storage.session.set({ [STATE_KEY]: { ...state, at: Date.now() } });
    else await chrome.storage.session.remove(STATE_KEY);
  } catch { /* rule 4 */ }
}

/**
 * For the popup: is the extension linked with the app right now, and what is the app doing?
 * Read from what the port last said, never asked for — the popup opens in a blink, and a
 * native round trip on every open would be felt.
 */
export async function desktopView() {
  if (!(await desktopAllowed())) return { linked: false, state: null, owns: false };
  try {
    const { [STATUS_KEY]: status, [STATE_KEY]: state } = await chrome.storage.session.get([STATUS_KEY, STATE_KEY]);
    const linked = status?.ok === true;
    // `owns`: the app's settings are the ones in force, and the controls are the app's.
    return { linked, state: state ?? null, owns: linked && !!(state?.mode && state.level && state.duckAt) };
  } catch {
    return { linked: false, state: null, owns: false };
  }
}

export async function desktopAllowed() {
  try {
    return await chrome.permissions.contains({ permissions: ['nativeMessaging'] });
  } catch {
    return false;
  }
}

/**
 * One message to the app. Resolves to `{ ok, error? }` and never rejects: `not-installed`
 * when Chrome finds no host, `not-running` when the relay found no app behind it, and
 * `needs-reload` when the permission is there but this worker cannot use it.
 *
 * WHY `needs-reload` EXISTS. Chrome builds `chrome.runtime` once per context, the first
 * time it is touched, and leaves out the methods the context has no permission for. A
 * permission granted later re-arms the accessor, but the accessor hands back the object
 * it already built (`GetAPIHelper` caches it in `api_object`; read in Chromium's
 * native_extension_bindings_system.cc and api_binding.cc, 2026-09-23). The worker touches
 * `chrome.runtime` at its first line, so after the switch is turned on it has no
 * `sendNativeMessage` until it is started again. Only a reload does that on demand; an
 * offscreen document cannot stand in, since the method is for privileged contexts only.
 */
async function send(message) {
  if (!(await desktopAllowed())) return { ok: false, error: 'off' };
  if (!chrome.runtime.sendNativeMessage) return { ok: false, error: 'needs-reload' };
  try {
    const reply = await chrome.runtime.sendNativeMessage(HOST, message);
    return reply?.ok ? { ok: true } : { ok: false, error: reply?.error === 'not running' ? 'not-running' : 'refused' };
  } catch (e) {
    // "Specified native messaging host not found." — the app is not installed, or has
    // not been started once to register itself.
    return { ok: false, error: /not found/i.test(String(e?.message)) ? 'not-installed' : 'failed' };
  }
}

async function remember(result) {
  try {
    await chrome.storage.session.set({ [STATUS_KEY]: { ...result, at: Date.now() } });
  } catch { /* rule 4: the status line is never worth an exception */ }
}

/**
 * The extension moved the music: `duck`, `restore` or `release`. `providerId` names the
 * AI (claude), `host` is what a person reads (claude.ai); the app lists the tab by it.
 */
export function tellDesktop(event, providerId = null, host = null) {
  (async () => {
    const result = await send({ v: 1, event, provider: providerId ?? undefined, host: host || undefined });
    if (result.error !== 'off') await remember(result);
  })().catch(() => {});
}

/**
 * What plays in the tabs, by name (`YouTube`), so the app's window can say it: the app
 * never touches a browser's audio, and without this it named only the programs it had
 * turned down itself (NativeHost.ToSignal, NowPlaying). Sent when what plays changes
 * (index.js, `playingToDesktop`), an empty list too, which says the tabs hold nothing.
 * Names only — the registry's label, the site's own name for itself, or the host — never
 * a title or a URL. `icon` is the first tab's favicon as a data URL, or null.
 */
export function tellDesktopMusic(names, icon = null) {
  (async () => {
    const result = await send({ v: 1, event: 'music', names, icon: icon ?? undefined });
    if (result.error !== 'off') await remember(result);
  })().catch(() => {});
}

/**
 * The popup's "Open Viblyy Desktop": the app opens its own window, where the settings are
 * while the two are linked (NativeHost.IsOpen). `{ ok, error? }` as for `send`.
 */
export async function openDesktop() {
  return send({ v: 1, event: 'open' });
}

/** For Settings: is the app there and running? Asks it now. */
export async function desktopStatus() {
  if (!(await desktopAllowed())) return { allowed: false };
  const result = await send({ v: 1, event: 'ping' });
  await remember(result);
  // Found now, after Check again or a start: the way back opens at once instead of on the
  // minute's alarm, so music in the tabs follows from the next answer.
  if (result.ok) listenToDesktop().catch(() => {});
  return { allowed: true, ...result };
}

/**
 * After the reload that Settings asks for when the switch is turned on (see `send`): the
 * page closed with the old extension, so it is opened again where the person left it.
 * Only within half a minute of the request, so an unrelated reload never opens a tab.
 */
const RELOAD_KEY = 'vibly/desktop-reload';

export async function reopenSettingsAfterReload() {
  try {
    const { [RELOAD_KEY]: at } = await chrome.storage.local.get(RELOAD_KEY);
    if (!at || Date.now() - at > 30_000) return;
    // Kept, not removed: Settings reads it to refuse a second reload within the minute.
    await chrome.storage.local.set({ [RELOAD_KEY]: at - 30_000 });
    await chrome.runtime.openOptionsPage();
  } catch { /* rule 4: a missing settings tab is never worth an exception */ }
}

// ------------------------------------------------------------------ and back

const LISTEN_ALARM = 'viblyy-desktop-listen';

/**
 * How often a closed port is opened again. The relay stays with the port while the app is
 * closed — it waits for the app itself — so a port only closes when Chrome finds no host
 * (not installed) or the relay died. Once a minute is plenty for either, and an alarm
 * rather than a timer, since the worker sleeps between events whenever no port is open.
 */
const LISTEN_EVERY_MINUTES = 1;

let port = null;
let handlers = null;

/**
 * Opens the port if the switch is on and none is open. Safe to call at every wake-up.
 *
 * `onDuck(from)` and `onRestore(from)` are the app's decisions; `from` is its source
 * (`claude-code`, `claude-desktop`, `hand`). `onGone()` is the app quitting or crashing,
 * and whatever it held down in the tabs should come back up.
 *
 * An open port keeps the worker running (Chrome 105 and later), and that is the point:
 * a duck from the app must reach tabs now, not when something else wakes the worker.
 */
export async function listenToDesktop(on) {
  handlers = on ?? handlers;
  if (!handlers || port) return;
  if (!(await desktopAllowed())) return stopListening();

  chrome.alarms.create(LISTEN_ALARM, { periodInMinutes: LISTEN_EVERY_MINUTES });
  if (!chrome.runtime.connectNative) return;   // needs-reload, as for `send`

  let opened;
  try {
    opened = chrome.runtime.connectNative(HOST);
  } catch {
    return;
  }
  port = opened;

  opened.onMessage.addListener(message => {
    const from = typeof message?.from === 'string' ? message.from : 'desktop';
    switch (message?.event) {
      // The app's own "What to do" rides on its duck, and wins for its turns: Pause chosen
      // in the app pauses the tab too. Anything else, or none (an older app), is the
      // extension's own setting.
      case 'duck': handlers.onDuck(from, message?.mode === 'pause' || message?.mode === 'duck' ? message.mode : null); break;
      case 'restore': handlers.onRestore(from); break;
      case 'state': {
        const state = stateFrom(message);
        rememberState(state);
        // The app's settings are the extension's too: kept here, so they are the same after
        // the app closes as while it ran (index.js, `onSettings`).
        if (state.level || state.mode || state.duckAt) {
          handlers.onSettings?.({ level: state.level, mode: state.mode, duckAt: state.duckAt });
        }
        break;
      }
      case 'gone':
        remember({ ok: false, error: 'not-running' });
        rememberState(null);
        handlers.onGone();
        break;
      // The app is there, perhaps started a moment ago with an empty window: it is told
      // what plays now rather than at the next change (index.js, `onLinked`).
      case 'connected': remember({ ok: true }); handlers.onLinked?.(); break;
    }
  });
  opened.onDisconnect.addListener(() => {
    // Read, or Chrome logs it as unchecked. "Specified native messaging host not found."
    // is the app not installed; the alarm tries again.
    void chrome.runtime.lastError;
    if (port === opened) port = null;
    // No port, no word from the app: the popup must not go on saying it is linked.
    remember({ ok: false, error: 'not-running' });
    rememberState(null);
    handlers?.onGone();
  });
  opened.postMessage({ v: 1, event: 'listen' });
  // The app counts this port as a link; it must also know whether the switch in the popup
  // is on, since an extension switched off ignores every duck it sends (2026-10-14).
  if (handlers.enabled) tellDesktopSwitch(await handlers.enabled());
}

/**
 * The popup's on/off switch, to the app on the open port: `{"event":"switch","on":…}`.
 * Sent after `listen` and at every save of the settings; without a port there is no one to
 * tell, and the next `listen` says it. An app from before this word answers "not understood".
 */
export function tellDesktopSwitch(on) {
  if (!port) return;
  try { port.postMessage({ v: 1, event: 'switch', on: !!on }); } catch { /* closing */ }
}

/** The switch turned off: no port, no alarm. */
export function stopListening() {
  chrome.alarms.clear(LISTEN_ALARM).catch(() => {});
  rememberState(null);
  if (!port) return;
  const closing = port;
  port = null;
  try { closing.disconnect(); } catch { /* already closed */ }
}

chrome.alarms.onAlarm.addListener(alarm => {
  if (alarm.name === LISTEN_ALARM) listenToDesktop().catch(() => {});
});
