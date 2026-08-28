/**
 * WHEN the music gets out of the way, and what the volume does in between.
 *
 * `duckAt` has two modes and they move the duck to opposite ends of a turn:
 *
 *   on-response-end    the music comes back at the send and drops when the answer is
 *                      finished. The drop is the notification. This is what Flow has
 *                      always done and is the default.
 *   on-response-start  the music drops as the answer begins arriving and comes back
 *                      when it is finished.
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

const AI = { id: 11, url: 'https://claude.ai/chat/x', active: true, audible: false };
const COWORK = { id: 12, url: 'https://claude.ai/cowork/x', active: false, audible: false };
const MUSIC = { id: 21, url: 'https://open.spotify.com/x', active: false, audible: true };

const COMPLETION = 'https://claude.ai/api/organizations/o/chat_conversations/c/completion';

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
local.set('flow/settings', { enabled: true, mode: 'duck', duckVolume: 0.15, resumeMode: 'respect-manual' });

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
    id: 'flow-test',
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
      if (msg?.channel === 'flow/music-cmd') {
        commands.push({ at: Date.now(), tabId, cmd: msg.cmd, volume: msg.volume ?? null });
      }
      return { ok: true, affected: 1 };
    },
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  if (!String(u).startsWith('file:')) throw new Error('network disabled in the test');
  return { ok: true, json: async () => JSON.parse(readFileSync(new URL(u), 'utf8')) };
};

await import('../extension/src/background/index.js');
const detector = await import('../extension/src/background/ai-detector.js');

const wait = ms => new Promise(r => setTimeout(r, ms));

const control = (cmd, extra = {}) => new Promise(resolve => {
  for (const l of messageListeners) l({ channel: 'flow/control', cmd, ...extra }, { id: 'flow-test' }, resolve);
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
  THE CENTRAL CASE. A send answered quickly — the ordinary one, on every provider we
  have numbers for. The volume must not go up at any point between the request leaving
  and the answer arriving, and the only way to know is to look at the whole window
  rather than at the end of it.

  The response is fired at a third of the delay, so a restore that was merely late
  rather than cancelled would still land inside the observation below and be caught.
*/
reset();
const t2 = requestOut();
await wait(Math.round(DELAY / 3));
responseBegins(t2);
await wait(DELAY + 400);                // well past when the restore would have fired

const window2 = timeline();
const rose = window2.filter(c => c.cmd === 'restore');
if (rose.length) {
  problems.push(`the volume was raised while the answer was arriving, at +${rose.map(r => r.at).join(', +')} ms: ${shape()}`);
}
if (!window2.some(c => c.cmd === 'duck')) {
  problems.push(`the answer began and the music was not ducked: ${shape()}`);
}
// One duck, not one per request in the turn.
if (window2.filter(c => c.cmd === 'duck').length !== 1) {
  problems.push(`one answer produced ${window2.filter(c => c.cmd === 'duck').length} ducks: ${shape()}`);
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
  IT IS THE RESTORE, and this assertion is the one whose absence let the mode ship
  unusable on five of seven providers.

  Everything above this line passed while the music could never come back up. Each case
  asserted that the volume did NOT rise — during the answer, on the second stream, at the
  end of the turn — and a Flow that had lost the ability to raise the volume at all
  satisfied every one of them. The end state was correct everywhere it was checked.

  Reported from a real session on chatgpt 2026-08-28: the first answer ducked exactly as
  intended and the music never returned, for the rest of the session. The send schedules a
  restore, `onResponseStarted` cancels it 5–25 ms later (`enterToRequestMs` in the registry
  entry), and nothing else was left that could raise the volume.
*/
if (!timeline().some(c => c.cmd === 'restore')) {
  problems.push(`the answer finished and the music never came back: ${shape()}`);
}

/*
  And the turn after it, because "comes back once" and "works" are different claims. A
  second send must duck again — a restore that fires but leaves the mode unable to duck
  afterwards would be the same bug facing the other way.
*/
reset();
const t2c = requestOut();
await wait(Math.round(DELAY / 3));
responseBegins(t2c);
await wait(300);
if (!timeline().some(c => c.cmd === 'duck')) {
  problems.push(`the second turn of the session did not duck: ${shape()}`);
}
requestDone(t2c);
await wait(1500);
if (!timeline().some(c => c.cmd === 'restore')) {
  problems.push(`the second turn ended and the music stayed down: ${shape()}`);
}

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
  The other side of the delay. Nothing comes back — the request fails, the user
  navigates away, the service is down — and the music must not stay down forever
  waiting for an answer that is not coming.
*/
reset();
const t3 = requestOut();
await wait(Math.round(DELAY * 0.6));
if (timeline().some(c => c.cmd === 'restore')) {
  problems.push(`the restore fired before the delay was up: ${JSON.stringify(timeline())}`);
}

await wait(DELAY * 0.6 + 400);
const window3 = timeline();
const back = window3.find(c => c.cmd === 'restore');
if (!back) {
  problems.push(`no answer came and the music never came back: ${shape()}`);
} else {
  if (back.at < DELAY * 0.8) problems.push(`the restore came at +${back.at} ms, too early for a ${DELAY} ms delay`);
  if (window3.some(c => c.cmd === 'duck' && c.at > back.at)) {
    problems.push(`the music came back and went down again with no answer: ${shape()}`);
  }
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

// ============================================================ 5: and no delay in the default

/*
  The delay belongs to one mode only. Under on-response-end the restore is immediate,
  as it has always been — a two second wait there would be a regression for every
  existing user, and it is the kind that is easy to introduce by putting the schedule
  above the branch rather than inside it.
*/
openTabs = [AI, MUSIC];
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

console.log(`OK — the default is unchanged, and at ${DELAY} ms the volume never rises between a send and its answer`);
process.exit(0);
