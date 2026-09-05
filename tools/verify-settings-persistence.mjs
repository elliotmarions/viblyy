/**
 * Runs the real service worker against a stubbed chrome.* and checks that
 * code-owned keys never get stuck in chrome.storage.local.
 *
 * Why this needs its own check: `fadeInMs` cannot be set in any interface, but the
 * `settings` patch used to write back the whole DEFAULTS-filled object. The first
 * button press in the popup therefore froze the ramp lengths per installation, and a
 * change in the code never arrived. The failure shows in no interface — everything
 * reports success, the music just behaves as before.
 *
 *   node tools/verify-settings-persistence.mjs
 */

import { readFileSync } from 'node:fs';

const manifest = JSON.parse(
  readFileSync(new URL('../extension/manifest.json', import.meta.url), 'utf8'));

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
    async set(items) { for (const [k, v] of Object.entries(items)) store.set(k, v); },
    async remove(key) { for (const k of [].concat(key)) store.delete(k); },
    onChanged: { addListener() {} },
  };
}

const messageListeners = [];

/**
 * Everything outside storage is stubbed flat: the worker registers listeners and
 * starts the registry loop on import, and none of that belongs here. A
 * Proxy answers that surface without it having to be enumerated — it grows with the API.
 */
function autoStub(name) {
  const fn = () => undefined;
  return new Proxy(fn, {
    get(_t, prop) {
      if (prop === 'then') return undefined;               // not a thenable
      if (prop === 'addListener') {
        return name === 'runtime.onMessage' ? l => messageListeners.push(l) : () => {};
      }
      return autoStub(`${name}.${String(prop)}`);
    },
    apply() { return autoStub(`${name}()`); },
  });
}

/** A namespace that answers what I wrote and auto-stubs the rest. */
const ns = (name, obj) => new Proxy(obj, {
  get: (t, prop) => (prop in t ? t[prop] : autoStub(`${name}.${String(prop)}`)),
});

globalThis.chrome = new Proxy({
  storage: ns('storage', { local: area(local), session: area(session) }),
  runtime: ns('runtime', {
    id: 'vibly-test',
    getURL: p => `chrome-extension://vibly-test/${p}`,
    getManifest: () => manifest,
    onMessage: { addListener: l => messageListeners.push(l) },
    lastError: null,
  }),
  permissions: ns('permissions', {
    getAll: async () => ({ origins: [], permissions: [] }),
    contains: async () => true,
  }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    executeScript: async () => [],
  }),
  tabs: ns('tabs', {
    query: async () => [],
    sendMessage: async () => ({ ok: true, affected: 0 }),
  }),
}, {
  get(target, prop) {
    if (prop in target) return target[prop];
    return autoStub(String(prop));
  },
});

globalThis.fetch = async () => { throw new Error('network disabled in the test'); };

await import('../extension/src/background/index.js');

if (!messageListeners.length) {
  console.error('FAIL: no onMessage listener was registered — the test measures nothing');
  process.exit(1);
}

const send = msg => new Promise((resolve, reject) => {
  const timer = setTimeout(() => reject(new Error(`no answer to ${msg.cmd}`)), 5000);
  const done = value => { clearTimeout(timer); resolve(value); };
  for (const l of messageListeners) {
    try { l(msg, { id: 'vibly-test', url: chrome.runtime.getURL('src/ui/popup.html') }, done); }
    catch (e) { console.error('listener threw:', e); }
  }
});

const CODE_OWNED = ['fadeOutMs', 'fadeInMs'];
const problems = [];

// 1. An ordinary change in the popup must not put the ramp lengths in storage.
const afterPatch = await send({ channel: 'vibly/control', cmd: 'settings', patch: { duckVolume: 0.3 } });
const stored = local.get('vibly/settings') ?? {};

for (const key of CODE_OWNED) {
  if (key in stored) problems.push(`${key} was written to chrome.storage.local by an ordinary patch`);
  if (typeof afterPatch?.[key] !== 'number') problems.push(`${key} is missing from the answer to the popup`);
}
if (stored.duckVolume !== 0.3) problems.push('the patch\'s own value did not reach storage');

// 2. An installation that already froze the value should thaw: storage doesn't beat the code.
local.set('vibly/settings', { duckVolume: 0.3, fadeInMs: 450, fadeOutMs: 900 });
const afterThaw = await send({ channel: 'vibly/control', cmd: 'settings', patch: { mode: 'duck' } });
const thawed = local.get('vibly/settings') ?? {};

for (const key of CODE_OWNED) {
  if (key in thawed) problems.push(`${key} was still in storage after a new patch`);
}
if (afterThaw.fadeInMs === 450) {
  problems.push('fadeInMs was still read from storage (450) instead of from DEFAULTS');
}
if (afterThaw.duckVolume !== 0.3) problems.push('the cleanup took a user setting with it');

// 3. The slider bottoms out at 1 %, and the floor also applies to what is already in storage.
//
// A saved zero from an older version must not survive as a duck level: 0 is the only
// volume Chrome stops counting as `audible` — measured in real Chromium 2026-08-20,
// 0.004 is still audible — and a turn that ducks there loses its own tab.
// The floor therefore sits at read time and not only in the popup.

{
  const floored = await send({ channel: 'vibly/control', cmd: 'settings', patch: { duckVolume: 0 } });
  if (floored.duckVolume !== 0.01) {
    problems.push(`a patch with 0 gave ${floored.duckVolume} instead of the floor 0.01`);
  }
  if ((local.get('vibly/settings') ?? {}).duckVolume !== 0.01) {
    problems.push('the zero was written to storage instead of the floor');
  }

  // Straight into storage, the way an older version would have left it.
  local.set('vibly/settings', { duckVolume: 0 });
  const read = await send({ channel: 'vibly/control', cmd: 'status' });
  if (read.settings.duckVolume !== 0.01) {
    problems.push(`a saved zero was read as ${read.settings.duckVolume} instead of 0.01`);
  }
}

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — code-owned keys stay in the code');
console.log(`     fadeOutMs ${afterThaw.fadeOutMs} ms down, fadeInMs ${afterThaw.fadeInMs} ms up`);
console.log(`     storage contains: ${JSON.stringify(thawed)}`);
