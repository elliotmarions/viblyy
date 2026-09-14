/**
 * WHEN the music gets out of the way, and what the volume does in between.
 *
 * `duckAt` has two modes and they move the duck to opposite ends of a turn:
 *
 *   on-response-end    the music comes back at the send and drops when the answer is
 *                      finished. The drop is the notification. This is what Viblyy has
 *                      always done and is the default.
 *   on-response-start  the music drops as the answer begins arriving, stays down while
 *                      it is read, and comes back at the next send.
 *
 * The second one cannot be built out of the first by moving one call, and this file
 * exists for the reason why. Under on-response-start the send and the first byte of the
 * reply are a fraction of a second apart — measured, cowork's stop button lands 268 and
 * 380 ms after Enter — so a restore at the send would raise the volume and drop it again
 * inside half a second. That is the flicker rule 3 exists to prevent, and it is a
 * failure nothing else here would catch: the END STATE IS CORRECT in both designs. The
 * music is down either way. Only a reading taken across the window tells them apart.
 *
 * So the assertions below are about the ORDER AND TIMING of what was sent to the music
 * tab, not about where the volume ended up. `timeline()` keeps every command with the
 * millisecond it was issued, and the central case asserts on an interval rather than on
 * a value.
 *
 * The delay is read out of index.js rather than written here. A test carrying its own
 * copy of the constant would keep passing after someone changed the real one.
 *
 *   node tools/verify-duck-timing.mjs
 */

import { readFileSync } from 'node:fs';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const WORKER_SRC = readFileSync(url('../extension/src/background/index.js'), 'utf8');

const problems = [];

// ------------------------------------------------------------ the constant, not a copy

const named = WORKER_SRC.match(/const\s+RESTORE_DELAY_MS\s*=\s*(\d+)/);
if (!named) {
  problems.push('index.js has no `RESTORE_DELAY_MS` — the delay is a magic number again');
}
const DELAY = named ? Number(named[1]) : 2000;
if (named && (DELAY < 500 || DELAY > 10000)) {
  problems.push(`RESTORE_DELAY_MS is ${DELAY} ms, which is outside anything the measurements support`);
}
// The point of a named constant is that the number is not ALSO sitting in the logic.
// Comments are where the choice is argued and must be allowed to name it, so they are
// stripped before counting — otherwise the check would punish the explanation.
const CODE_ONLY = WORKER_SRC.replace(/\/\*[\s\S]*?\*\//g, '').replace(/^\s*\/\/.*$/gm, '');
const bare = (CODE_ONLY.match(/(?<![\w.])2000(?![\w.])/g) ?? []).length;
if (bare > 1) {
  problems.push(`the literal 2000 appears ${bare} times in index.js code beside the constant — it has escaped again`);
}

// ------------------------------------------------------------ the browser

/*
  THE NETWORK-TIER STAND-IN IS BUILT BY HAND, and it had to become one.

  It was claude until 2026-08-29, chatgpt until 2026-09-01 and gemini for a few hours the
  same day. Everything below case 2 is about WHEN the restore lands relative to the
  response headers, so it needs a provider for which the headers are still the answer
  signal — and a provider stops being one the day it gets a measured `dom.answerText`.
  Gemini got one, and with it EVERY shipped provider now has an answer container. There
  is no real network-tier provider left to borrow.

  The previous comment here predicted exactly this and called it a better problem than a
  silent pass. It is: a stand-in spliced into the registry cannot quietly stop testing
  what it claims to, the way a real provider can by being improved somewhere else.

  IT IS NOT SHIPPED. The entry below exists only in this file, and is pushed into the
  copy the worker fetches. Nothing writes it to providers.json, and verify-registry-guard
  would object if anything did.

  THE NUMBERS BEHIND THE CONSTANT ARE STILL CHATGPT'S, four turns on 2026-08-28. That was
  worth saying when gemini stood in and it is worth saying now: what this supplies is a
  provider that reaches the network tier at all, not a second reading of the delay.
  Case 2's comment holds the measurement itself.
*/
const NETWORK_TIER_STAND_IN = {
  id: 'network-tier-stand-in',
  label: 'Network tier stand-in',
  match: ['*://network-tier.test/*'],
  network: ['*://network-tier.test/completion*'],
  send: { source: 'dom', confirmWithinMs: 10000 },
  dom: { input: '#prompt' },
  heuristic: { enabled: false },
};

const AI = { id: 11, url: 'https://network-tier.test/chat', active: true, audible: false };
const COWORK = { id: 12, url: 'https://claude.ai/cowork/x', active: false, audible: false };
const MUSIC = { id: 21, url: 'https://open.spotify.com/x', active: false, audible: true };

const COMPLETION = 'https://network-tier.test/completion';

let openTabs = [AI, COWORK, MUSIC];
const commands = [];

const local = new Map();
const session = new Map();

function area(store) {
  return {
    async get(key) {
      if (key == null) return Object.fromEntries(store);
      const out = {};
      for (const k of [].concat(key)) if (store.has(k)) out[k] = store.get(k);
      return out;
    },
    async set(items) { for (const [k, v] of Object.entries(items)) store.set(k, v); },
    async remove(key) { for (const k of [].concat(key)) store.delete(k); },
    onChanged: { addListener() {} },
  };
}

/*
  AN INSTALLATION THAT PREDATES THE SETTING. Settings written before `duckAt` existed,
  seeded before the worker is imported so the first read the worker ever does is this
  one. Scenario 1 is that this must come out as on-response-end without a migration.
*/
local.set('vibly/settings', { enabled: true, mode: 'duck', duckVolume: 0.15, resumeMode: 'respect-manual' });

const messageListeners = [];
const web = { start: [], responded: [], end: [] };

function autoStub(name) {
  return new Proxy(() => undefined, {
    get(_t, prop) {
      if (prop === 'then') return undefined;
      if (prop === 'addListener') return () => {};
      return autoStub(`${name}.${String(prop)}`);
    },
    apply() { return autoStub(`${name}()`); },
  });
}

const ns = (name, obj) => new Proxy(obj, {
  get: (t, prop) => (prop in t ? t[prop] : autoStub(`${name}.${String(prop)}`)),
});

globalThis.chrome = new Proxy({
  storage: ns('storage', { local: area(local), session: area(session) }),
  runtime: ns('runtime', {
    id: 'vibly-test',
    getURL: p => url(`../extension/${p}`).href,
    getManifest: () => manifest,
    onMessage: { addListener: l => messageListeners.push(l) },
    lastError: null,
  }),
  permissions: ns('permissions', {
    getAll: async () => ({ origins: manifest.host_permissions, permissions: [] }),
    contains: async () => false,
  }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    executeScript: async () => [],
  }),
  webRequest: ns('webRequest', {
    onBeforeRequest: { addListener: l => web.start.push(l) },
    onResponseStarted: { addListener: l => web.responded.push(l) },
    onCompleted: { addListener: l => web.end.push(l) },
    onErrorOccurred: { addListener: () => {} },
  }),
  tabs: ns('tabs', {
    query: async q => {
      let out = [...openTabs];
      if (q?.audible) out = out.filter(t => t.audible);
      if (q?.active) out = out.filter(t => t.active);
      return out;
    },
    get: async id => {
      const tab = openTabs.find(t => t.id === id);
      if (!tab) throw new Error('no such tab');
      return tab;
    },
    sendMessage: async (tabId, msg) => {
      // The volume over time. `volume` is kept because the assertion is about what the
      // music tab was actually told, and "restore" with no volume and "duck to 0.15"
      // are different instructions that a list of names alone would flatten.
      if (msg?.channel === 'vibly/music-cmd') {
        commands.push({ at: Date.now(), tabId, cmd: msg.cmd, volume: msg.volume ?? null });
      }
      return { ok: true, affected: 1 };
    },
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  if (!String(u).startsWith('file:')) throw new Error('network disabled in the test');
  const data = JSON.parse(readFileSync(new URL(u), 'utf8'));
  // The stand-in goes first: providerForTabUrl takes the first hit, and nothing else
  // claims network-tier.test anyway.
  if (Array.isArray(data.ai)) data.ai = [NETWORK_TIER_STAND_IN, ...data.ai];
  return { ok: true, json: async () => data };
};

await import('../extension/src/background/index.js');
const detector = await import('../extension/src/background/ai-detector.js');

const wait = ms => new Promise(r => setTimeout(r, ms));

const control = (cmd, extra = {}) => new Promise(resolve => {
  for (const l of messageListeners) l({ channel: 'vibly/control', cmd, ...extra }, { id: 'vibly-test', url: chrome.runtime.getURL('src/ui/popup.html') }, resolve);
});

let reqId = 0;
let mark = Date.now();

/** Everything the music tab was told since the last `reset()`, with offsets in ms. */
function timeline() {
  return commands
    .filter(c => c.cmd === 'duck' || c.cmd === 'restore')
    .map(c => ({ cmd: c.cmd, at: c.at - mark, volume: c.volume }));
}
function reset() { commands.length = 0; mark = Date.now(); }

const shape = () => timeline().map(c => c.cmd).join(' → ') || '(nothing)';

/** The request leaves. Under on-response-start this arms the delayed restore. */
function requestOut(tab = AI) {
  const details = { tabId: tab.id, requestId: `r${++reqId}`, url: COMPLETION };
  for (const l of web.start) l(details);
  return details;
}
const responseBegins = d => { for (const l of web.responded) l(d); };
const requestDone = d => { for (const l of web.end) l(d); };

await wait(80);

// ============================================================ 1: nothing changed for anyone

const status = await control('status');
if (status?.settings?.duckAt !== 'on-response-end') {
  problems.push(`an installation that predates the setting reads as ${JSON.stringify(status?.settings?.duckAt)}, not 'on-response-end'`);
}

/*
  And the behaviour itself, not only the value: restore at the send, duck when the
  answer is finished. Reading the setting is not the same claim as running on it.
*/
reset();
const t1 = requestOut();
await wait(120);
requestDone(t1);
await wait(1500);                       // GRACE_MS is 1200
if (shape() !== 'restore → duck') {
  problems.push(`the old behaviour changed: expected restore → duck, got ${shape()}`);
}

// ============================================================ 2: the interval that matters

await control('settings', { patch: { duckAt: 'on-response-start' } });
await wait(50);

/*
  THE CENTRAL CASE, and it asserts the opposite of what it used to.

  It used to require that the volume never rose between the request leaving and the
  answer arriving — the flicker rule, applied to the send. Against a real provider that
  rule had one consequence and only one: the music never came back. Measured on chatgpt
  2026-08-28 with tools/inspect-ai-provider.js, four turns, the SSE response headers
  landed 430, 654, 730 and 1183 ms after Enter, and every one of them cancelled a restore
  scheduled 2000 ms out.

  The requirement as it was finally stated: down as soon as the answer starts, up as soon
  as you send. So the send restores now, and the shape of an ordinary turn is
  restore → duck. The flicker is real — the first answer text was measured at 914 to
  1882 ms, so the volume rises and falls inside about a second — and it is the accepted
  cost, not an oversight.

  The response is still fired at a third of the delay, so a restore that had merely moved
  rather than become immediate would land inside the window below and be caught.
*/
reset();
const t2 = requestOut();
await wait(Math.round(DELAY / 3));
responseBegins(t2);
await wait(DELAY + 400);                // well past the old delay, so a late one shows up

const window2 = timeline();
const rose2 = window2.find(c => c.cmd === 'restore');
if (!rose2) {
  problems.push(`the send did not bring the music back: ${shape()}`);
} else if (rose2.at > DELAY / 4) {
  problems.push(`the send restored after +${rose2.at} ms — it is still being made to wait`);
}
const fell2 = window2.find(c => c.cmd === 'duck');
if (!fell2) {
  problems.push(`the answer began and the music was not ducked: ${shape()}`);
} else if (rose2 && fell2.at < rose2.at) {
  problems.push(`the duck came before the restore: ${shape()}`);
}
// One duck, not one per request in the turn.
if (window2.filter(c => c.cmd === 'duck').length !== 1) {
  problems.push(`one answer produced ${window2.filter(c => c.cmd === 'duck').length} ducks: ${shape()}`);
}
// And nothing lifts it again while the answer is still arriving. This is where the
// flicker rule still lives: it governs the answer, not the send.
if (fell2 && window2.some(c => c.cmd === 'restore' && c.at > fell2.at)) {
  problems.push(`the volume was raised again while the answer was arriving: ${shape()}`);
}

/*
  The same turn continuing. Tool calls and artifacts are further requests inside one
  answer, and each of them starts a response. The music is already down; what must not
  happen is a second duck, which would be a no-op to the ear but would count itself
  twice in the per-mode statistics that decide the future default.
*/
reset();
const t2b = requestOut();
await wait(30);
responseBegins(t2b);
await wait(120);
if (timeline().some(c => c.cmd === 'duck')) {
  problems.push(`a second stream inside one answer ducked again: ${shape()}`);
}
requestDone(t2);
requestDone(t2b);
await wait(1500);

// Under on-response-start the end of the answer is not a duck.
if (timeline().some(c => c.cmd === 'duck')) {
  problems.push(`the end of the answer ducked as well, in the mode that ducks at the start: ${shape()}`);
}

/*
  NOR IS IT THE RESTORE. The music stays down from the moment the answer began until the
  next send, and that is the whole point of the mode: the quiet is for reading in.

  Restoring here was tried on 2026-08-28, as the fix for a music that could never come
  back, and rejected the same day by the person who reported the original fault — it
  lifts the volume over the answer while it is being read. The way back up is the send.
*/
if (timeline().some(c => c.cmd === 'restore')) {
  problems.push(`the end of the answer raised the volume, over an answer being read: ${shape()}`);
}

/*
  THE SECOND TURN, because "works once" and "works" are different claims.

  This is the case that no assertion covered while the mode was broken. Everything above
  it once passed against a Viblyy that had lost the ability to raise the volume at all:
  each case asserted that the volume did NOT rise, and silence satisfied all of them. A
  full turn, twice, is the only shape that catches it.
*/
reset();
const t2c = requestOut();                 // the second send
await wait(Math.round(DELAY / 3));
responseBegins(t2c);
await wait(300);
const seq2c = timeline().map(c => c.cmd).join(' → ');
if (seq2c !== 'restore → duck') {
  problems.push(`the second turn of the session gave ${seq2c || '(nothing)'}, not restore → duck`);
}
requestDone(t2c);
await wait(1500);

/*
  THE EXCEPTION, and the reason `onIdle` reads the signal rather than the mode alone.

  `dom-send-rollback` is not an answer finishing. It is the sensor withdrawing an Enter
  that led to no request within `confirmWithinMs`, and the restore that Enter caused has
  to be taken back. Restoring on it would turn every stray Enter in a composer into music
  that comes up and stays up.
*/
reset();
await detector.noteUserSent(AI.id, 120);
await wait(600);                          // past confirmWithinMs, so the undo has fired
const undo = timeline();
if (!undo.some(c => c.cmd === 'duck')) {
  problems.push(`an Enter that led to no request was not taken back: ${shape()}`);
}

// ============================================================ 3: a send that is never answered

/*
  Nothing comes back — the request fails, the user navigates away, the service is down —
  and the music must not stay down waiting for an answer that is not coming.

  This case used to be the argument FOR the delay: the restore it was waiting on arrived
  at 2000 ms, late but reliably. Now the send has already raised the volume before this
  scenario begins, so what is asserted is that nothing takes it back down again. The
  failure it guards against is unchanged; only the moment the music returns has moved.
*/
reset();
const t3 = requestOut();
await wait(150);                         // the restore runs through storage, not inline
const back = timeline().find(c => c.cmd === 'restore');
if (!back) {
  problems.push(`the send did not bring the music back: ${shape()}`);
} else if (back.at > DELAY / 4) {
  problems.push(`the restore came at +${back.at} ms — the send is still being made to wait`);
}

await wait(DELAY + 400);                 // long past where the old schedule would have fired
const window3 = timeline();
if (window3.some(c => c.cmd === 'duck')) {
  problems.push(`no answer came and the music went down anyway: ${shape()}`);
}
if (window3.filter(c => c.cmd === 'restore').length > 1) {
  problems.push(`one send produced ${window3.filter(c => c.cmd === 'restore').length} restores: ${shape()}`);
}

// The turn is closed before moving on. A request left open would leave the tab
// permanently mid-answer, and the next scenario would be measuring that instead.
requestDone(t3);
await wait(1500);

// ============================================================ 4: the agentic turn

/*
  THE CASE THIS WHOLE MECHANISM EXISTS FOR, and the one that shipped broken.

  On cowork the stop button appears 273 ms after the send and the answer begins at
  50820 ms — measured 2026-08-28, and written up in the provider's registry entry. The
  first version treated the button as the answer, so the music went down half a second
  after the send and stayed down through fifty seconds of tool work.

  The assertion is therefore about the GAP, not the end state. Both designs end with the
  music down; only a reading taken while the tools are running tells them apart. The
  wait below stands in for those fifty seconds — shortened, because what is being
  measured is that nothing happens during it, and nothing happens just as well in one
  second as in fifty.
*/
openTabs = [COWORK, MUSIC];
// The lock is sticky since 2026-09-01: with a second AI tab open the worker settles the
// controlling tab and keeps it. A scenario that swaps which tab is on screen therefore
// has to re-pick, exactly as the person would — otherwise the turn below runs in a tab
// rule 5 is holding at arm's length and every assertion reads as a timing failure.
await control('pin-ai-tab', { tabId: COWORK.id });

COWORK.active = true;
AI.active = false;
await control('settings', { patch: { duckAt: 'on-response-start' } });
await wait(50);

reset();
await detector.noteDomGenerating(COWORK.id, 'cowork');   // the stop button, 273 ms in
await wait(900);                                          // the working phase

const working = timeline();
if (working.some(c => c.cmd === 'duck')) {
  problems.push(`the music was ducked while the tools were still running, at ` +
                `+${working.find(c => c.cmd === 'duck').at} ms: ${shape()}`);
}

await detector.noteDomWriting(COWORK.id, 'cowork');       // the answer begins
await wait(250);
if (!timeline().some(c => c.cmd === 'duck')) {
  problems.push(`the answer started being written and the music stayed up: ${shape()}`);
}

/*
  And the second symptom, which was the same fault seen from the other end: a message
  sent while the tools are running must bring the music back. It could not before,
  because every stop button that appeared inside the delay cancelled the restore.

  AND IT MUST BE PROMPT. The delay exists to bridge a send and a duck that are a
  fraction of a second apart; here they are 50.5 seconds apart, so waiting buys nothing
  and costs the whole point of pressing Enter. 2000 ms of delay plus an 800 ms fade was
  2.8 seconds to full volume against 800 ms in the other mode, and that gap is what the
  user heard. The assertion is on the interval again, not on the fact.
*/
reset();
await detector.noteUserSent(COWORK.id, 0);
await detector.noteDomGenerating(COWORK.id, 'cowork');    // the button, still up
await wait(300);

const prompt = timeline().find(c => c.cmd === 'restore');
if (!prompt) {
  problems.push(`a message sent during tool work did not bring the music back within 300 ms: ${shape()}`);
} else if (prompt.at > DELAY / 4) {
  problems.push(`the music came back +${prompt.at} ms after the send on a provider whose ` +
                'answer has its own signal — the delay is still being applied there');
}

await wait(DELAY + 200);
if (timeline().some(c => c.cmd === 'duck')) {
  problems.push(`the stop button ducked again on a provider whose answer signal is the text: ${shape()}`);
}

/*
  One answer, one duck: prose interrupted by a tool and resumed must not pump.

  The gap is deliberately wider than DEBOUNCE_MS. At 120 ms the second duck was
  swallowed by the debounce in act() rather than by the guard in noteDomWriting, so the
  test passed with the guard deleted — it was measuring the wrong mechanism.
*/
reset();
await detector.noteDomWriting(COWORK.id, 'cowork');
await wait(500);
await detector.noteDomWriting(COWORK.id, 'cowork');
await wait(200);
if (timeline().filter(c => c.cmd === 'duck').length > 1) {
  problems.push(`one answer produced ${timeline().filter(c => c.cmd === 'duck').length} ducks: ${shape()}`);
}

// ============================================================ 4b: the interleaved turn

/*
  WHAT CODE ACTUALLY DOES, and what the first version of this mechanism got wrong.

  A turn is not prose-then-done. Claude Code writes a sentence — "I'll go deeper this
  time" — then runs eleven commands, and only then writes the real answer. Announcing the
  answer once per turn meant the music went down at that first sentence and stayed down
  through every command: reported as "far too early", and correctly so.

  So the tools resuming has to bring it back, and the prose after them has to take it
  down again. The assertion is the whole sequence, because any single point of it looks
  right on its own: down, up, down.
*/
const CODE = { id: 13, url: 'https://claude.ai/code/x', active: true, audible: false };
openTabs = [CODE, MUSIC];
// The lock is sticky since 2026-09-01: with a second AI tab open the worker settles the
// controlling tab and keeps it. A scenario that swaps which tab is on screen therefore
// has to re-pick, exactly as the person would — otherwise the turn below runs in a tab
// rule 5 is holding at arm's length and every assertion reads as a timing failure.
await control('pin-ai-tab', { tabId: CODE.id });

COWORK.active = false;

reset();
await detector.noteDomGenerating(CODE.id, 'claude-code');   // the stop button
await wait(150);
await detector.noteDomWriting(CODE.id, 'claude-code');      // the opening sentence
await wait(250);

if (!timeline().some(c => c.cmd === 'duck')) {
  problems.push(`the opening sentence did not duck: ${shape()}`);
}

await detector.noteDomWorking(CODE.id, 'claude-code');      // eleven commands
await wait(DELAY + 400);

const backUp = timeline().filter(c => c.cmd === 'restore');
if (!backUp.length) {
  problems.push(`the tools started again and the music stayed down: ${shape()}`);
}

await detector.noteDomWriting(CODE.id, 'claude-code');      // the real answer
await wait(250);

/*
  Asserted as a tail, not as the whole list. The turn opens with a restore of its own —
  the stop button appearing means a turn is starting and the music belongs up while it
  works — so the full sequence is restore → duck → restore → duck. What this file is
  about is the three moves after that first one.
*/
const seq = timeline().map(c => c.cmd).join(' → ');
if (!seq.endsWith('duck → restore → duck')) {
  problems.push(`an interleaved turn gave ${seq}, which does not end in duck → restore → duck`);
}

/*
  And the reason the restore is scheduled rather than immediate here: a tool block that
  flickers inside a stretch of prose must not lift the volume. The answer signal arriving
  first cancels it.
*/
reset();
await detector.noteDomWorking(CODE.id, 'claude-code');
await wait(Math.round(DELAY / 4));
await detector.noteDomWriting(CODE.id, 'claude-code');
await wait(DELAY + 300);

if (timeline().some(c => c.cmd === 'restore')) {
  problems.push(`a tool block inside the prose lifted the volume: ${shape()}`);
}

/*
  AND THE END OF THE TURN IS NOT A RESTORE HERE — the half of the fix that is about not
  breaking what worked.

  When `onIdle` was first taught to restore under this mode it did so for every provider,
  and that silently changed Code and Cowork, the only two that had always behaved. They
  restore at the send through the immediate branch in `scheduleRestore`, because their
  answer signal is its own event fifty seconds later and the send therefore has a real
  window to raise the volume in. Restoring at the end of the turn as well would raise it
  a second time, over the answer, while it is being read.

  So the end-of-turn restore is for providers with no other way up, and this asserts the
  line between them.
*/
reset();
await detector.noteDomIdle(CODE.id, 'claude-code');
await wait(400);
if (timeline().some(c => c.cmd === 'restore')) {
  problems.push(`the end of the turn raised the volume on a provider that restores at ` +
                `the send: ${shape()}`);
}

// ============================================================ 4c: the user presses stop

/*
  THE STOP BUTTON UNDER on-response-start, reported from a real session on Claude Code:
  everything else in the mode behaved, and pressing stop mid-turn left the music up.

  It is the shape of the mode that makes it a hole rather than a detail. The volume comes
  up when a turn starts and stays up through the whole working phase — minutes of it on an
  agentic surface — and there is exactly one thing that ever takes it down again: the
  answer arriving. Stop the turn before that and the answer never arrives, so nothing takes
  it down, and nothing will until the answer to some LATER turn does. The end of an
  ordinary turn is deliberately not a duck here, which is right for an answer that finished
  and wrong for one that was cut off: after a stop you are reading the same screen the duck
  exists for.

  Two cases, and the first is the reported one — stop while the tools are running, with
  nothing having ducked yet.
*/
reset();
await detector.noteDomGenerating(CODE.id, 'claude-code');   // the turn starts, the music comes up
await wait(200);

const upBeforeStop = timeline().find(c => c.cmd === 'restore');
if (!upBeforeStop) {
  problems.push(`the turn started and the music did not come up: ${shape()}`);
}

await detector.noteAborted(CODE.id, 'dom');                 // the stop button, mid tool work
await wait(300);

const afterStop = timeline().find(c => c.cmd === 'duck');
if (!afterStop) {
  problems.push(`the user pressed stop during tool work and the music stayed up: ${shape()}`);
} else if (upBeforeStop && afterStop.at < upBeforeStop.at) {
  problems.push(`the duck came before the turn started: ${shape()}`);
}

/*
  And the second, which is why the abort branch cancels before it ducks. The tools resuming
  arms a restore RESTORE_DELAY_MS out, and a stop pressed during tool work lands inside that
  window nearly every time — that is when the button is there to press. Without the bump the
  music goes down on the stop and comes back up a second later, waiting for an answer that
  was cancelled: the fault this scenario fixes, one second further on.

  Asserted as the tail rather than the whole list, because the turn ahead of it legitimately
  moves the volume three times: up at the send, down for the opening sentence, up again for
  the tools.
*/
reset();
await detector.noteDomGenerating(CODE.id, 'claude-code');   // a new turn
await wait(150);
await detector.noteDomWriting(CODE.id, 'claude-code');      // the opening sentence
await wait(150);
await detector.noteDomWorking(CODE.id, 'claude-code');      // the tools again — a restore is armed
await wait(Math.round(DELAY / 4));
await detector.noteAborted(CODE.id, 'dom');                 // stop, inside the armed window
await wait(DELAY + 300);                                    // past where that restore would have fired

const seqStop = timeline().map(c => c.cmd).join(' → ');
if (!seqStop.endsWith('duck')) {
  problems.push(`a stop inside the armed restore gave ${seqStop || '(nothing)'} — the volume ` +
                'came back up on a turn that was cancelled');
}

/*
  THE ABORT IS NOT ALLOWED TO BECOME THE END OF EVERY TURN. The signal is read, not the
  mode alone, and an ordinary end of turn under this mode still does nothing at all — the
  music went down when the answer began and stays down until the next send.
*/
reset();
await detector.noteDomGenerating(CODE.id, 'claude-code');
await wait(150);
await detector.noteDomIdle(CODE.id, 'claude-code');
await wait(300);
if (timeline().some(c => c.cmd === 'duck')) {
  problems.push(`an ordinary end of turn ducked as though it were a stop: ${shape()}`);
}

// ============================================================ 5: and no delay in the default

/*
  The delay belongs to one mode only. Under on-response-end the restore is immediate,
  as it has always been — a two second wait there would be a regression for every
  existing user, and it is the kind that is easy to introduce by putting the schedule
  above the branch rather than inside it.
*/
openTabs = [AI, MUSIC];
// The lock is sticky since 2026-09-01: with a second AI tab open the worker settles the
// controlling tab and keeps it. A scenario that swaps which tab is on screen therefore
// has to re-pick, exactly as the person would — otherwise the turn below runs in a tab
// rule 5 is holding at arm's length and every assertion reads as a timing failure.
await control('pin-ai-tab', { tabId: AI.id });

COWORK.active = false;
AI.active = true;
await control('settings', { patch: { duckAt: 'on-response-end' } });
await wait(50);

reset();
requestOut();
await wait(200);
const quick = timeline().find(c => c.cmd === 'restore');
if (!quick) {
  problems.push(`on-response-end did not restore at the send within 200 ms: ${shape()}`);
} else if (quick.at > DELAY / 2) {
  problems.push(`on-response-end restored after +${quick.at} ms — the delay leaked into the default mode`);
}

// ============================================================ outcome

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — the default is unchanged; under on-response-start the send raises the ' +
            `volume, the answer takes it down, and at ${DELAY} ms a tool block inside the prose does not`);
process.exit(0);
