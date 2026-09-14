/**
 * Viblyy — two events in the same tick must not lose each other's writes.
 *
 * `ai-detector.js` keeps the whole turn in one object in `chrome.storage.session`:
 * which requests are open, which tab controls the music, whether the answer has begun.
 * Every one of its thirteen writers does the same three things — `await readState()`,
 * change the object, `await writeState()` — and none of them takes turns.
 *
 * THE WEBREQUEST LISTENERS ARE NOT AWAITED. They are registered as `d => { onRequestStart(d); }`,
 * which is deliberate and right: a listener that blocks would hold up the request. The
 * consequence is that two events arriving in the same tick both reach `readState()`
 * before either reaches `writeState()`, so both start from the same object and the
 * second write silently discards the first.
 *
 * A turn is several requests on most providers — tool calls, artifacts, a web search —
 * and they overlap by design. So this is not a rare interleaving; it is the ordinary
 * shape of an agentic turn. The DOM side writes the same key too, from messages that
 * arrive on their own schedule.
 *
 * Two ways for it to be heard, and they are opposites:
 *
 *   - A LOST REQUEST ID ends the turn early. The set empties while a stream is still
 *     running, DONE fires, and under the default `on-response-end` the music goes down
 *     in the middle of the answer instead of at the end of it.
 *   - A RESURRECTED ID never ends it. An id removed by a completion is written back by
 *     a start that read the older object, the set never empties, and the duck is held
 *     until a sweep or a reload takes it away.
 *
 * The first is what this measures, because it is the one that can be produced
 * deterministically: two starts in the same tick, then one completion. If both ids
 * survived, the turn is still running and nothing may happen to the music. If one was
 * lost, the completion empties the set and the duck lands early.
 *
 * `events.js` already solved this for the event buffer, with a comment that says why:
 * "a duck and a lost tab can land in the same millisecond". Same repo, same hazard, one
 * file across.
 *
 *   node tools/verify-turn-state-race.mjs
 */

import { readFileSync } from 'node:fs';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));

const problems = [];

// ------------------------------------------------------------ the browser

const AI = { id: 11, url: 'https://claude.ai/chat/abc', title: 'Viblyy — Claude', active: true };
const MUSIC = { id: 33, url: 'https://open.spotify.com/', title: 'Spotify', audible: true, active: false };
const COMPLETION = 'https://claude.ai/api/organizations/o/chat_conversations/c/completion';

const openTabs = [AI, MUSIC];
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

const web = { start: [], began: [], end: [] };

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
    onMessage: { addListener() {} },
    lastError: null,
  }),
  permissions: ns('permissions', {
    getAll: async () => ({ origins: [...manifest.host_permissions], permissions: [] }),
    contains: async () => true,
  }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    executeScript: async () => [],
  }),
  tabs: ns('tabs', {
    query: async q => openTabs.filter(t => (q?.audible ? !!t.audible : true)),
    get: async id => openTabs.find(t => t.id === id),
    sendMessage: async (tabId, msg) => {
      if (msg?.channel === 'vibly/music-cmd') commands.push({ tabId, ...msg });
      return { ok: true, affected: 1 };
    },
  }),
  webRequest: ns('webRequest', {
    onBeforeRequest: { addListener: l => web.start.push(l) },
    onResponseStarted: { addListener: l => web.began.push(l) },
    onCompleted: { addListener: l => web.end.push(l) },
    onErrorOccurred: { addListener: () => {} },
  }),
  windows: ns('windows', { WINDOW_ID_NONE: -1, onFocusChanged: { addListener() {} } }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

// The bundled registry is read through fetch on a file: URL. Everything else is off.
globalThis.fetch = async u => {
  if (!String(u).startsWith('file:')) throw new Error('network disabled in the test');
  return { ok: true, json: async () => JSON.parse(readFileSync(new URL(u), 'utf8')) };
};

await import('../extension/src/background/index.js');

if (!web.start.length || !web.end.length) {
  console.error('FAIL: no webRequest listeners were registered — the test measures nothing');
  process.exit(1);
}

// ------------------------------------------------------------ helpers

const wait = ms => new Promise(r => setTimeout(r, ms));

/** What Viblyy did to the music since the last reset. */
function since() {
  const out = commands.filter(c => c.cmd === 'duck' || c.cmd === 'restore').map(c => c.cmd);
  commands.length = 0;
  return out;
}

const req = id => ({ tabId: AI.id, requestId: id, url: COMPLETION });

/** Fire every listener for an event, synchronously, the way Chrome does. */
const fire = (listeners, details) => { for (const l of listeners) l(details); };

/** The open request ids the detector believes in. */
const pending = () => (session.get('vibly/ai-state')?.tabs?.[String(AI.id)]?.pending ?? []);

// Let the worker settle and take control of the AI tab.
await wait(200);
commands.length = 0;

// ------------------------------------------------------------ 1: two starts, one tick

/*
  The two events are fired with NO await between them, which is the whole scenario. Both
  handlers reach `readState()` before either reaches `writeState()`.
*/
fire(web.start, req('r1'));
fire(web.start, req('r2'));
await wait(150);

const open = pending();
if (open.length !== 2) {
  problems.push(`two requests opened in the same tick, ${open.length} survived: ${JSON.stringify(open)}`);
}

// ------------------------------------------------------------ 2: the turn is not over

/*
  r2 is still streaming. Ending r1 must change nothing that can be heard — and under the
  default `on-response-end` what would be heard is the duck, arriving in the middle of
  the answer instead of at the end of it.
*/
commands.length = 0;
fire(web.end, req('r1'));
await wait(1500);            // GRACE_MS is 1200

const midTurn = since();
if (midTurn.length) {
  problems.push(`the turn ended while a request was still open: ${midTurn.join(', ')}`);
}

// ------------------------------------------------------------ 3: and it does end

// The counterpart. A guard that never ends a turn would pass everything above.
fire(web.end, req('r2'));
await wait(1500);

const ended = since();
if (!ended.includes('duck')) {
  problems.push(`the turn never ended once both requests closed: ${ended.join(', ') || 'nothing'}`);
}
if (pending().length) {
  problems.push(`ids were left open after both requests closed: ${JSON.stringify(pending())}`);
}

// ------------------------------------------------------------ outcome

if (problems.length) {
  console.error(`FAIL (${problems.length}):`);
  for (const p of problems) console.error(`  ${p}`);
  process.exit(1);
}

console.log('OK — overlapping requests in one turn keep each other\'s writes');
