/**
 * Viblyy — a lock on a tab that has left the AI service is no lock.
 *
 * With two AI tabs open the detector locks control to the one used last
 * (`lockOnceThereIsAChoice`), and from then on a turn in any other tab is recorded and
 * left alone. The lock was released in one place: `forgetTab`, when the tab CLOSES. A tab
 * that stayed open and went somewhere else — a link followed in the same tab, another
 * address typed over it — kept the lock, because a page load is the one url change the
 * worker deliberately does not act on (index.js, `tabs.onUpdated`: a load carries
 * `status`, and the injection asks for itself).
 *
 * So `controllingTab` answered with a tab that could never have a turn again, every send
 * in the AI tab that was left got "tab N is locked — the music is left alone", and the
 * music followed nothing. The popup could not show it: its list holds AI tabs only, the
 * locked tab was not among them, so it fell back to naming the one tab left, on a
 * disabled dropdown. It said one thing and the worker did another until the stray tab
 * was closed. Found reading the code, 2026-10-07, and reproduced before the fix.
 *
 * Measured here: the lock is released by the first thing that asks about it — a send, a
 * turn starting, the popup's list — and NOT while the locked tab is still an AI tab,
 * which is the control: a fix that simply dropped locks would pass the first half.
 *
 *   node tools/verify-lock-leaves-with-the-tab.mjs
 */

import { readFileSync } from 'node:fs';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const registryText = readFileSync(url('../extension/src/registry/providers.json'), 'utf8');

const STATE_KEY = 'vibly/ai-state';
const A = 1, B = 2;

const local = new Map();
const session = new Map();

function area(store) {
  return {
    async get(key) {
      if (key === null || key === undefined) return Object.fromEntries(store);
      const keys = Array.isArray(key) ? key : [key];
      const out = {};
      for (const k of keys) if (store.has(k)) out[k] = store.get(k);
      return out;
    },
    async set(items) { for (const [k, v] of Object.entries(items)) store.set(k, structuredClone(v)); },
    async remove(key) { for (const k of [].concat(key)) store.delete(k); },
    onChanged: { addListener() {} },
  };
}

function autoStub(name) {
  const fn = () => undefined;
  return new Proxy(fn, {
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

let TABS = {};

globalThis.chrome = new Proxy({
  storage: ns('storage', { local: area(local), session: area(session) }),
  runtime: ns('runtime', {
    id: 'vibly-test',
    getURL: p => `chrome-extension://vibly-test/${p}`,
    getManifest: () => manifest,
    lastError: null,
  }),
  permissions: ns('permissions', {
    getAll: async () => ({ origins: manifest.host_permissions, permissions: [] }),
    contains: async () => true,
  }),
  tabs: ns('tabs', {
    query: async q => Object.values(TABS).filter(t => (q?.active ? t.active : true)),
    get: async id => TABS[id] ?? (() => { throw new Error('no such tab'); })(),
  }),
}, {
  get(target, prop) {
    if (prop in target) return target[prop];
    return autoStub(String(prop));
  },
});

globalThis.fetch = async address => {
  if (String(address).endsWith('src/registry/providers.json')) {
    return { ok: true, json: async () => JSON.parse(registryText) };
  }
  throw new Error('network disabled in the test');
};

const log = console.log;
console.log = () => {};

const detector = await import('../extension/src/background/ai-detector.js');

let generating = [];
detector.initAiDetection({ onGenerating: e => { generating.push(e.tabId); } });

const state = () => session.get(STATE_KEY) ?? {};

/** Two AI tabs, A in focus, and a turn in A — which is what locks it. */
async function arrange() {
  session.clear();
  generating = [];
  TABS = {
    [A]: { id: A, url: 'https://claude.ai/chat/abc', title: 'A', active: true },
    [B]: { id: B, url: 'https://chatgpt.com/c/xyz', title: 'B', active: false },
  };
  await detector.noteDomWriting(A, 'claude');
}

/** A is still open, and no longer an AI tab: a page load to somewhere else. */
function leave() {
  // No url at all, as Chrome gives it for a site Viblyy has no permission on.
  TABS[A] = { id: A, title: 'Somewhere else', active: false };
  TABS[B].active = true;
}

const problems = [];

// ------------------------------------------------------------ the lock is real
{
  await arrange();
  if (state().pinnedAiTabId !== A) {
    problems.push(`two AI tabs and a turn in ${A} locked ${JSON.stringify(state().pinnedAiTabId)} — the test measures nothing`);
  }

  // The control. While the locked tab is still an AI tab the lock holds, and a send
  // somewhere else must not route around it.
  await detector.noteUserSent(B, 0, 'chatgpt');
  if (generating.includes(B)) problems.push('a send in another tab moved the music past a lock that still stands');
  if (state().pinnedAiTabId !== A) problems.push('the lock was dropped while its tab was still an AI tab');
}

// ------------------------------------------------------------ a send in the tab that is left
{
  await arrange();
  leave();

  await detector.noteUserSent(B, 0, 'chatgpt');
  if (!generating.includes(B)) {
    problems.push(`the locked tab left the AI service, and a send in the only AI tab left did not reach the music ` +
                  `(still locked to ${JSON.stringify(state().pinnedAiTabId)})`);
  }
  if (state().pinnedAiTabId === A) problems.push('the lock still names the tab that left');
}

// ------------------------------------------------------------ a turn that starts without a send
{
  await arrange();
  leave();

  await detector.noteDomGenerating(B, 'claude-code');
  if (!generating.includes(B)) {
    problems.push('the locked tab left, and a turn starting in the only AI tab left did not reach the music');
  }
}

// ------------------------------------------------------------ what the popup is told
{
  await arrange();
  leave();

  const info = await detector.aiTabsForPicker();
  if (info.pinnedTabId === A || info.controllingTabId === A) {
    problems.push(`the popup's list names tab ${A} as locked or controlling, and it is not in the list: ` +
                  `${JSON.stringify(info.tabs.map(t => t.id))}`);
  }
}

// ------------------------------------------------------------ the locked tab was closed, unseen
// `forgetTab` handles a close the worker heard. One it slept through leaves the same lock.
{
  await arrange();
  delete TABS[A];
  TABS[B].active = true;

  await detector.noteUserSent(B, 0, 'chatgpt');
  if (!generating.includes(B)) problems.push('a lock on a tab that no longer exists still stopped a send');
}

console.log = log;

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — a lock goes with its tab when the tab leaves the AI service');
console.log('     a send, a turn starting and the popup each release it; a tab still on the service keeps it');
