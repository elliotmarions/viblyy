/**
 * Viblyy — AI detection (SignalStack tier 1: network)
 *
 * Observes the completion request via chrome.webRequest. Measured on claude.ai the
 * network signal is 0.5–8.9 s ahead of the stop button in the DOM, and the lead
 * grows with the length of the answer. Hence the network is the primary signal and
 * the DOM only a fallback.
 *
 * webRequest is used purely for observation. No webRequestBlocking, no modification
 * — we watch when the stream opens and closes, nothing else.
 */

import { getRegistry, matchesPatterns as matches } from './registry.js';

const STATE_KEY = 'vibly/ai-state';

/**
 * Grace period before an empty request set counts as "the answer is done".
 *
 * It was 300 ms, which is too short. A turn can consist of several streams in a row
 * — tool calls, artifacts — and between them we would otherwise turn the music down
 * and immediately back up. That is exactly the flicker rule 3 is about, and the
 * debounce doesn't catch it because the directions alternate.
 *
 * The cost is that the duck arrives a second later. It falls at the end of an answer
 * you are going to read anyway, so it goes unnoticed — unlike the flicker.
 */
const GRACE_MS = 1200;

/**
 * How long a registered send may wait to be confirmed by the stop button before it
 * counts as forgotten. See `noteDomGenerating` — the window must accommodate a slow
 * session start (measured at 3639 ms) but never reach into the next turn.
 */
const SEND_CONFIRM_WINDOW_MS = 15000;

// ------------------------------------------------------------ pattern matching

// The matching lives in registry.js. We match ourselves rather than letting
// webRequest filter, because the listener has to be registered synchronously at
// startup — before the registry has been read.

async function providerFor(url) {
  const registry = await getRegistry();
  for (const provider of registry.ai ?? []) {
    if (!matches(url, provider.network)) continue;
    // The exclusions exist because /title and /stop_response sit under the same
    // prefix as completion and are also POST — they would otherwise look like answers.
    if (matches(url, provider.networkExclude)) return null;
    return provider;
  }
  return null;
}

// ------------------------------------------------------------ state

/**
 * The MV3 worker sleeps between webRequest events, so the set of in-flight requests
 * must not live in a module variable. The key is tabId, the value is request IDs.
 *
 * Counting requests rather than just setting a flag is necessary: a single turn can
 * contain several overlapping calls, and we only go to IDLE once the last one has
 * actually closed.
 */
async function readState() {
  const stored = await chrome.storage.session.get(STATE_KEY);
  return stored[STATE_KEY] ?? { tabs: {}, activeAiTabId: null, pinnedAiTabId: null, lastTransition: 0 };
}

async function writeState(state) {
  await chrome.storage.session.set({ [STATE_KEY]: state });
}

/**
 * One change to the turn at a time.
 *
 * Every writer here does the same three things — read the object, change it, write it
 * back — and the webRequest listeners are registered UNAWAITED on purpose: a listener
 * that blocks holds up the request. So two events in the same tick both reach
 * `readState()` before either reaches `writeState()`, both start from the same object,
 * and the second write throws the first one away.
 *
 * That is not an exotic interleaving. A turn is several requests on most providers —
 * tool calls, artifacts, a web search — and they overlap by design. Measured with
 * tools/verify-turn-state-race.mjs: two starts fired in one tick left ONE request id in
 * `pending`, and `GENERATING` fired twice for the one turn, so the music was told to
 * come back twice.
 *
 * Both directions are audible, and they are opposites. A lost id ends the turn early —
 * the set empties while a stream is still running, and under `on-response-end` the duck
 * lands in the middle of the answer. A resurrected id never ends it: an id removed by a
 * completion is written back by a start that read the older object, and the duck is held
 * until a sweep takes it away.
 *
 * The mutator runs inside the queue and must therefore not call `readState` or
 * `writeState` itself — it is handed the state to change. `claimControl` is safe to
 * await in there because it takes the state as a parameter rather than fetching its own.
 * What must stay OUTSIDE is the handler call: the consumer reaches back into the music,
 * and a queue that is still held while it does that is a queue waiting on itself.
 *
 * `catch` before `then`, so one failed round cannot block the queue forever — the same
 * pattern as `serialise` in events.js and `syncRegisteredScripts` in index.js. This is
 * the third place in the repo to need it, which is worth saying out loud: read-modify-write
 * against shared storage is the house's recurring hazard, not a one-off.
 */
let stateQueue = Promise.resolve();

function update(mutate) {
  const next = stateQueue.catch(() => {}).then(async () => {
    const state = await readState();
    const result = await mutate(state);
    await writeState(state);
    return result;
  });
  stateQueue = next.catch(() => {});
  return next;
}

// ------------------------------------------------------------ rule 5: who controls

/**
 * Which tab may touch the music right now?
 *
 * A lock always beats focus. `?? null` because a state written before the field
 * existed has `undefined` there, and `undefined !== tabId` would have looked like a
 * lock to nothing — that is, silence instead of automatic behaviour.
 */
function controllingTab(state) {
  return state.pinnedAiTabId ?? state.activeAiTabId ?? null;
}

/**
 * No controlling tab at all — look up the one the user is actually looking at.
 *
 * This happens at browser startup and after the controlling tab is closed: neither
 * `onActivated` nor `onFocusChanged` fires for a state that hasn't changed, so if
 * you are already sitting in an AI tab when Viblyy wakes up, Viblyy doesn't know it.
 *
 * The temptation is to let the first signal take control instead. That looks like it
 * works and does the wrong thing exactly when it matters: the first signal comes
 * just as readily from the background tab writing to itself, and then control is
 * handed to the tab you are not looking at. Here focus is looked up rather than
 * guessed.
 */
async function adoptFocusedAiTab(state) {
  try {
    const [tab] = await chrome.tabs.query({ active: true, lastFocusedWindow: true });
    if (tab?.id == null || !tab.url) return;
    const registry = await getRegistry();
    if (!(registry.ai ?? []).some(p => matches(tab.url, p.match))) return;
    state.activeAiTabId = tab.id;
    log(`no controlling tab — adopting the focused AI tab ${tab.id}`);
  } catch { /* rule 4 */ }
}

/**
 * A lock on a tab that is no longer an AI tab is released.
 *
 * `forgetTab` releases the lock when its tab CLOSES. A tab that stays open and goes
 * somewhere else kept it: a page load is the one url change the worker does not act on
 * (index.js, `tabs.onUpdated`), and for a site Viblyy has no permission on Chrome would
 * not have said where it went anyway. So `controllingTab` answered with a tab that could
 * never have a turn again, every send in the AI tab that was left was "locked — the music
 * is left alone", and the popup, whose list holds AI tabs only, named the tab that was
 * left as the one being followed. Found 2026-10-07; tools/verify-lock-leaves-with-the-tab.mjs.
 *
 * ASKED WHERE THE LOCK IS ABOUT TO DECIDE SOMETHING — a send, a turn starting, the popup's
 * list — rather than watched for. The question is what the tab is now, and `tabs.get`
 * answers exactly that; an event would have to be the right one of several, and the worker
 * sleeps through events. A tab that cannot be read at all is gone, which covers the close
 * the worker never heard. One `tabs.get` per turn, and only while a lock stands.
 *
 * Takes the state it is to change, like `claimControl`, so it is safe inside `update`.
 */
async function releaseStaleLock(state) {
  const pinned = state.pinnedAiTabId ?? null;
  if (pinned === null) return;

  let stillAi = false;
  try {
    const tab = await chrome.tabs.get(pinned);
    const registry = await getRegistry();
    stillAi = !!tab?.url && (registry.ai ?? []).some(p => matches(tab.url, p.match));
  } catch { /* the tab is gone */ }
  if (stillAi) return;

  state.pinnedAiTabId = null;
  if (state.activeAiTabId === pinned) state.activeAiTabId = null;
  log(`the locked tab ${pinned} is no longer an AI tab — control follows focus again`);
}

/**
 * Let a tab take over control, if it may.
 *
 * If the user has locked a tab, nobody takes over, full stop. Otherwise the tab must
 * actually be the one being looked at — a background tab that happens to generate
 * must not snatch control from the tab you are sitting in.
 *
 * Nobody taking over is a valid outcome. If no AI tab is focused either, Viblyy leaves
 * the music alone for that turn, and that is right: better a missing duck than a duck
 * coming from a tab the user isn't even looking at. The next turn in a focused tab
 * sets control.
 */
async function claimControl(state, tabId) {
  await releaseStaleLock(state);
  if ((state.pinnedAiTabId ?? null) !== null) return;
  if (await isTabActive(tabId)) state.activeAiTabId = tabId;
  else if (state.activeAiTabId == null) await adoptFocusedAiTab(state);
  await lockOnceThereIsAChoice(state);
}

/**
 * With a second AI tab open, the controlling tab stops being implicit.
 *
 * Until 2026-09-01 the popup offered "Follow last used" beside the tabs, and control
 * followed focus until someone chose otherwise. Reported as confusing, and the report is
 * right about why: it is a mode dressed as a choice. It sits in the same list as the
 * tabs, so it reads as a fourth tab; it describes a rule rather than naming a thing; and
 * the rule it describes is invisible — a tab you have not touched can hold the music, and
 * the list says nothing about which one does.
 *
 * So the ambiguity is settled the moment it arises, in favour of the tab you just used,
 * and it stays settled until you say otherwise. Every state the picker can be in then
 * names a real tab.
 *
 * DELIBERATELY NOT WITH ONE TAB OPEN. A lock nobody asked for is a setting that only
 * shows itself later — the first time a second tab opens and control does not follow it.
 * With one tab there is no question to answer, and answering it early is how you get a
 * setting the user cannot remember making.
 *
 * Written into the state the caller is already about to persist. The `tabs.query` behind
 * `listAiTabs` costs a round trip, and it is spent once per turn on the path that has
 * already decided something changed — never on the ones that only record.
 */
async function lockOnceThereIsAChoice(state) {
  const controlling = controllingTab(state);
  if (controlling == null) return;

  try {
    const { tabs } = await listAiTabs();
    if (tabs.length < 2) return;

    state.pinnedAiTabId = controlling;
    log(`${tabs.length} AI tabs are open — locked to ${controlling}, the one used last`);
  } catch { /* rule 4: the turn matters more than the lock */ }
}

/**
 * The list for the picker, with the choice already settled.
 *
 * `lockOnceThereIsAChoice` above runs when a turn starts, which is the moment the answer
 * is obvious: the tab you just used. It leaves one state unsettled — two AI tabs open and
 * no turn ever run in either — and that is exactly the state someone can be looking at
 * while the picker is on screen.
 *
 * Unsettled, the picker had to invent a selection to show, and the first turn in either
 * tab would then settle it somewhere else. A dropdown that says one thing and means
 * another for as long as nobody sends a message is worse than the option that was removed.
 *
 * So drawing the picker settles it too. Showing someone a choice and having no answer to
 * it is the contradiction; making the answer real costs one write.
 *
 * The tab in focus wins over the first in the list, because with no history at all that is
 * the only thing on screen that says anything about intent.
 */
export async function aiTabsForPicker() {
  // Before the list is read, so what the popup shows as followed is what is followed.
  await update(releaseStaleLock);

  const info = await listAiTabs();
  if (info.tabs.length < 2) return info;

  const chosen = await update(state => {
    if ((state.pinnedAiTabId ?? null) !== null) return null;

    const pick = info.tabs.find(t => t.id === controllingTab(state))
      ?? info.tabs.find(t => t.active)
      ?? info.tabs[0];

    state.pinnedAiTabId = pick.id;
    return pick;
  });

  if (!chosen) return info;
  log(`the picker was opened with ${info.tabs.length} AI tabs — locked to ${chosen.id}`);

  return { ...info, pinnedTabId: chosen.id, controllingTabId: chosen.id };
}

/**
 * May this tab act, or should the signal only be recorded?
 *
 * The bookkeeping always happens — the turn is running whoever is watching, and if
 * we drop it the tab stays marked as generating forever. It is only the music that
 * is reserved for the controlling tab.
 */
function mayAct(state, tabId, providerId, what) {
  const controlling = controllingTab(state);
  if (controlling === tabId) return true;
  log(`${providerId}: ${what} in tab ${tabId}, but the controlling tab is ${controlling} — ` +
      `the music is left alone (rule 5${(state.pinnedAiTabId ?? null) !== null ? ', locked' : ''})`);
  return false;
}

// ------------------------------------------------------------ events

let handlers = { onGenerating: () => {}, onIdle: () => {}, onResponseStart: () => {}, onWorking: () => {} };

/**
 * An abort is unambiguous: the user pressed stop, the turn is over. The grace period
 * should then be skipped entirely — it only exists to protect against a turn made of
 * several streams, which cannot happen after an abort.
 */
export async function noteAborted(tabId, source, knownId = null) {
  const key = String(tabId);

  const { providerId, allowed } = await update(state => {
    // The caller's id wins over the stored one. Both callers resolve the provider from
    // the tab's URL before they get here, so it is the fresher of the two — and on the
    // first stop in a tab there is no stored one at all: the tab's state is written by
    // the ANSWER, and nothing has answered yet. That is where 'unknown' used to escape.
    const id = knownId ?? state.tabs[key]?.providerId ?? 'unknown';

    /*
      ONLY A TURN THAT IS RUNNING CAN BE STOPPED, whoever says so.

      The network's abort has always been held to that: the aborted stream's
      onErrorOccurred arrives shortly after the click, finds the set already emptied, and
      must not duck a second time. The click was taken at its word, and the sensor reports
      one for any button whose label holds stop, avbryt or cancel — which is the stop
      button and every "Cancel" in every dialog on the site. A Cancel hours after the last
      answer was carried out as a stop: the music went down, with no grace period, until
      the next send. Found 2026-10-07; tools/verify-stop-click-needs-a-turn.mjs.

      Running means a request or the stop button in the tab's books, or — for the click
      alone — a send that nothing has confirmed yet: the stop pressed in the first second,
      before the request has left. A send that old is not a turn any more, by the same
      window `noteDomGenerating` uses.
    */
    const running = (state.tabs[key]?.pending?.length ?? 0) > 0;
    const sentAt = state.pendingSend?.[key];
    const justSent = source !== 'network'
      && typeof sentAt === 'number' && Date.now() - sentAt < SEND_CONFIRM_WINDOW_MS;
    if (!running && !justSent) return { providerId: id, allowed: false };

    // Empty the set of in-flight requests, so neither the stream closing nor a second
    // click finds a turn to end.
    state.tabs[key] = { providerId: id, pending: [] };
    delete state.pendingSend?.[key];

    // The bookkeeping above applies whoever is in control — the turn is over in that
    // tab. But an abort in a tab that doesn't control the music is no reason to duck.
    return { providerId: id, allowed: mayAct(state, tabId, id, 'aborted') };
  });

  if (!allowed) return;

  log(`${providerId}: ABORTED by the user (${source}) — ducking with no grace period`);
  handlers.onIdle({ providerId, tabId, signal: `abort-${source}` });
}

async function onRequestStart(details) {
  // The abort pattern must be tested before the completion match, because it sits
  // under the same prefix and is also POST.
  const registry = await getRegistry();
  for (const p of registry.ai ?? []) {
    if (p.abort?.length && matches(details.url, p.abort)) {
      await noteAborted(details.tabId, 'network', p.id);
      return;
    }
  }

  const provider = await providerFor(details.url);
  if (!provider) return;

  const key = String(details.tabId);

  const { wasIdle, allowed } = await update(async state => {
    const pending = new Set(state.tabs[key]?.pending ?? []);
    const idle = pending.size === 0;

    pending.add(details.requestId);
    // Cleared only when this request opens a turn. The second and third request of one
    // answer must not re-arm the response signal — see onResponseBegan.
    const responded = idle ? false : (state.tabs[key]?.responded ?? false);
    state.tabs[key] = { providerId: provider.id, pending: [...pending], responded };

    // Only a tab the user is actually looking at may take over control. This used to be
    // set by every request, which let a background tab that happened to generate snatch
    // control from the tab you were sitting in.
    await claimControl(state, details.tabId);

    // The request arrived — the pending undo from the DOM sensor isn't needed.
    delete state.pendingSend?.[key];

    // Read inside the queue, because it is a question about the state this round just
    // wrote. Asked afterwards it would be answered by whatever the next round left.
    return { wasIdle: idle, allowed: mayAct(state, details.tabId, provider.id, 'generating') };
  });

  if (!wasIdle) return;

  // Rule 5 applies in BOTH directions, since 2026-08-14. It used to sit only on the
  // duck, and that asymmetry was what ruined the flow with two AI tabs open: a
  // background tab that started writing brought the music back in the middle of your
  // reading, and when that same tab finished, the duck was stopped by the rule — so
  // the music stayed up until the next time YOUR tab completed a whole turn.
  if (!allowed) return;

  log(`${provider.id}: GENERATING (tab ${details.tabId})`);
  handlers.onGenerating({ providerId: provider.id, tabId: details.tabId, signal: 'network' });
}

/**
 * The answer has started arriving. Only interesting under `duckAt: on-response-start`,
 * and the consumer decides that — this file reports what happened, it does not read
 * settings.
 *
 * Fired ONCE per turn. A turn is several requests in a row on most providers — tool
 * calls, artifacts — and every one of them starts a response. Ducking on each would be
 * a no-op after the first, but the log would fill with a line per tool call and the
 * per-mode counter in the stats would count one answer as six. `responded` is cleared
 * where a turn ends and where a new one is announced.
 *
 * WHAT THE HEADERS ACTUALLY SAY is that the turn has started, not that the answer has.
 * On a service that only ever writes prose those are the same moment to within half a
 * second. On one that can search the web first they are not: measured on claude.ai
 * 2026-08-29, the headers landed 1293 ms after Enter and the first character of the
 * answer 7297 ms after it, with a web search in between. Under on-response-start the
 * music went down for the whole search — reported from a real session, and the reason
 * `dom.answerText` now exists on a provider that also has a network pattern.
 *
 * So where the registry carries a MEASURED answer container, the text owns this signal
 * and the headers stay quiet. `responded` is then deliberately NOT booked here — see the
 * comment at the return below, which is the whole of why the deferral works rather than
 * half of it. The turn's own bookkeeping is untouched because it does not happen here:
 * the pending set and `claimControl` are written when the REQUEST starts, and this
 * function only ever decided whether the answer had begun.
 *
 * THE EXCEPTION IS NOW EMPTY, and that is worth stating rather than leaving to be
 * inferred. This paragraph said until 2026-09-01 that chatgpt, gemini and perplexity
 * ducked on the headers exactly as before. All three were measured that morning, and
 * with copilot in the afternoon every provider in the registry carries an answer
 * container — v28. The early return is therefore the rule and this path below it is
 * dead in practice.
 *
 * It stays anyway, and not out of caution: a provider added tomorrow arrives without a
 * container, because measuring one takes a capture and a reading. The headers are what
 * that provider ducks on in the meantime, which is worse than the text and much better
 * than nothing. `tools/verify-answer-outranks-network.mjs` picks its control from the
 * registry rather than by name and skips with a message when no such provider is left —
 * so the day one appears, the rule is tested again without anyone remembering to.
 */
async function onResponseBegan(details) {
  const provider = await providerFor(details.url);
  if (!provider) return;

  const key = String(details.tabId);
  const deferred = !!provider.dom?.answerText;

  const allowed = await update(async state => {
    const tab = state.tabs[key];

    // A response with no request behind it in our books is one that started before the
    // worker woke. Nothing to attach it to, and the turn it belongs to was never seen.
    if (!tab || tab.responded) return null;
    if (deferred) return 'deferred';

    state.tabs[key] = { ...tab, responded: true };
    return mayAct(state, details.tabId, provider.id, 'responding');
  });

  if (allowed === null) return;

  /*
    `responded` IS NOT BOOKED HERE when the text owns the signal, and that is the whole
    of making this work rather than half of it. The flag is what `noteDomWriting` checks
    to see whether this turn's answer has already been claimed — set it on the headers
    and the answer container arrives four seconds later to find the turn spoken for, and
    nothing ducks at all. Leaving it false is what lets the text claim the turn when it
    finally speaks, and `onRequestEnd` clears it either way when the turn ends.

    The cost is that a turn with several completion requests logs this line once per
    request. On claude a turn is one request — the web search happens inside the stream —
    so it is one line, and a noisy log is the right price for not stealing the signal.
  */
  if (allowed === 'deferred') {
    log(`${provider.id}: headers in, deferring to the answer container (tab ${details.tabId})`);
    return;
  }

  if (!allowed) return;

  log(`${provider.id}: RESPONDING (tab ${details.tabId})`);
  handlers.onResponseStart({ providerId: provider.id, tabId: details.tabId, signal: 'network' });
}

async function onRequestEnd(details) {
  const provider = await providerFor(details.url);
  if (!provider) return;

  const key = String(details.tabId);

  const left = await update(state => {
    const pending = new Set(state.tabs[key]?.pending ?? []);
    if (!pending.delete(details.requestId)) return null;

    // An emptied set is the end of the turn, and that is where the response signal is
    // re-armed. While requests are still open it must survive, or the next tool call in
    // the same answer would read as a fresh response.
    state.tabs[key] = {
      providerId: provider.id,
      pending: [...pending],
      responded: pending.size > 0 ? (state.tabs[key]?.responded ?? false) : false,
    };
    return pending.size;
  });

  if (left === null || left > 0) return;

  // A short grace period before we call it done. A turn can consist of two streams in
  // a row, and an IDLE in between would have ducked the music for half a second.
  setTimeout(async () => {
    const latest = await readState();
    if ((latest.tabs[key]?.pending ?? []).length > 0) return;

    // Rule 5: only the controlling AI tab touches the music. A background tab
    // finishing an old answer must not duck while you're working in another.
    if (!mayAct(latest, details.tabId, provider.id, 'done')) return;

    log(`${provider.id}: DONE (tab ${details.tabId})`);
    // `deferredToText` says the duck was handed to the answer container at the start of
    // this turn. The consumer needs it to know whether a turn that ends without an
    // answer signal is a short answer to be left alone or a selector that has rotted —
    // see onIdle in index.js.
    handlers.onIdle({
      providerId: provider.id,
      tabId: details.tabId,
      signal: 'network',
      deferredToText: !!provider.dom?.answerText,
    });
  }, GRACE_MS);
}

// ------------------------------------------------------------ focus (rule 5)

async function isTabActive(tabId) {
  try {
    const tab = await chrome.tabs.get(tabId);
    return !!tab?.active;
  } catch {
    return false;
  }
}

/**
 * Rule 5: only the active or most recently used AI tab controls the music.
 *
 * "Most recently used" has to mean most recently looked at, not most recently
 * requested. Requiring the tab to be focused exactly when the answer finishes would
 * be wrong in the other direction — you would never get silence, because you have
 * typically already switched to the editor.
 */
async function noteFocusedTab(tabId) {
  let tab;
  try { tab = await chrome.tabs.get(tabId); } catch { return; }
  if (!tab?.url) return;

  const registry = await getRegistry();
  const isAi = (registry.ai ?? []).some(p => matches(tab.url, p.match));
  if (!isAi) return;

  await update(state => {
    // The lock is the whole point: looking at another AI tab must not move control.
    // Without this line the choice in the popup released as soon as you clicked over
    // to read what the other tab had come up with.
    if ((state.pinnedAiTabId ?? null) !== null) return;

    if (state.activeAiTabId === tabId) return;
    log(`controlling AI tab: ${state.activeAiTabId} → ${tabId}`);
    state.activeAiTabId = tabId;
  });
}

function initFocusTracking() {
  chrome.tabs.onActivated.addListener(({ tabId }) => { noteFocusedTab(tabId); });

  chrome.windows.onFocusChanged.addListener(async windowId => {
    if (windowId === chrome.windows.WINDOW_ID_NONE) return;
    try {
      const [tab] = await chrome.tabs.query({ active: true, windowId });
      if (tab?.id != null) noteFocusedTab(tab.id);
    } catch { /* the window closed in the meantime */ }
  });
}

// ------------------------------------------------------------ DOM send (rule: resume in time)

/**
 * Measured time from Enter to the completion request going out: 71, 80, 71 — and
 * 4081 ms. If we wait for the request, the user sits with ducked music for four
 * seconds after pressing Enter in that fourth case.
 *
 * Hence the music resumes on the DOM signal, and the request confirms afterwards. If
 * no request arrives it wasn't a real send, and we duck again.
 */
export async function noteUserSent(tabId, confirmWithinMs = 10000, knownId = null) {
  const key = String(tabId);

  const providerId = await update(async state => {
    // A send is the strongest expression of intent there is — the user typed in this
    // tab, just now — and therefore takes over control without the tab needing to be
    // `active`. Except when another tab is locked: then the choice is already made, and
    // it must not be possible to route around it by typing somewhere else. A lock on a
    // tab that has left the service is no choice any more, and goes first.
    await releaseStaleLock(state);
    const pinned = state.pinnedAiTabId ?? null;
    if (pinned !== null && pinned !== tabId) {
      log(`send in tab ${tabId}, but tab ${pinned} is locked — the music is left alone`);
      return null;
    }
    state.activeAiTabId = tabId;
    state.pendingSend = { ...(state.pendingSend ?? {}), [key]: Date.now() };
    // A send is the start of a turn, whatever the last one left behind.
    if (state.tabs[key]) state.tabs[key] = { ...state.tabs[key], responded: false };
    // Same as in noteAborted, and this is the commoner of the two: the FIRST send in a
    // tab always arrives before anything has answered in it.
    return knownId ?? state.tabs[key]?.providerId ?? 'unknown';
  });

  if (providerId === null) return;

  handlers.onGenerating({ providerId, tabId, signal: 'dom-send' });

  // confirmWithinMs 0 means the provider has no request that can confirm the send.
  // Claude Code streams over WebSocket, which webRequest does not see, and the undo
  // below would then always have fired — ten seconds into an answer still being written.
  if (!confirmWithinMs) return;

  setTimeout(async () => {
    const allowed = await update(latest => {
      if (!latest.pendingSend?.[key]) return false;      // the request arrived, all is well
      if ((latest.tabs[key]?.pending ?? []).length > 0) return false;

      delete latest.pendingSend[key];

      // Ten seconds is plenty of time to switch tabs or lock another one. Undoing a
      // send that no longer controls the music would duck something that isn't ours.
      return mayAct(latest, tabId, knownId ?? 'unknown', 'undo');
    });

    if (!allowed) return;

    log(`no request after ${confirmWithinMs} ms — that wasn't a send, ducking again`);
    handlers.onIdle({ providerId: knownId ?? 'unknown', tabId, signal: 'dom-send-rollback' });
  }, confirmWithinMs);
}

/**
 * Which provider applies to a given tab? Used by the DOM sensor.
 *
 * First match wins, so the order in the registry carries meaning: the more specific
 * entry must come first.
 */
export async function providerForTabUrl(url) {
  const registry = await getRegistry();
  return (registry.ai ?? []).find(p => matches(url, p.match)) ?? null;
}

/**
 * Tier 2: the stop button appeared. Only for providers without a network signal —
 * see `completion: "dom"` in the registry.
 */
export async function noteDomGenerating(tabId, providerId) {
  const key = String(tabId);
  const provider = (await getRegistry()).ai?.find(p => p.id === providerId);
  const buttonIsTheAnswer = !provider?.dom?.answerText;

  // If there was a fresh send, the stop button confirms that same turn, it doesn't
  // start a new one. Without this branch the turn is announced twice and the music
  // resumes twice. The debounce in act() isn't enough: it is 250 ms, and the button
  // is measured at 261–262 ms after Enter. And in the measured case where the
  // environment was provisioned it took 3639 ms — no time limit catches that. The
  // idempotence belongs to the turn.
  //
  // The window exists anyway, because providers with confirmWithinMs 0 have no undo
  // timer to clean up pendingSend. An entry left lying around would otherwise swallow
  // the next turn's signal, and the music never came back — worse than the duplication
  // we are fixing. Generous relative to 3639 ms, stingy against a whole session.
  const { confirmsSend, mayRespond, mayGenerate } = await update(async state => {
    const sentAt = state.pendingSend?.[key];
    const confirms = typeof sentAt === 'number' && Date.now() - sentAt < SEND_CONFIRM_WINDOW_MS;

  /*
    Whether the button counts as the answer having started depends on whether anything
    better was measured for this provider. Marking it `responded` unconditionally is
    what made noteDomWriting return early on cowork: the button had already claimed the
    answer fifty seconds before it began.
  */
    state.tabs[key] = { providerId, pending: ['dom'], responded: buttonIsTheAnswer };
    delete state.pendingSend?.[key];
    await claimControl(state, tabId);

    return {
      confirmsSend: confirms,
      mayRespond: buttonIsTheAnswer && mayAct(state, tabId, providerId, 'responding'),
      mayGenerate: mayAct(state, tabId, providerId, 'generating'),
    };
  });

  /*
    THE STOP BUTTON IS ONLY THE ANSWER WHERE NOTHING BETTER HAS BEEN MEASURED.

    It stood here unconditionally between 2026-08-28 and the measurement the same day,
    and that was the whole fault: on cowork the button appears 273 ms after the send and
    the answer begins at 50820 ms. Under `duckAt: on-response-start` the music went down
    half a second after the send and stayed down through fifty seconds of tool work —
    and because a stop button appearing also cancels the pending restore, a second
    message did not bring it back either.

    So a provider with a measured `dom.answerText` gets its response signal from
    `noteDomWriting` instead, and the button goes back to meaning only what it has
    always reliably meant: the turn is running. A provider without one keeps the old
    behaviour, which is right where the turn IS the answer (copilot) and wrong where it
    is not (claude-code, still unmeasured).
  */
  if (mayRespond) {
    log(`${providerId}: RESPONDING (tab ${tabId}, stop button)`);
    handlers.onResponseStart({ providerId, tabId, signal: 'dom-stopbutton' });
  }

  if (confirmsSend) {
    log(`${providerId}: the stop button confirms the send (tab ${tabId})`);
    return;
  }

  if (!mayGenerate) return;

  log(`${providerId}: GENERATING (tab ${tabId}, stop button)`);
  handlers.onGenerating({ providerId, tabId, signal: 'dom-stopbutton' });
}

/**
 * Tier 2: the answer has started being written.
 *
 * The counterpart to `noteDomGenerating`, and the distinction between them is the whole
 * point: that one fires when the turn starts, this one when the answer does. On a chat
 * surface they are the same moment; on an agentic one they were fifty seconds apart in
 * the measurement behind cowork's registry entry.
 *
 * The sensor already holds this to once per turn. `responded` is set here anyway, so a
 * network response arriving afterwards on a provider that has both cannot announce the
 * same answer a second time.
 */
export async function noteDomWriting(tabId, providerId) {
  const key = String(tabId);

  const allowed = await update(async state => {
    if (state.tabs[key]?.responded) return false;
    state.tabs[key] = { providerId, pending: state.tabs[key]?.pending ?? ['dom'], responded: true };
    await claimControl(state, tabId);
    return mayAct(state, tabId, providerId, 'responding');
  });

  if (!allowed) return;

  log(`${providerId}: RESPONDING (tab ${tabId}, answer text)`);
  handlers.onResponseStart({ providerId, tabId, signal: 'dom-answer-text' });
}

/**
 * Tier 2: the tools are working again, mid-turn.
 *
 * The counterpart to `noteDomWriting`, and what makes an interleaved turn work. Code
 * writes a sentence, runs commands, then writes the real answer; without this the music
 * went down at that first sentence and stayed down through the commands, which is what
 * "far too early" meant when it was reported.
 *
 * `responded` is cleared, so the prose that follows the commands is announced as its own
 * beginning rather than swallowed as a continuation of the first.
 */
export async function noteDomWorking(tabId, providerId) {
  const key = String(tabId);

  const allowed = await update(state => {
    if (!state.tabs[key]?.responded) return false;   // nothing has been announced to undo
    state.tabs[key] = { ...state.tabs[key], responded: false };
    return mayAct(state, tabId, providerId, 'working');
  });

  if (!allowed) return;

  log(`${providerId}: WORKING again (tab ${tabId})`);
  handlers.onWorking({ providerId, tabId, signal: 'dom-working-text' });
}

/** Tier 2: the stop button disappeared — the turn is over. */
export async function noteDomIdle(tabId, providerId) {
  const key = String(tabId);

  const allowed = await update(state => {
    // If it disappeared without ever having been seen, we have no turn to end. That can
    // happen on a page load, and must not duck the music by itself.
    if (!(state.tabs[key]?.pending ?? []).length) return false;

    state.tabs[key] = { providerId, pending: [] };
    delete state.pendingSend?.[key];
    return mayAct(state, tabId, providerId, 'done');
  });

  if (!allowed) return;

  // No extra grace period here. It exists because a turn can consist of two streams
  // in a row; the stop button knows nothing about streams, it knows about the turn —
  // and the sensor has already waited out its own settle window.
  log(`${providerId}: DONE (tab ${tabId}, stop button)`);
  handlers.onIdle({ providerId, tabId, signal: 'dom-stopbutton' });
}

/**
 * Tier 2: a question card is up, and the turn is waiting for you.
 *
 * It ends the turn, because to the person at the keyboard that is what it is: the model
 * has stopped and it is their move. Measured 2026-09-19, a turn that asks with options
 * writes no answer text, and on Code the stop button stands for as long as the card
 * waits — so neither the answer signal nor the stop button ever said so.
 *
 * `pending` is emptied, so the stop button going a moment later on the chat finds no turn
 * to end and cannot duck a second time — a second duck would take a share of the volume
 * already taken. `responded` is set, so nothing written before the next send announces
 * again. Answering the card is a send, reported by the sensor, and that opens the next
 * turn in the ordinary way.
 *
 * Only a turn that is running. A card on a page nobody has sent from is an old question
 * in a conversation opened again, and the sensor holds that back too.
 */
export async function noteDomWaiting(tabId, providerId) {
  const key = String(tabId);

  const allowed = await update(state => {
    if (!(state.tabs[key]?.pending ?? []).length && !state.pendingSend?.[key]) return false;

    state.tabs[key] = { providerId, pending: [], responded: true };
    delete state.pendingSend?.[key];
    return mayAct(state, tabId, providerId, 'done');
  });

  if (!allowed) return;

  log(`${providerId}: WAITING FOR YOU (tab ${tabId}, question card)`);
  handlers.onIdle({ providerId, tabId, signal: 'dom-question' });
}

// ------------------------------------------------------------ registration

function addListeners(urls) {
  if (!urls.length) return;
  const filter = { urls, types: ['xmlhttprequest', 'other'] };
  chrome.webRequest.onBeforeRequest.addListener(d => { onRequestStart(d); }, filter);
  // The moment the answer begins arriving, as opposed to the moment the request left.
  // Observation only, like the other three: the listeners are registered without an
  // extraInfoSpec, so Chrome sends no headers and no body — only url, tabId, requestId.
  chrome.webRequest.onResponseStarted.addListener(d => { onResponseBegan(d); }, filter);
  chrome.webRequest.onCompleted.addListener(d => { onRequestEnd(d); }, filter);
  chrome.webRequest.onErrorOccurred.addListener(d => { onRequestEnd(d); }, filter);
}

/**
 * The listeners must be registered synchronously when the worker starts. It can fall
 * asleep at any time, and a filter set after an await will miss events.
 *
 * Hence the filter comes from the manifest's host_permissions, which can be read
 * synchronously. `<all_urls>` works technically but makes Chrome warn — rightly:
 * asking to see all traffic when you only have rights to thirteen domains is asking
 * for more than you need, and it shows in a store review.
 *
 * Origins the user added themselves are registered shortly after. In the worst case
 * they may miss an event during the first fraction of a worker start; the next turn
 * is caught.
 */
export function initAiDetection(callbacks) {
  handlers = { ...handlers, ...callbacks };

  if (!chrome.webRequest) {
    log('webRequest permission missing — AI detection is off');
    return false;
  }

  const fromManifest = chrome.runtime.getManifest().host_permissions ?? [];
  addListeners(fromManifest);

  // Everything granted beyond the manifest is a site the user chose, and detection is
  // allowed to watch all of it. The loopback origin used to be the one exception —
  // granted to reach the desktop app rather than to be observed — and filtering it out
  // was what kept the promise that Viblyy never sees addresses to services you didn't
  // choose. Nothing is granted for a non-observation purpose any more.
  const observable = origins => (origins ?? []).filter(o => !fromManifest.includes(o));

  chrome.permissions.getAll().then(({ origins }) => {
    const extra = observable(origins);
    if (extra.length) {
      addListeners(extra);
      log(`also listening on ${extra.length} added origin(s)`);
    }
  }).catch(() => { /* silent */ });

  chrome.permissions.onAdded.addListener(({ origins }) => {
    addListeners(observable(origins));
  });

  initFocusTracking();

  log(`AI detection active (${fromManifest.length} domains)`);
  return true;
}

/** Clears out tabs that have closed, so the state doesn't grow forever. */
export async function forgetTab(tabId) {
  await update(state => {
    delete state.tabs[String(tabId)];
    if (state.activeAiTabId === tabId) state.activeAiTabId = null;

    // A lock to a closed tab is worse than no lock: `controllingTab` answers with an id
    // that can never match, and then Viblyy never touches the music again. Silently, and
    // with nothing in the interface to explain why.
    if ((state.pinnedAiTabId ?? null) === tabId) {
      state.pinnedAiTabId = null;
      log(`the locked tab ${tabId} was closed — control follows focus again`);
    }
  });
}

// ------------------------------------------------------------ pick controlling tab

/**
 * Open AI tabs, for the picker in the popup.
 *
 * `chrome.tabs.query({})` enumerates everything, but `url` and `title` are only
 * filled in for origins we have host permission to — the same rule as in
 * `findAudibleTabs`. We also filter on the tab matching a provider, so what leaves
 * this function is never anything other than AI tabs.
 *
 * The title comes along because it is the only thing that tells two tabs on the same
 * service apart. "Claude" and "Claude" is useless when the choice is the whole point.
 */
export async function listAiTabs() {
  const [registry, state] = await Promise.all([getRegistry(), readState()]);

  let tabs = [];
  try { tabs = await chrome.tabs.query({}); } catch { /* rule 4 */ }

  const out = [];
  for (const tab of tabs) {
    if (tab.id == null || !tab.url) continue;
    const provider = (registry.ai ?? []).find(p => matches(tab.url, p.match));
    if (!provider) continue;
    out.push({
      id: tab.id,
      providerId: provider.id,
      label: provider.label ?? provider.id,
      title: tab.title ?? '',
      active: !!tab.active,
    });
  }

  return {
    tabs: out,
    pinnedTabId: state.pinnedAiTabId ?? null,
    controllingTabId: controllingTab(state),
  };
}

/**
 * Lock control to a tab, or release it with `null`.
 *
 * Lives in `storage.session` and not in `storage.local` on purpose. A tab id means
 * nothing after a browser restart — it then points at someone else's tab, or at none
 * — and a lock that outlives its own object is exactly the kind of silent failure
 * that is hardest to understand.
 */
export async function setPinnedAiTab(tabId) {
  await update(state => {
    state.pinnedAiTabId = tabId ?? null;

    // The lock also sets the focus trail. If you release it afterwards, control should
    // stay where you chose it, not jump back to some tab you happened to look at half
    // an hour ago.
    if (tabId != null) state.activeAiTabId = tabId;
  });
  log(tabId == null
    ? 'lock released — control follows the tab you used last'
    : `tab ${tabId} controls the music until the lock is released`);
  return listAiTabs();
}

/** Used by the popup to show which signal is actually carrying right now. */
export async function detectionStatus() {
  const [state, registry] = await Promise.all([readState(), getRegistry()]);
  return {
    hasWebRequest: !!chrome.webRequest,
    registryVersion: registry.version,
    activeAiTabId: state.activeAiTabId,
    pinnedAiTabId: state.pinnedAiTabId ?? null,
    controllingTabId: controllingTab(state),
    tabs: state.tabs,
    providers: (registry.ai ?? []).map(p => ({ id: p.id, label: p.label, signal: 'network' })),
  };
}

function log(...a) { console.log('[Vibly/ai]', ...a); }
