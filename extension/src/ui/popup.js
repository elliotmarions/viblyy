/**
 * Viblyy — popup.
 *
 * Holds no truth of its own. All state lives in the service worker; the popup
 * reads and writes. It only exists while it's open, so it must never become the
 * place where anything important is stored.
 */

const send = (cmd, extra = {}) =>
  chrome.runtime.sendMessage({ channel: 'vibly/control', cmd, ...extra });

let registry = { music: [], ai: [] };
let settings = null;

// ------------------------------------------------------------ status

function labelFor(origin, kind) {
  const entry = (registry[kind] ?? []).find(p =>
    (p.match ?? []).some(m => {
      try { return new RegExp('^' + m.replace(/[.+^${}()|[\]\\]/g, '\\$&').replace(/\*/g, '.*') + '$').test(origin + '/'); }
      catch { return false; }
    }));
  return entry?.label ?? origin.replace(/^https?:\/\//, '');
}

/**
 * An AI service by id rather than by origin.
 *
 * The worker records who ended a turn as a provider id, not a label — a label is a
 * derived fact and would go stale in storage the day the registry renames one. The id
 * is resolved here instead, the same way `serviceChip` already takes one.
 */
function aiLabelFor(providerId) {
  return (registry.ai ?? []).find(p => p.id === providerId)?.label ?? providerId;
}

const SVG = 'http://www.w3.org/2000/svg';

function icon(href) {
  const svg = document.createElementNS(SVG, 'svg');
  svg.setAttribute('class', 'icon');
  svg.setAttribute('aria-hidden', 'true');
  const use = document.createElementNS(SVG, 'use');
  use.setAttribute('href', href);
  svg.append(use);
  return svg;
}

/** A music service as a chip. */
function musicChip(label) {
  const el = document.createElement('span');
  el.className = 'chip';
  el.dataset.kind = 'music';
  el.append(icon('#i-music'), document.createTextNode(label));
  return el;
}

/**
 * The AI service controlling the music, in that service's own brand colour.
 *
 * The chip used to show how many services were allowed — but they all sit in the
 * manifest and are allowed from install, so that number never changed. What varies
 * is who is driving, and that is also the answer to the question you ask when you
 * open the popup in the middle of something: why did it turn down just now?
 *
 * The colour carries nothing on its own. The name sits next to it, and the chip
 * has the same shape whatever the service — see `.chip` in popup.html.
 */
function serviceChip(providerId, label) {
  const el = document.createElement('span');
  el.className = 'chip';
  el.dataset.svc = providerId;
  el.append(icon('#i-ai'), document.createTextNode(label));
  return el;
}

/**
 * One state at a time.
 *
 * `sub` is null when there is nothing to say that isn't already on screen. The
 * sub-line used to explain every control on its own, abstractly and always — but
 * everything it said could be read off the controls just below. Now it only speaks
 * about what cannot be read anywhere else.
 */
function showStatus({ line, sub = null, state = '', chips = [], fix = null, level = 0 }) {
  document.getElementById('status').className = state ? `status ${state}` : 'status';
  document.getElementById('status-line').textContent = line;

  /*
    The strip's ceiling, written here and nowhere else.

    Every caller states its level, including the ones where it is zero, because a rule in
    the stylesheet cannot know what the slider says and an inline property that is only
    written sometimes is a property left over from the state before. Clamped because it
    comes from settings, and settings are storage: a number out of range would size the
    card rather than fail.
  */
  const pct = Math.min(100, Math.max(0, Math.round(level)));
  document.getElementById('status-strip').style.setProperty('--lvl', `${pct}%`);

  const subEl = document.getElementById('status-sub');
  subEl.hidden = !sub;
  subEl.textContent = sub ?? '';

  const slot = document.getElementById('status-fix');
  if (fix) {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'fix-btn';
    button.textContent = fix.label;
    button.addEventListener('click', fix.onClick);
    slot.replaceChildren(button);
  } else {
    slot.replaceChildren();
  }

  document.getElementById('status-chips').replaceChildren(...chips);
}

/**
 * Where the controlling tab is in its turn: `idle`, `working` or `answering`.
 *
 * Both fields come from the detector's own record in `status().detection.tabs`, keyed
 * by tab id as a string. `pending` holds the signals that opened the turn and have not
 * been answered yet; `responded` says the answer itself has been announced — the same
 * flag `duck` acts on under `on-response-start`.
 *
 * A turn with nothing pending is over: `responded` is reset with it, in ai-detector.js,
 * so `idle` cannot be read as a stale `answering`. That is why this needs no timestamp
 * and no expiry of its own — the readout can only be as stale as the state it renders,
 * and the refresh below keeps that to one storage write.
 */
function turnPhase(s, tabId) {
  const turn = s.detection?.tabs?.[String(tabId)];
  if (!(turn?.pending ?? []).length) return 'idle';
  return turn.responded ? 'answering' : 'working';
}

async function renderStatus() {
  let s;
  try { s = await send('status'); } catch { s = null; }

  if (!s) {
    showStatus({ line: "Couldn't reach Viblyy.", state: 'err' });
    return;
  }

  if (!s.settings?.enabled) {
    // No sub-line: the switch next to it is visibly off already, and a sentence
    // explaining what "off" means is one more line, not help.
    showStatus({ line: 'Viblyy is off' });  // level 0: nothing is being held down
    return;
  }

  const music = [...new Set(
    (s.audibleTabs ?? []).filter(t => t.origin).map(t => labelFor(t.origin, 'music')),
  )];
  const blocked = (s.blockedTabs ?? []).length;

  // Who is driving? From the same list the picker is drawn from, so the two can
  // never say different things about the same situation.
  const ai = s.aiTabs ?? {};
  const driving = (ai.tabs ?? []).find(t => t.id === ai.controllingTabId) ?? null;
  const chips = [
    ...music.map(musicChip),
    ...(driving ? [serviceChip(driving.providerId, driving.label)] : []),
  ];

  // Is Viblyy holding a duck right now? That is the only state you cannot read off
  // the controls, and therefore the only one that earns a sub-line.
  const holding = ((s.session?.duckedTabs ?? []).length + (s.session?.pausedTabs ?? []).length) > 0;

  if (holding) {
    const level = Math.round((s.settings.duckVolume ?? 0.15) * 100);

    // The name comes from the worker's record of the turn, not from `driving`: the
    // latter is whichever tab has the controls now, which is a different tab the moment
    // you switch while the music is down.
    //
    // WHAT THE TURN IS DOING DEPENDS ON THE MODE, and saying it wrong is worse than
    // saying nothing. Under `on-response-end` the duck follows a finished answer, so
    // "finished writing" is the whole truth. Under `on-response-start` it follows the
    // answer STARTING — the model is still writing while the music is down, and the
    // line said it had finished. That was the only mode-blind sentence in the readout,
    // and it was wrong for every user of the mode this line matters most in.
    const by = s.session?.duckedBy ?? null;
    const atStart = s.settings.duckAt === 'on-response-start';
    showStatus({
      // Paused is a state of its own in the picture even though it shares the card's
      // tint: the strip stands flat and still rather than low and moving.
      state: s.settings.mode === 'pause' ? 'ducking paused' : 'ducking',
      // The one number the strip exists to show — and zero under pause, where there is
      // no level, only silence.
      level: s.settings.mode === 'pause' ? 0 : level,
      line: s.settings.mode === 'pause' ? 'Music is paused' : `Turned down to ${level} %`,
      // Null on the manual routes, which have no turn behind them. The main line is
      // true on its own there, and a guess would be worse than silence.
      sub: by
        ? `${aiLabelFor(by)} ${atStart ? 'is writing the answer.' : 'finished writing.'}`
        : null,
      chips,
    });
    return;
  }

  if (!music.length && blocked) {
    // An important distinction: something is playing, but Viblyy may not touch it.
    // Without this text it looks as if no music was found at all. And a warning
    // without a way out is a dead end, hence the button.
    showStatus({
      state: 'warn',
      level: 100,
      line: "Something is playing, but Viblyy can't reach the tab",
      sub: 'Allow the service and Viblyy can control the volume.',
      chips,
      fix: { label: 'Grant access', onClick: () => chrome.runtime.openOptionsPage() },
    });
    return;
  }

  if (!music.length) {
    showStatus({ line: 'No music playing', chips: driving ? [chips.at(-1)] : [] });
    return;
  }

  if (!driving) {
    showStatus({
      level: 100,
      line: `${music[0]} is playing`,
      sub: 'No AI tab is open yet.',
      chips,
    });
    return;
  }

  /*
    THE MUSIC BEING UP IS THREE DIFFERENT SITUATIONS, and until now they all read
    "Spotify is playing".

    That is the half of the turn Viblyy spends deliberately doing nothing, and it is the
    half that looks broken. Under `on-response-start` the whole point of the answer
    containers measured into the registry is that the music STAYS UP while the model
    thinks, searches and runs tools — fifteen seconds on gemini, up to twenty-eight on
    perplexity. A readout that says the same thing before you send, while the model
    works, and while the answer streams cannot tell "waiting on purpose" from "not
    working", and the one it looks like is the wrong one.

    The phase is read rather than guessed: `pending` is the turn the detector is holding
    open and `responded` is whether the answer has been announced. Both are already on
    `status()`, so this costs no new bookkeeping — it was only never shown.
  */
  const phase = turnPhase(s, driving.id);

  showStatus({
    state: 'live',
    level: 100,
    line: `${music[0]} is playing`,
    /*
      THREE PHASES, THREE WORDS, AND NO MECHANISM.

      The first version of these lines carried a promise each — what Viblyy would do next
      — on the reasoning that "working" with the music up reads as a fault unless
      something says it is deliberate. That was the wrong half to argue with. What made
      the old readout unreadable was that it said the SAME thing in every phase, so it
      could not be read as a progression at all. Once the phases differ, the sequence
      does the explaining: waiting, working, writing, and the box changing under your
      eyes is the evidence that Viblyy is following the turn.

      The clauses were answering a question nobody had asked by the time they were read,
      and paying for it in a line that had to be read twice. Removed on report, twice, a
      minute apart — which is how long it took to notice that the second one was the
      same mistake as the first.

      The mode is not named either. `on-response-start` and `on-response-end` differ in
      WHEN the music comes down, and the box already says that by coming down; the
      setting that decides it is two rows below on the same screen.
    */
    sub: {
      idle: `Waiting for ${driving.label}.`,
      working: `${driving.label} is working.`,
      answering: `${driving.label} is writing.`,
    }[phase],
    chips,
  });
}

// ------------------------------------------------------------ controlling tab

/*
  NOTHING IS WRITTEN UNDER THE PICKER.

  A line used to sit below the dropdown with a sentence per state: one for a locked tab,
  one for a single tab, one for none. All three described a control that was already
  describing itself. The dropdown names the tab it is watching, so "only this tab turns
  the music down" repeats the row above it in words; and the empty state says "Waiting
  for an AI tab" from inside the control, where it cannot be read as being about
  something else. What was left was a paragraph that changed under the reader without
  ever telling them anything the picker had not.

  Removed on report 2026-09-02. `tools/verify-ui-copy.mjs` holds the absence, because a
  help line grows back one state at a time.
*/

/**
 * The name of a tab. The page title first — it is the only thing that tells two
 * tabs on the same service apart, and that is exactly the case the picker exists
 * for. Chrome appends the service name to the title, so it is stripped again to
 * avoid saying it twice on a row that is already too narrow.
 */
function tabName(tab) {
  const title = (tab.title ?? '').trim();
  if (!title) return tab.label;

  /*
    The label is escaped because it is DATA, not pattern. It comes from the registry,
    and the registry is fetched — so a label carrying `(` built an unterminated group
    and `new RegExp` threw, in a function that runs while the picker is being drawn.
    The picker would have gone blank on a file nobody here wrote. The remote file is
    validated before it is applied and a label has to be a string, but "a string" is not
    "a safe pattern", and this is the line where the difference matters.
  */
  const label = String(tab.label ?? '').replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  const trimmed = title.replace(new RegExp(`\\s*[-–—|]\\s*${label}\\s*$`, 'i'), '').trim();
  return trimmed || tab.label;
}

let pinnedTabId = null;

/**
 * The picker is a dropdown, not a vertical list.
 *
 * The list grew 39 px per open AI tab, so the popup's height differed from day to
 * day — and with three tabs it scrolled. A dropdown costs 34 px however many
 * services are running, which makes the height predictable.
 */
async function renderTabs(info) {
  const section = document.getElementById('control-section');
  const select = document.getElementById('aiTabs');
  info ??= await send('ai-tabs').catch(() => null);

  // No answer from the worker is not the same as no tabs open, and the picker must
  // not speak for a worker it never reached. The status box above already says Viblyy
  // couldn't be reached; a row claiming to wait for a tab would be a second, softer
  // and untrue account of the same failure.
  if (!info) {
    section.hidden = true;
    return;
  }
  section.hidden = false;

  /*
    The section stays on the page with no AI tab open, and names the state rather than
    leaving the spot empty. The threshold used to be two tabs, then one; at none the
    section disappeared altogether, and the reason it should not is the same one that
    brought it back for a single tab. A control that comes and goes cannot be found
    when it is wanted, and someone who looks for it and sees nothing cannot tell
    "nothing to choose between" from "broken".

    The dropdown is disabled because there is nothing in it to open, and nothing is
    sent to the worker: there is no tab to lock, and no choice to record.
  */
  if (!(info.tabs ?? []).length) {
    const waiting = document.createElement('option');
    waiting.textContent = 'Waiting for an AI tab';
    select.replaceChildren(waiting);
    select.disabled = true;
    return;
  }

  /*
    ONE TAB IS NOT A CHOICE, so the dropdown does not open on one.

    The empty state has always been disabled because a menu with nothing in it answers a
    click with silence. A single tab is the same control with the same nothing behind it:
    the menu opens onto one row, and that row is the line already showing on the closed
    select. The reader pays a click and a repaint to be told what they were being told.

    Disabled and not hidden, and the row keeps naming the tab. The label above asks which
    tab Viblyy is watching and with one open there is a real answer; what goes is the
    invitation to change it, because there is nothing to change it to. `--text-3` on a
    disabled select is 5,2:1 light and 6,0:1 dark, so the name is still read — it reads as
    a statement rather than a control, which is what it is.

    The threshold is 2 and it is the same number as `lockOnceThereIsAChoice` in
    ai-detector.js. That is not a coincidence to be kept in step by hand: the worker locks
    nothing until a second tab exists, so below two there is no lock for this control to
    move. It is the same fact said on the two surfaces that have to agree about it.

    Written as a value on every draw, not raised in one branch and cleared in another. The
    single-tab state is not terminal the way the empty one is — a second tab can appear
    while the popup is open — and a flag left true would hand that redraw a dead control.
  */
  select.disabled = info.tabs.length < 2;

  const pinned = info.pinnedTabId;
  pinnedTabId = pinned;

  /*
    EVERY ROW IS A TAB. "Follow last used" stood first in this list until 2026-09-01 and
    was reported as confusing — correctly, and the reason is that it is a mode dressed as
    a choice. It sat among the tabs so it read as one more tab; it named a rule instead of
    a thing; and the rule was invisible, because a tab you had not touched could be
    holding the music and the list said nothing about which one did.

    It is gone, and with it the question of what is selected when nothing is: the worker
    settles that the moment a second tab appears, in favour of the tab you used last. See
    `lockOnceThereIsAChoice` in ai-detector.js. So `pinnedTabId` is only null here while
    there is nothing to choose between, and `controllingTabId` covers that case.

    The rows are named rather than phrased as an instruction. "Lock to X" earned its verb
    while it stood against an option that did not lock; alone in a list where choosing is
    the only thing that can happen, the verb is on every row and therefore on none.
  */
  const options = info.tabs.map(tab => {
    const option = document.createElement('option');
    option.value = String(tab.id);
    option.textContent = tabName(tab);
    // The full name in the tooltip — the dropdown truncates long titles.
    option.title = tabName(tab);
    return option;
  });

  select.replaceChildren(...options);

  // Never a value that is not a tab in the list. `pinnedTabId` is the answer whenever
  // there was a question; `controllingTabId` answers the single-tab case, where the
  // worker deliberately locks nothing.
  const selected = pinned ?? info.controllingTabId ?? info.tabs[0].id;
  select.value = String(info.tabs.some(t => t.id === selected) ? selected : info.tabs[0].id);
}

/**
 * The answer from `pin-ai-tab` has the same shape as `ai-tabs`, so the redraw is
 * done on that instead of on a fresh call. Two calls could have shown two
 * different truths.
 */
async function pick(value) {
  // No `auto` any more, so no null: every value in the list is a tab id.
  const info = await send('pin-ai-tab', { tabId: Number(value) }).catch(() => null);
  await renderTabs(info);
  await renderStatus();
}

document.getElementById('aiTabs').addEventListener('change', ev => pick(ev.target.value));

// ------------------------------------------------------------ controls

function paintSegment(id, value) {
  for (const button of document.querySelectorAll(`#${id} button`)) {
    button.setAttribute('aria-pressed', String(button.dataset.value === value));
  }
}

/**
 * The number and the filled part of the slider come from the same value. Keeping
 * them in two places let them drift apart mid-drag.
 */
function paintVolume() {
  const slider = document.getElementById('duckVolume');
  const value = Number(slider.value);

  const out = document.getElementById('duckVolumeOut');
  out.replaceChildren(document.createTextNode(String(value)));
  const unit = document.createElement('small');
  unit.textContent = ' %';
  out.append(unit);

  slider.setAttribute('aria-valuetext', `${value} percent of the volume`);
  slider.style.setProperty('--pct', `${(value / Number(slider.max)) * 100}%`);

  // The slider bottoms out at 1 %, so someone dragging all the way down to get
  // silence ends up there and wonders why. The answer belongs where the hand is —
  // but only then. An explanation always on screen is one more line, not help.
  const help = document.getElementById('volumeHelp');
  const atFloor = value <= Number(slider.min);
  help.hidden = !atFloor;
  help.textContent = atFloor ? 'The lowest level is 1%. For silence, choose Pause above.' : '';
}

function paint() {
  document.getElementById('enabled').checked = !!settings.enabled;
  paintSegment('mode', settings.mode);

  const pct = Math.round(settings.duckVolume * 100);
  document.getElementById('duckVolume').value = String(pct);
  paintVolume();

  // The duck level is meaningless in pause mode.
  document.getElementById('volume-section').hidden = settings.mode === 'pause';
}

async function patch(changes) {
  settings = await send('settings', { patch: changes });
  paint();
  await renderStatus();
}

document.getElementById('enabled').addEventListener('change', ev => {
  patch({ enabled: ev.target.checked });
});

document.getElementById('mode').addEventListener('click', ev => {
  const value = ev.target.closest('button')?.dataset.value;
  if (value) patch({ mode: value });
});

// Live preview: while the slider is dragged the music is turned down to that value
// with a short fade, so you hear the level instead of guessing at a percentage.
const slider = document.getElementById('duckVolume');
let previewQueued = false;
let previewInFlight = null;
let released = false;

slider.addEventListener('input', () => {
  paintVolume();
  released = false;

  // The slider fires faster than a message can go there and back. Without throttling
  // they pile up in a queue and the number runs ahead of the sound — it sounds like
  // lag when it is a queue. One per animation frame is plenty for the ear.
  if (previewQueued) return;
  previewQueued = true;
  requestAnimationFrame(() => {
    previewQueued = false;

    // Released since the frame was queued. Then restore is already on its way, and a
    // preview landing after it turns the music down again with nothing to bring it
    // back: `restore` clears `volumeBeforeDuck` once the ramp finishes, so the next
    // preview measures the restored volume as a new baseline and lowers from there.
    // The music then stays at the ducked level until some later AI turn cleans up.
    if (released) return;
    previewInFlight = send('preview', { volume: Number(slider.value) / 100 }).catch(() => {});
  });
});

// Sent without being awaited, and to the worker rather than the popup's own console:
// the popup is a window that can be torn down mid-handler, and its console goes with
// it. The markers show how far the release got.
const mark = text => { send('log', { text }).catch(() => {}); };

slider.addEventListener('change', async () => {
  mark(`release at ${slider.value} %`);
  released = true;

  // The last preview must have landed before restore goes out. They are two separate
  // round trips through the service worker and the order between them is not given —
  // measured in tools/verify-preview-restore.mjs, where a preview after restore
  // leaves the music at 0.120 of 0.800.
  await previewInFlight;
  previewInFlight = null;
  mark('preview awaited');

  await patch({ duckVolume: Number(slider.value) / 100 });
  mark('level saved');

  // Unconditional. What to leave behind is decided per element in the tap, which is
  // the only party that knows who owned the duck when the drag began — the popup used
  // to read a snapshot at the start and guess from that.
  await send('preview-end').catch(() => {});
});

document.getElementById('openOptions').addEventListener('click', () => {
  chrome.runtime.openOptionsPage();
});

/**
 * The readout follows the turn while you watch it.
 *
 * Naming the phases is only half the job: the popup drew itself once at open and then
 * stood still, so a turn that moved on while the window was up left the box describing
 * a moment that had passed. On the phase that lasts longest — the model working, up to
 * twenty-eight seconds on perplexity — a still picture is wrong for most of the time it
 * is on screen.
 *
 * Driven by storage rather than by a timer. Both the session state and the detector's
 * turn record live in `storage.session`, so every transition this box can show is a
 * write to that area and nothing else has to be polled. A popup that is closed costs
 * nothing, which a timer would not have been.
 *
 * Coalesced with a short delay because one transition is several writes — the duck
 * writes ducked tabs and the turn record separately — and rendering each of them would
 * paint states that were never true for longer than a frame.
 *
 * The picker is deliberately NOT redrawn here. It is a `select` the user may have open
 * at this moment, and rebuilding its options under an open dropdown loses the choice
 * being made. It changes only when a tab opens or closes, which the status line already
 * reports in words.
 */
let refreshQueued = false;
chrome.storage.onChanged.addListener((_changes, area) => {
  if (area !== 'session' || refreshQueued) return;
  refreshQueued = true;
  setTimeout(() => {
    refreshQueued = false;
    renderStatus().catch(() => { /* the box already says what it can */ });
  }, 150);
});

// ------------------------------------------------------------ start

(async () => {
  try {
    registry = await fetch(chrome.runtime.getURL('src/registry/providers.json')).then(r => r.json());
  } catch { /* labels fall back to the domain name */ }

  const s = await send('status').catch(() => null);
  settings = s?.settings ?? { enabled: true, mode: 'duck', duckVolume: 0.15, resumeMode: 'respect-manual' };

  paint();
  await Promise.all([renderStatus(), renderTabs()]);
})();
