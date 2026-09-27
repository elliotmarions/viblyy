/**
 * Is a call left alone while the music goes down?
 *
 * Found 2026-09-27 in a Discord call: Viblyy Desktop turned the call down with the music,
 * and the people on it went quiet whenever Claude answered. The extension had the same
 * hole for tabs: a call site granted on the options page, or every site granted in
 * Chrome's settings, made an audible call tab a tab like any other. `calls.js` names the
 * call sites and `findAudibleTabs` passes over them.
 *
 * The test runs the REAL service worker against a stubbed `chrome.*` with two audible
 * tabs, Spotify and a Discord call, and every origin granted, then ducks, restores and
 * pauses. Spotify must get every command; the call none.
 *
 *   node tools/verify-call-tabs.mjs
 */

import { readFileSync } from 'node:fs';

const url = u => new URL(u, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const problems = [];

const { isCallTab, CALL_HOSTS } = await import('../extension/src/background/calls.js');

// ------------------------------------------------- 1: which urls are calls

for (const [u, call] of [
  ['https://discord.com/channels/1/2', true],
  ['https://ptb.discord.com/channels/1/2', true],
  ['https://meet.google.com/abc-defg-hij', true],
  ['https://app.zoom.us/wc/123/join', true],
  ['https://us02web.zoom.us/j/123', true],
  ['https://teams.microsoft.com/v2/', true],
  ['https://web.whatsapp.com/', true],
  ['https://open.spotify.com/', false],
  ['https://www.youtube.com/watch?v=x', false],
  ['https://claude.ai/new', false],
  ['https://notdiscord.com/', false],        // a suffix alone is not the site
  ['https://discord.com.evil.example/', false],
  ['not a url', false],
]) {
  if (isCallTab(u) !== call) problems.push(`isCallTab(${u}) should be ${call}`);
}
if (CALL_HOSTS.some(h => manifest.host_permissions.some(p => p.includes(`//${h}/`) || p.includes(`.${h}/`)))) {
  problems.push('a call site is in the manifest: it would be granted to everyone from the start');
}

// ------------------------------------------------- 2: the real worker, two audible tabs

const tabs = [
  { id: 1, url: 'https://open.spotify.com/', title: 'Spotify', audible: true, muted: false },
  { id: 2, url: 'https://discord.com/channels/1/2', title: 'Discord', audible: true, muted: false },
];
/** What each tab's tap received, in order. */
const received = new Map(tabs.map(t => [t.id, []]));

const stores = { local: new Map(), session: new Map() };
const area = store => ({
  async get(key) {
    if (key == null) return Object.fromEntries(store);
    const out = {};
    for (const k of [].concat(key)) if (store.has(k)) out[k] = store.get(k);
    return out;
  },
  async set(items) { for (const [k, v] of Object.entries(items)) store.set(k, v); },
  async remove(key) { for (const k of [].concat(key)) store.delete(k); },
  onChanged: { addListener() {} },
});

const messageListeners = [];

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
  storage: ns('storage', { local: area(stores.local), session: area(stores.session) }),
  runtime: ns('runtime', {
    id: 'vibly-test',
    getURL: p => url(`../extension/${p}`).href,
    getManifest: () => manifest,
    onMessage: { addListener: l => messageListeners.push(l) },
    lastError: null,
  }),
  // Every site granted, the way Chrome's "On all sites" leaves it: the call tab's url is visible.
  permissions: ns('permissions', {
    getAll: async () => ({ origins: [...manifest.host_permissions, '*://discord.com/*'], permissions: [] }),
    contains: async () => true,
  }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    executeScript: async () => [],
  }),
  tabs: ns('tabs', {
    query: async q => {
      let out = [...tabs];
      if (q?.audible) out = out.filter(t => t.audible);
      if (q?.muted === false) out = out.filter(t => !t.muted);
      return out;
    },
    get: async id => {
      const t = tabs.find(x => x.id === id);
      if (!t) throw new Error('no such tab');
      return t;
    },
    sendMessage: async (id, msg) => {
      if (!received.has(id)) throw new Error('no such tab');
      received.get(id).push(msg.cmd);
      return { ok: true, affected: 1 };
    },
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  if (!String(u).startsWith('file:')) throw new Error('network disabled in the test');
  return { ok: true, json: async () => JSON.parse(readFileSync(new URL(u), 'utf8')) };
};

await import('../extension/src/background/index.js');

const control = (cmd, extra = {}) => new Promise(resolve => {
  for (const l of messageListeners) l({ channel: 'vibly/control', cmd, ...extra }, { id: 'vibly-test', url: chrome.runtime.getURL('src/ui/popup.html') }, resolve);
});
const wait = ms => new Promise(r => setTimeout(r, ms));
await wait(200);

// The sweep at start restores whatever it finds; only what comes after counts.
for (const list of received.values()) list.length = 0;

await control('duck');
await wait(20);
await control('restore');
await wait(20);
await control('settings', { patch: { mode: 'pause' } });
await control('duck');
await wait(20);
await control('restore');
await wait(50);

const spotify = received.get(1), call = received.get(2);
if (!spotify.includes('duck')) problems.push(`the music was never turned down. Spotify got: ${spotify.join(', ') || '(nothing)'}`);
if (!spotify.includes('pause')) problems.push(`the music was never paused. Spotify got: ${spotify.join(', ') || '(nothing)'}`);
if (call.length) problems.push(`the call got commands: ${call.join(', ')}`);

if (problems.length) {
  console.error(`FAIL (${problems.length}):`);
  for (const p of problems) console.error(`  - ${p}`);
  process.exit(1);
}
console.log('All green: the music goes down and is paused, and the call is never touched.');
