/**
 * Checks rule 5 — who may touch the music when several AI tabs are open.
 *
 * Two things are measured. The first is that the rule applies in BOTH directions. It
 * sat only on the duck: `onRequestEnd` and `noteDomIdle` compared against
 * `activeAiTabId`, while `onRequestStart` and `noteDomGenerating` fired `onGenerating`
 * unconditionally. With two tabs open it was enough for the other one to start writing
 * for the music to come back in the middle of your reading — and when that same tab
 * finished, the duck was stopped by the rule, so the music stayed up until the next
 * time YOUR tab completed a whole turn. The asymmetry was the bug itself: a signal that
 * only works one way leaves the state wrong, not merely late.
 *
 * The second is the lock: pick a tab in the popup and nobody else may take over, not
 * even by being the one you are looking at.
 *
 *   node tools/verify-tab-control.mjs
 */

import { readFileSync } from 'node:fs';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const problems = [];

// A is the Claude tab you are sitting in. B is the other one — another AI tab writing
// to itself. M is the music.
const A = { id: 11, url: 'https://claude.ai/chat/abc', title: 'Vibly-arkitektur', active: true };
const B = { id: 22, url: 'https://chatgpt.com/c/def', title: 'Side thread', active: false };
const M = { id: 33, url: 'https://open.spotify.com/', title: 'Spotify', audible: true, active: false };

const COMPLETION = {
  [A.id]: 'https://claude.ai/api/organizations/o/chat_conversations/c/completion',
  [B.id]: 'https://chatgpt.com/backend-api/f/conversation',
};

let openTabs = [A, B, M];
const commands = [];

// ------------------------------------------------------------ chrome-stub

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
const web = { start: [], end: [] };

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
      if (msg?.channel === 'vibly/music-cmd') commands.push({ tabId, cmd: msg.cmd });
      return { ok: true, affected: 1 };
    },
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  if (!u.startsWith('file:')) throw new Error('network disabled in the test');
  return { ok: true, json: async () => JSON.parse(readFileSync(new URL(u), 'utf8')) };
};

await import('../extension/src/background/index.js');

// ------------------------------------------------------------ helpers

const wait = ms => new Promise(r => setTimeout(r, ms));

const control = (cmd, extra = {}) => new Promise(resolve => {
  for (const l of messageListeners) l({ channel: 'vibly/control', cmd, ...extra }, { id: 'vibly-test', url: chrome.runtime.getURL('src/ui/popup.html') }, resolve);
});

/** Focus a tab. Mirrors both the `active` flag and what the background listens to. */
function focus(tab) {
  for (const t of openTabs) t.active = t === tab;
}

let reqId = 0;

/** A whole turn in a tab: the stream opens, the stream closes, the grace period runs out. */
async function turn(tab) {
  const details = { tabId: tab.id, requestId: `r${++reqId}`, url: COMPLETION[tab.id] };
  for (const l of web.start) l(details);
  await wait(120);
  for (const l of web.end) l(details);
  await wait(1500);           // GRACE_MS is 1200
}

/** What Viblyy did to the music since the last reset. */
function since() {
  const out = commands.filter(c => c.cmd === 'duck' || c.cmd === 'restore').map(c => c.cmd);
  commands.length = 0;
  return out;
}

// ------------------------------------------------------------ 1: background tab

focus(A);
await wait(50);
commands.length = 0;

await turn(B);
const background = since();
if (background.length) {
  problems.push(`a background tab touched the music: ${background.join(', ')} (expected: nothing)`);
}

// -------------------------------------------------------- 2: the one you are sitting in

await turn(A);
const own = since();
if (own.join() !== 'restore,duck') {
  problems.push(`the controlling tab gave "${own.join(', ') || 'nothing'}", expected "restore, duck"`);
}

// ------------------------------------------------------------ 3: the lock holds

await control('pin-ai-tab', { tabId: B.id });

// A is still the one being looked at, and does a whole turn. The lock should win.
focus(A);
await wait(50);
commands.length = 0;
await turn(A);
const despiteLock = since();
if (despiteLock.length) {
  problems.push(`an unlocked tab touched the music despite the lock: ${despiteLock.join(', ')}`);
}

// The locked tab controls, even though it sits in the background.
await turn(B);
const locked = since();
if (locked.join() !== 'restore,duck') {
  problems.push(`the locked tab gave "${locked.join(', ') || 'nothing'}", expected "restore, duck"`);
}

// ------------------------------------------------------------ 4: a send does not bypass the lock

for (const l of messageListeners) l({ channel: 'vibly/ai-sent', reason: 'enter' }, { tab: A, id: 'vibly-test' }, () => {});
await wait(300);
if (since().length) {
  problems.push('a send in an unlocked tab bypassed the lock');
}

// ------------------------------------------------------------ 5: a closed tab releases the lock

const before = await control('ai-tabs');
if (before.pinnedTabId !== B.id) problems.push(`the lock is not visible in ai-tabs: ${JSON.stringify(before)}`);
if (before.tabs.length !== 2) problems.push(`ai-tabs listed ${before.tabs.length} tabs, expected 2 (the music tab must not be included)`);

// `tabs.onRemoved` doesn't go via onMessage, so the cleanup is called directly — the same
// function index.js wires to the listener.
openTabs = openTabs.filter(t => t !== B);
const { forgetTab } = await import('../extension/src/background/ai-detector.js');
await forgetTab(B.id);

const after = await control('ai-tabs');
if (after.pinnedTabId !== null) {
  problems.push(`the lock stayed on a closed tab (${after.pinnedTabId}) — the music would never be touched again`);
}

// And control works again.
focus(A);
await wait(50);
commands.length = 0;
await turn(A);
const afterwards = since();
if (afterwards.join() !== 'restore,duck') {
  problems.push(`after the locked tab was closed, A gave "${afterwards.join(', ') || 'nothing'}"`);
}

// ------------------------------------------------------------ outcome

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — only the controlling tab touches the music, and the lock holds');
process.exit(0);
