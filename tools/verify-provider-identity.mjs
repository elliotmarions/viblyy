/**
 * The sensor's provider must not drift while the tab stays where it is.
 *
 * claude.ai serves two providers from one origin: /code is `claude-code` and everything
 * else falls through to the broad `claude` entry. The sensor fetches its configuration
 * once, at injection, with the right URL. The worker may PUSH a new one afterwards when
 * the tab navigates client-side — and that push is where the identity was lost.
 *
 * Reported 2026-08-28 from a real session on claude.ai/code:
 *
 *   [Vibly/sensor] composer not found — div[data-testid="chat-input"] — falling back
 *
 * That selector belongs to `claude` and `cowork`. Code's is div[aria-label="Prompt"],
 * and a reload of the same tab announced `active on /code/... (claude-code)` with the
 * right one. Correct at injection, wrong afterwards: something overwrote it.
 *
 * A client-side navigation arrives as several url events, intermediate ones included,
 * and the provider lookup behind each is asynchronous. Two of them race and the one that
 * resolves LAST wins. When that is the intermediate https://claude.ai/, the sensor is
 * left as `claude` on a /code page for the rest of the tab's life.
 *
 * So the assertions below are about the CONFIG THAT LANDS LAST, and the second one fires
 * the events in the order that used to lose.
 *
 *   node tools/verify-provider-identity.mjs
 */

import { readFileSync } from 'node:fs';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const problems = [];

const CODE_URL = 'https://claude.ai/code/session_01WamTnE5SekVi6PnCXGX7WV';
const INTERMEDIATE = 'https://claude.ai/';

const TAB = { id: 7, url: CODE_URL, active: true, audible: false };
const pushed = [];
const updateListeners = [];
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
    getAll: async () => ({ origins: manifest.host_permissions, permissions: [] }),
    contains: async () => false,
  }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    executeScript: async () => [],
  }),
  tabs: ns('tabs', {
    onUpdated: { addListener: l => updateListeners.push(l) },
    query: async () => [TAB],
    // The settled address. This is the difference the fix rests on: the tab knows where
    // it is, the event only knows about one step on the way there.
    get: async id => {
      if (id !== TAB.id) throw new Error('no such tab');
      return TAB;
    },
    sendMessage: async (tabId, msg) => {
      if (msg?.channel === 'vibly/ai-config-changed') pushed.push(msg.config?.id ?? null);
      return { ok: true };
    },
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  if (!String(u).startsWith('file:')) throw new Error('network disabled in the test');
  return { ok: true, json: async () => JSON.parse(readFileSync(new URL(u), 'utf8')) };
};

await import('../extension/src/background/index.js');
const wait = ms => new Promise(r => setTimeout(r, ms));
await wait(150);

if (!updateListeners.length) {
  problems.push('the worker registered no tabs.onUpdated listener — the push path is gone');
}
const fire = (changeInfo) => { for (const l of updateListeners) l(TAB.id, changeInfo); };

// ---------------------------------------------------------------- 1: the intermediate step

/*
  One url event carrying an address the tab has already left. Nothing about it says
  "intermediate" — that is knowable only by asking where the tab is now.
*/
pushed.length = 0;
fire({ url: INTERMEDIATE });
await wait(150);

if (!pushed.length) {
  problems.push('a client-side url change pushed no configuration at all');
} else if (pushed.at(-1) !== 'claude-code') {
  problems.push(`an intermediate address pushed ${JSON.stringify(pushed.at(-1))} onto a /code tab, not claude-code`);
}

// ---------------------------------------------------------------- 2: the order that lost

/*
  THE REPORTED CASE. Both steps of one navigation, with the intermediate one handled
  last — which is what an asynchronous lookup does when two of them race. Under the old
  code the final step was computed from its own event and the intermediate from its own,
  so whichever finished last decided, and the sensor kept `claude`.
*/
pushed.length = 0;
fire({ url: CODE_URL });
fire({ url: INTERMEDIATE });
await wait(200);

if (pushed.some(id => id !== 'claude-code')) {
  problems.push(`a navigation left the tab as ${JSON.stringify(pushed.find(id => id !== 'claude-code'))} — the sensor drifts off /code`);
}

// ---------------------------------------------------------------- 3: a real page load

/*
  Unchanged, and it must stay that way: a page load carries `status`, the injection asks
  for itself with the right URL, and a push on top of that is the bug this guard was
  added for in the first place.
*/
pushed.length = 0;
fire({ url: INTERMEDIATE, status: 'loading' });
await wait(150);

if (pushed.length) {
  problems.push(`a page load pushed a configuration (${JSON.stringify(pushed)}) — the injection owns that moment`);
}

// ---------------------------------------------------------------- outcome

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}
console.log('OK — the sensor keeps its provider while the tab stays put');
process.exit(0);
