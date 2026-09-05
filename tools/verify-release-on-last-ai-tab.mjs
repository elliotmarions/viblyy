/**
 * Checks that a duck is not left standing when the AI tabs are gone.
 *
 * Closing the AI tab mid-turn is the one way a duck outlives everything that would end
 * it: the turn ends by the answer finishing or by the stop button, and both are read
 * from a page that no longer exists. Neither can ever arrive, so nothing takes the music
 * back.
 *
 * Observed in a support report 2026-09-01 — duck at 19:25, `ai-tab-lost` at 19:26, and
 * nothing after it. The music stayed down until the extension was reloaded and the boot
 * sweep cleaned up, which is a repair that happens to arrive rather than one anyone can
 * ask for.
 *
 * Five cases, and cases 4 and 5 are the ones that decide the SHAPE of the fix rather
 * than whether it works. The obvious version asks "did an AI tab just close?", reading
 * the detector — which only knows a tab once a turn has run in it. This asks "is any AI
 * tab still open?", which has no such gap and needs no history.
 *
 *   node tools/verify-release-on-last-ai-tab.mjs
 */

import { readFileSync } from 'node:fs';

const url = u => new URL(u, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));

const MUSIC = 7;
const CLAUDE = 11;
const CHATGPT = 22;
const UNRELATED = 33;

const problems = [];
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

const messageListeners = [];
const removedListeners = [];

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

/** Every command the worker sends to a tab. The test reads this, not what it answered. */
const sent = [];

/** The open tabs, mutable: closing one is removing it here and firing onRemoved. */
let open = [
  { id: MUSIC, url: 'https://open.spotify.com/', audible: true, muted: false },
  { id: CLAUDE, url: 'https://claude.ai/chat/1', audible: false, muted: false },
  { id: CHATGPT, url: 'https://chatgpt.com/c/1', audible: false, muted: false },
  { id: UNRELATED, url: 'https://example.com/', audible: false, muted: false },
];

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
    contains: async () => true,
  }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    executeScript: async () => [{ result: true }],
  }),
  tabs: ns('tabs', {
    onRemoved: { addListener: l => removedListeners.push(l) },
    query: async q => {
      let out = open;
      if (q?.audible) out = out.filter(t => t.audible);
      if (q?.muted === false) out = out.filter(t => !t.muted);
      return out;
    },
    get: async id => {
      const tab = open.find(t => t.id === id);
      if (!tab) throw new Error('no such tab');
      return tab;
    },
    sendMessage: async (tabId, payload) => {
      sent.push({ tabId, ...payload });
      return { ok: true, affected: 1 };
    },
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

// The bundled registry, from disk. `listAiTabs` decides what counts as an AI tab from
// it, so a stubbed registry would be the test deciding its own answer.
globalThis.fetch = async u => {
  if (!String(u).startsWith('file:')) throw new Error('network disabled in the test');
  return { ok: true, json: async () => JSON.parse(readFileSync(new URL(u), 'utf8')) };
};

await import('../extension/src/background/index.js');

if (!messageListeners.length || !removedListeners.length) {
  console.error('FAIL: the worker registered no onMessage or no onRemoved listener — the test measures nothing');
  process.exit(1);
}

const wait = ms => new Promise(r => setTimeout(r, ms));

const send = msg => new Promise((resolve, reject) => {
  const timer = setTimeout(() => reject(new Error(`no answer to ${msg.cmd}`)), 5000);
  for (const l of messageListeners) l(msg, { id: 'vibly-test', url: chrome.runtime.getURL('src/ui/popup.html') }, v => { clearTimeout(timer); resolve(v); });
});

async function close(tabId) {
  open = open.filter(t => t.id !== tabId);
  for (const l of removedListeners) await l(tabId, { windowId: 1, isWindowClosing: false });
  await wait(120);
}

const held = async () => ((await send({ channel: 'vibly/control', cmd: 'status' }))?.session?.duckedTabs ?? []).length;
const restores = () => sent.filter(c => c.cmd === 'restore').length;

// ---------------------------------------------------- 1: one of two AI tabs closes

await send({ channel: 'vibly/control', cmd: 'duck' });
await wait(120);

if (!(await held())) {
  console.error('FAIL: nothing was ducked — the test never reached the state it measures');
  process.exit(1);
}

const before = restores();
await close(CLAUDE);

if (restores() > before) {
  problems.push(
    'closing one of two AI tabs took the music back up — the other tab may be running the ' +
    'turn that owns the duck, and raising it there is the opposite fault');
}
if (!(await held())) {
  problems.push('the duck was released with an AI tab still open');
}

// ---------------------------------------------------- 2: the last one closes

await close(CHATGPT);

if (restores() === before) {
  problems.push(
    'the last AI tab closed and no restore was sent — the turn that ducked can never end, ' +
    'so nothing else was ever going to take the music back');
}
if (await held()) {
  problems.push('the release ran but the recorded duck stayed — the next reload would sweep a debt already paid');
}

// ---------------------------------------------------- 3: nothing held

// "If the music is already up it stays where it is." The cheap half of the requirement,
// and the one that has to cost nothing: no command may go out at all.
open.push({ id: CLAUDE, url: 'https://claude.ai/chat/2', audible: false, muted: false });
sent.length = 0;
await close(CLAUDE);

if (sent.length) {
  problems.push(`with nothing held, closing an AI tab still sent ${sent.map(c => c.cmd).join(', ')}`);
}

// ---------------------------------------------------- 4: an unrelated tab, duck standing

// The same question either way: is anything holding music that nothing can release? With
// no AI tab open the answer does not depend on which tab prompted it — and a version that
// only fires on an AI tab closing leaves this duck standing forever.
await send({ channel: 'vibly/control', cmd: 'duck' });
await wait(120);
sent.length = 0;

if (!(await held())) {
  problems.push('case 4 never got a duck to strand');
} else {
  await close(UNRELATED);
  if (!restores()) {
    problems.push(
      'a duck was standing with no AI tab open and closing another tab left it there — ' +
      'no turn can end without an AI tab, so that duck was stranded by definition');
  }
}

// ---------------------------------------------------- 5: a tab the detector never saw

/*
  The case that decides the shape. `detection.tabs` only holds a tab once a turn has run
  in it, so an AI tab opened and never used is invisible there. Asking "did an AI tab just
  close?" would answer no here and leave the music down; asking "is any AI tab still open?"
  does not care that the tab has no history.

  Reached by ducking through the music tab while a fresh, unused AI tab is open, then
  closing that AI tab. Nothing in this case ever sent a message from the AI tab.
*/
open.push({ id: CHATGPT, url: 'https://chatgpt.com/c/2', audible: false, muted: false });
await send({ channel: 'vibly/control', cmd: 'duck' });
await wait(120);
sent.length = 0;

if (!(await held())) {
  problems.push('case 5 never got a duck to strand');
} else {
  await close(CHATGPT);
  if (!restores()) {
    problems.push(
      'the last AI tab closed and the music stayed down because no turn had ever run in ' +
      'that tab — the release must read what is open, not what the detector remembers');
  }
}

// ---------------------------------------------------------------- report

if (problems.length) {
  console.error(`verify-release-on-last-ai-tab: FAIL (${problems.length})`);
  for (const p of problems) console.error(`  - ${p}`);
  process.exit(1);
}

console.log('OK — a duck outlives no AI tab, and music that is already up is left alone');
