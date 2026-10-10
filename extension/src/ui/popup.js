/**
 * Viblyy — popup.
 *
 * Holds no truth of its own. All state lives in the service worker; the popup
 * reads and writes. It only exists while it's open, so it must never become the
 * place where anything important is stored.
 */

const send = (cmd, extra = {}) =>
  chrome.runtime.sendMessage({ channel: 'vibly/control', cmd, ...extra });

let settings = null;

// ------------------------------------------------------------ status

/*
  THE CARD NAMES NO SERVICE, since 2026-09-16.

  It named two: the music service on the line, the AI in the sub-line, and a chip for
  each beside them. All of it true, and none of it the question the card answers — which
  is what Viblyy is doing right now. Which brands are involved is the one thing the reader
  can already see, in the two tabs they have just come from.

  The picker below keeps its names, because telling two tabs apart is the whole of its
  job. tools/verify-status-names.mjs holds both halves: the card quiet, the picker not.

  With the labels went the popup's own copy of the registry — naming services was all it
  was ever fetched for here. The picker's labels arrive from the worker with the tabs.
*/

/**
 * One state at a time.
 *
 * `sub` is null when there is nothing to say that isn't already on screen. The
 * sub-line used to explain every control on its own, abstractly and always — but
 * everything it said could be read off the controls just below. Now it only speaks
 * about what cannot be read anywhere else.
 */
function showStatus({ line, sub = null, state = '', fix = null, meter = null }) {
  document.getElementById('status').className = state ? `status ${state}` : 'status';
  document.getElementById('status-line').textContent = line;

  /*
    The level card's number, written here and nowhere else.

    Every caller states it, including the ones where there is none, because a card left
    over from the state before would show a level that is no longer true. Null hides the
    card: with Viblyy off, no music, or a tab it cannot reach, there is no level of its
    own to show.
  */
  document.getElementById('level').hidden = meter == null;
  document.getElementById('level-value').textContent = meter ?? '';

  const subEl = document.getElementById('status-sub');
  subEl.hidden = !sub;
  subEl.textContent = sub ?? '';

  const slot = document.getElementById('status-fix');
  if (fix) {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'btn primary fix-btn';
    button.textContent = fix.label;
    button.addEventListener('click', fix.onClick);
    slot.replaceChildren(button);
  } else {
    slot.replaceChildren();
  }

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

/*
  VIBLYY DESKTOP IN THE POPUP, since 2026-09-25.

  With the app linked, the music in the tabs follows Claude Code and Claude Desktop too —
  and someone working there who opened this popup read "No AI tab is open yet", which was
  true of the browser and false of what Viblyy was doing for them. Two things say it now:
  the mark in the header, that the two are linked, and the sub-line, what the app's turn is
  doing, in the same phase words the tabs use.

  Neither the app nor the service is named in the card. The service not, by the rule above:
  never "Claude Code is working". The app not, because it is named already — in the
  header's mark and in the hand-off panel right under the card — and "Viblyy Desktop:"
  before every phase made four of it on one small screen (removed on report 2026-09-25).
  The phase words are the tabs' own, so the card reads the same whoever is answering.
  tools/verify-status-names.mjs holds both.
*/
const DESKTOP_PHASE = {
  working: 'Working on the answer.',
  waiting: 'Waiting for your approval.',
  answered: 'The answer is finished.',
};

/** What the app's turn is doing, as a sub-line; null when the app has nothing to add. */
function desktopSub(desktop) {
  const state = desktop?.linked ? desktop.state : null;
  if (!state) return null;
  if (state.paused) return 'Paused in the app.';
  return DESKTOP_PHASE[state.phase] ?? 'Waiting for the answer.';
}

/** The mark in the header: shown while the port to the app is open and the app answers. */
function paintDesktopLink(desktop) {
  document.getElementById('desktop-link').hidden = !desktop?.linked;
}

/*
  THE MINI CURVE, as the flyout draws it (desktop/Viblyy/Ui/Flyout.cs, `DrawMini`): the
  last fifteen minutes left to right, up while the music plays, down while Viblyy holds
  it, a short ramp at each edge, and a dot at now. The dips are the worker's (`dips` in the
  session state, index.js): start and end times and nothing else.
*/
const CURVE_WINDOW_MS = 15 * 60_000;
let lastDips = [];

function paintCurve(dips = [], now = Date.now()) {
  lastDips = dips;
  const svg = document.getElementById('level-curve');
  const W = 300, UP = 6, DOWN = 38, RAMP = 4;
  const from = now - CURVE_WINDOW_MS;
  const x = t => Math.min(1, Math.max(0, (t - from) / CURVE_WINDOW_MS)) * (W - 4);

  const points = [[0, UP]];
  for (const d of dips) {
    const x0 = x(d.start);
    const x1 = x(d.end ?? now);
    // A dip narrower than its two ramps would draw a line that crosses itself.
    const r = Math.min(RAMP, Math.max(0, (x1 - x0) / 2));
    if (d.start > from) points.push([x0, UP], [x0 + r, DOWN]);
    else points[points.length - 1] = [0, DOWN];
    if (d.end != null) points.push([x1 - r, DOWN], [x1, UP]);
  }
  const nowX = x(now);
  const last = points[points.length - 1];
  if (last[0] < nowX) points.push([nowX, last[1]]);

  // The points are kept on the element as well as drawn, so what the curve says can be
  // read back (verify-level-card.mjs) without parsing a polyline. Its colour is the
  // card's (`--state` in popup.html): green while the music is up, the brand's ink while
  // it is down.
  svg.dataset.dips = String(dips.length);
  svg.querySelector?.('polyline')?.setAttribute('points', points.map(p => p.map(n => n.toFixed(1)).join(',')).join(' '));
  const dot = svg.querySelector?.('circle');
  dot?.setAttribute('cx', nowX.toFixed(1));
  dot?.setAttribute('cy', String(points[points.length - 1][1]));
}

async function renderStatus() {
  let s;
  try { s = await send('status'); } catch { s = null; }

  paintDesktopLink(s?.desktop);
  takeSettingsFrom(s);
  paintCurve(s?.session?.dips ?? []);

  if (!s) {
    showStatus({ line: "Couldn't reach Viblyy.", state: 'err' });
    return;
  }

  if (!s.settings?.enabled) {
    // No sub-line: the switch next to it is visibly off already, and a sentence
    // explaining what "off" means is one more line, not help.
    showStatus({ line: 'Viblyy is off' });  // no level: nothing is being held down
    return;
  }

  // Origins rather than labels: nothing is named any more, and the only question this
  // list is asked is whether anything is playing at all.
  const music = [...new Set((s.audibleTabs ?? []).filter(t => t.origin).map(t => t.origin))];
  const blocked = (s.blockedTabs ?? []).length;

  // Who is driving? From the same list the picker is drawn from, so the two can
  // never say different things about the same situation.
  const ai = s.aiTabs ?? {};
  const driving = (ai.tabs ?? []).find(t => t.id === ai.controllingTabId) ?? null;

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
    // Paused by the setting, or by Viblyy Desktop's own choice for its turn: then the
    // state holds paused tabs and none turned down, whatever the setting says.
    const paused = s.settings.mode === 'pause'
      || ((s.session?.pausedTabs ?? []).length > 0 && (s.session?.duckedTabs ?? []).length === 0);
    showStatus({
      // Paused is a state of its own in the picture even though it shares the card's
      // tint: the bars on the cover stand still rather than move.
      state: paused ? 'ducking paused' : 'ducking',
      // The one number the card exists to show — and no number under pause, where there
      // is no level, only silence.
      meter: paused ? 'Paused' : `${level} %`,
      // The app's words since 2026-10-10 (WindowText, "Music down"). The line said the
      // level too, "Turned down to 15 %", while the number was small; it is the card's
      // largest thing now, and saying it twice was once too many.
      line: paused ? 'Music paused' : 'Music down',
      // Null on the manual routes, which have no turn behind them. The main line is
      // true on its own there, and a guess would be worse than silence.
      //
      // Put down by Viblyy Desktop, the turn is the app's, and so is its phase: the
      // extension's own duckAt did not choose this moment.
      sub: by === 'desktop'
        ? (s.desktop?.state?.phase === 'working' ? 'The answer is being written.' : DESKTOP_PHASE.answered)
        : by
          ? (atStart ? 'The answer is being written.' : 'The answer is finished.')
          : null,
    });
    return;
  }

  // Opened on a tab that plays on a site Viblyy may not touch yet: the site is offered by
  // name, once (the worker's `activeSite`). Not for a call, and not for a silent tab —
  // opening Viblyy on any page must not read as a request for it.
  const site = s.activeSite;
  if (site?.audible && !site.allowed && !site.call) {
    const name = site.name;
    showStatus({
      state: 'warn',
      line: `Music on ${name} isn't followed yet`,
      sub: 'Allow Viblyy on this site once, and it turns the music down here too.',
      fix: { label: `Allow on ${name}`, onClick: () => allowSite(site.pattern) },
    });
    return;
  }

  if (!music.length && blocked) {
    // An important distinction: something is playing, but Viblyy may not touch it.
    // Without this text it looks as if no music was found at all. And a warning
    // without a way out is a dead end, hence the button: Viblyy cannot read which site
    // a tab it may not touch is on, so it takes the person there, and opening the popup
    // on that tab offers the site by name (above).
    //
    // The tab may be a call: its address is hidden like any other, so it cannot be told
    // apart here. The line therefore promises only what the tab will show, and says that a
    // call is left alone, so landing on Meet and being offered nothing is not a surprise.
    const tab = s.blockedTabs[0];
    showStatus({
      state: 'warn',
      line: "Something is playing, but Viblyy can't reach the tab",
      sub: 'Go to that tab and open Viblyy there. Calls are always left alone.',
      fix: { label: 'Go to the tab', onClick: () => goToTab(tab) },
    });
    return;
  }

  // Opened on a call that is the only sound: say so, rather than "No music playing" with
  // people talking, or a way to a tab that has nothing to offer. The call's own address is
  // visible here (`activeTab`), so it is not among the blocked tabs above.
  if (site?.audible && site.call && !music.length) {
    showStatus({
      line: `Viblyy leaves calls on ${site.name} alone`,
      sub: 'Music in other tabs still goes down while AI answers.',
    });
    return;
  }

  // No tab of its own to follow is not nothing to follow while the app is linked: the
  // music in Chrome moves with Claude Code and Claude Desktop, and the app moves the rest.
  const fromDesktop = desktopSub(s.desktop);

  if (!music.length) {
    showStatus({ line: 'No music playing', sub: fromDesktop });
    return;
  }

  if (!driving) {
    showStatus({
      // Up is up, with or without an AI to follow: the card is green while music plays.
      state: 'live',
      meter: '100 %',
      line: 'Music playing',
      sub: fromDesktop ?? 'No AI tab is open yet.',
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
    meter: '100 %',
    line: 'Music playing',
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
      idle: 'Waiting for the answer.',
      working: 'Working on the answer.',
      answering: 'Writing the answer.',
    }[phase],
  });
}

/**
 * Chrome asks "Read and change your data on <site>?", and a yes lasts. request() is called
 * in the click itself: an await before it and Chrome no longer counts the gesture (the same
 * rule as options.js `toggle`). The worker hears the grant (`permissions.onAdded`),
 * registers its scripts for the site, and reaches the open tab at the next duck.
 */
function allowSite(pattern) {
  chrome.permissions.request({ origins: [pattern] })
    .then(() => renderStatus())
    .catch(() => {});
}

/** Brings a tab Viblyy cannot reach to the front, so the popup can be opened on it. */
function goToTab(tab) {
  if (!tab) return;
  chrome.tabs.update(tab.id, { active: true }).catch(() => {});
  if (tab.windowId != null) chrome.windows.update(tab.windowId, { focused: true }).catch(() => {});
  window.close();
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
  // Stepped aside for the hand-off panel while Viblyy Desktop is linked; see `paint`.
  section.hidden = ownedByApp;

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

  // The value beside the slider, as the app writes it: "15 %".
  document.getElementById('duckVolumeOut').textContent = `${value} %`;

  slider.style.setProperty('--pct', `${(value / Number(slider.max)) * 100}%`);

  // At the floor, why it stops there: someone dragging all the way down to get silence
  // ends up at 1 % and wonders why, and the answer belongs where the hand is. The rows
  // have no line under their names since 2026-10-10, so it is the slider's own tip and
  // what a screen reader is told; the settings page says it in a sentence.
  const atFloor = value <= Number(slider.min);
  slider.title = atFloor ? 'The lowest level is 1%. For silence, choose Pause above.' : '';
  slider.setAttribute('aria-valuetext', atFloor
    ? '1 percent, the lowest level. For silence, choose Pause.'
    : `${value} percent of the volume`);
}

/*
  WHILE VIBLYY DESKTOP IS LINKED, THE WORK HAPPENS IN THE APP. Since 2026-09-25.

  "What to do", "Turn down to" and the picker step aside, and one panel stands in their
  place: "Working in Viblyy Desktop", what the app has chosen, a button to open it, and
  the way back — close the app and the controls return, and the extension runs on its own.
  One place to set the music up, so the tabs and the players outside Chrome never do
  different things for the same answer.

  Replaced rather than greyed out. Three dimmed controls were tried first, and a control
  that cannot be used is a question — why won't it move? — where this panel is the answer.
  The worker refuses the change too (index.js, `APP_OWNED`), so this is the picture of a
  rule and not the rule itself.

  The on/off switch stays the extension's: it turns Viblyy off in this browser, which the
  app has no say in.
*/
let ownedByApp = false;

/** What the app has chosen, in a line: the same words as its Settings. */
function handoffLine(s) {
  return s.mode === 'pause'
    ? 'Pauses the music when the answer is ready.'
    : `Turns the music down to ${Math.round(s.duckVolume * 100)} % when the answer is ready.`;
}

function paint() {
  document.getElementById('enabled').checked = !!settings.enabled;
  paintSegment('mode', settings.mode);

  const pct = Math.round(settings.duckVolume * 100);
  document.getElementById('duckVolume').value = String(pct);
  paintVolume();

  document.getElementById('handoff').hidden = !ownedByApp;
  document.getElementById('handoff-sub').textContent = ownedByApp ? handoffLine(settings) : '';
  document.getElementById('mode-section').hidden = ownedByApp;

  // The duck level is meaningless in pause mode.
  document.getElementById('volume-section').hidden = ownedByApp || settings.mode === 'pause';
}

/**
 * The status answer carries the settings in force and whether the app owns them. Painted
 * when that changes, or whenever the app owns them — the app's choices can change while
 * the popup is open. Not otherwise: a repaint mid-drag would snap the slider back to the
 * saved value under the hand.
 *
 * The picker is drawn again only when the ownership turns: it has to come back when the
 * app closes, and it must not be rebuilt under an open dropdown for any lesser reason.
 */
function takeSettingsFrom(s) {
  const owns = !!s?.desktop?.owns;
  if (!s?.settings || (!owns && !ownedByApp)) return;
  const turned = owns !== ownedByApp;
  ownedByApp = owns;
  settings = s.settings;
  paint();
  if (turned) renderTabs().catch(() => {});
}

document.getElementById('openDesktop').addEventListener('click', async () => {
  const result = await send('open-desktop').catch(() => null);
  // Opened: the popup has done its part, and the window is where the reader is going.
  if (result?.ok) window.close();
});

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
  if (value && !ownedByApp) patch({ mode: value });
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

// ------------------------------------------------------------ the way to the link

/**
 * "Link with Viblyy Desktop", shown on Windows while the switch in Settings is off (see
 * popup.html). Hidden for good by its cross, and by the switch turned on: once someone has
 * found the switch, they know where it is. Settings writes the same key (options.js).
 */
const INVITE_HIDDEN_KEY = 'vibly/desktop-invite-hidden';

async function renderInvite() {
  const invite = document.getElementById('desktop-invite');
  try {
    const [platform, linked, stored] = await Promise.all([
      chrome.runtime.getPlatformInfo(),
      chrome.permissions.contains({ permissions: ['nativeMessaging'] }),
      chrome.storage.local.get(INVITE_HIDDEN_KEY),
    ]);
    invite.hidden = platform?.os !== 'win' || linked === true || stored?.[INVITE_HIDDEN_KEY] === true;
  } catch {
    invite.hidden = true;   // rule 4: a suggestion is never worth an exception
  }
}

// Settings at the switch: the page reads the hash, scrolls to it and marks it.
document.getElementById('linkDesktop').addEventListener('click', async () => {
  await chrome.tabs.create({ url: chrome.runtime.getURL('src/ui/options.html#desktop') }).catch(() => {});
  window.close();
});

document.getElementById('hideInvite').addEventListener('click', async () => {
  document.getElementById('desktop-invite').hidden = true;
  await chrome.storage.local.set({ [INVITE_HIDDEN_KEY]: true }).catch(() => {});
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

// Time moves the curve even when nothing is written: the dot walks right and old dips
// leave on the left. Once every ten seconds is as smooth as a fifteen-minute axis needs.
// Guarded because the tests run this file in a bare context with no interval at all.
if (typeof setInterval === 'function') setInterval(() => paintCurve(lastDips), 10_000);

// ------------------------------------------------------------ start

(async () => {
  const s = await send('status').catch(() => null);
  settings = s?.settings ?? { enabled: true, mode: 'duck', duckVolume: 0.15, resumeMode: 'respect-manual' };
  ownedByApp = !!s?.desktop?.owns;

  paint();
  await Promise.all([renderStatus(), renderTabs(), renderInvite()]);
})();
