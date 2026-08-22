/**
 * Checks that a duck isn't left standing when the extension is reloaded.
 *
 * Reported 2026-08-15, and the thing that made every debugging round that day
 * impossible to trust: reload the extension while the music is ducked and it never
 * comes back. The bridge in every open tab is orphaned — the log says
 * `Could not establish connection` — and the worker starts with an empty memory, so no
 * tur tar slut och ingen `restore` skickas.
 *
 * Measured in real Chromium 2026-08-20 with `tools/probe-extension-reload.mjs`:
 * the tap in MAIN world lives on with all its state (`volumeBeforeDuck` 0.80), and a
 * `restore` after fresh injection brings the music back. All that was missing was
 * someone to ask. The worker now does that itself, once per load.
 *
 * This test runs the real service worker against fake tabs and measures what it
 * sends at startup. The tap's own `respect-manual` guard — only touching elements
 * Flow ducked itself — is measured in `verify-restore-target.mjs` and not repeated here.
 *
 *   node tools/verify-reload-recovery.mjs
 */

import { readFileSync } from 'node:fs';

const url = u => new URL(u, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));

const problems = [];

// ------------------------------------------------------------ flikarna

/**
 * Four tabs, and three of them exist so the sweep has something to rule out.
 *
 * `url` is missing for tab 3 for the same reason as in production: Chrome hides the
 * address for origins we don't have host permission to, and that is the limit of what
 * we may touch. Tab 4 is discarded — the page is no longer there to duck, and an
 * injection would have woken it for nothing.
 */
function makeTabs() {
  return [
    { id: 1, url: 'https://open.spotify.com/', ducked: true, paused: false },
    { id: 2, url: 'https://claude.ai/', ducked: false, paused: false },
    { id: 3, url: undefined, ducked: true, paused: false },
    { id: 4, url: 'https://music.youtube.com/', ducked: true, paused: true, discarded: true },
  ];
}

let tabs = makeTabs();
let sent = [];
let injected = [];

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
    id: 'flow-test',
    getURL: p => url(`../extension/${p}`).href,
    getManifest: () => manifest,
    onMessage: { addListener() {} },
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
    executeScript: async ({ target }) => { injected.push(target.tabId); return []; },
  }),
  tabs: ns('tabs', {
    query: async q => {
      let out = tabs;
      if (q?.audible) out = out.filter(() => false);   // nothing is "audible" after a reload
      return out;
    },
    get: async id => tabs.find(t => t.id === id) ?? Promise.reject(new Error('no such tab')),
    sendMessage: async (id, msg) => {
      const tab = tabs.find(t => t.id === id);
      if (!tab) throw new Error('no such tab');
      if (!injected.includes(id)) throw new Error('Could not establish connection.');
      sent.push({ id, cmd: msg.cmd, mode: msg.mode });

      // The tap in miniature: `respect-manual` only touches what Flow took itself.
      if (msg.cmd === 'restore' && tab.ducked) { tab.ducked = false; return { ok: true, affected: 1 }; }
      if (msg.cmd === 'resume' && tab.paused) { tab.paused = false; return { ok: true, affected: 1 }; }
      return { ok: true, affected: 0 };
    },
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  if (!String(u).startsWith('file:')) throw new Error('network disabled in the test');
  return { ok: true, json: async () => JSON.parse(readFileSync(new URL(u), 'utf8')) };
};

/** The worker's startup is fire-and-forget. Wait until it stops sending. */
async function settle(ticks = 25) {
  for (let i = 0, quiet = 0; i < 400 && quiet < ticks; i++) {
    const before = sent.length + injected.length;
    await new Promise(r => setTimeout(r, 1));
    quiet = before === sent.length + injected.length ? quiet + 1 : 0;
  }
}

// ------------------------------------------------------------ 1: efter en omladdning

await import('../extension/src/background/index.js');
await settle();

const swept = sent.filter(m => m.id === 1);
if (!swept.some(m => m.cmd === 'restore' && m.mode === 'respect-manual')) {
  problems.push('tab 1 got no restore at worker start — the duck is left standing');
}
if (!swept.some(m => m.cmd === 'resume' && m.mode === 'respect-manual')) {
  problems.push('tab 1 got no resume — a duck that ended as a pause is left standing');
}
if (tabs[0].ducked) problems.push('tab 1 is still ducked after the sweep');

if (!injected.includes(1)) {
  problems.push('the sweep talked without injecting first — after a reload the bridge is orphaned');
}
if (sent.some(m => m.id === 3)) problems.push('the sweep touched a tab we lack host permission to');
if (injected.includes(4) || sent.some(m => m.id === 4)) {
  problems.push('the sweep woke a discarded tab');
}
if (!sent.some(m => m.id === 2)) {
  problems.push('the sweep skipped a tab without a duck — we cannot know in advance which are stranded');
}

// ------------------------------------------------------------ 2: the worker wakes from sleep

const before = sent.length;
tabs = makeTabs();
injected = [];
await import('../extension/src/background/index.js?vaken');
await settle();

if (sent.length !== before) {
  problems.push(`the worker swept again although the marker was still there: ${sent.length - before} command(s)`);
}

// ------------------------------------------------------------ 3: the next load sweeps again

stores.session.clear();
sent = [];
injected = [];
tabs = makeTabs();
await import('../extension/src/background/index.js?omladdad');
await settle();

if (!sent.some(m => m.id === 1 && m.cmd === 'restore')) {
  problems.push('a new load did not sweep — the marker must follow storage.session, which the reload empties');
}

// ------------------------------------------------------------ utfall

if (problems.length) {
  console.error('FEL:');
  for (const p of problems) console.error(' -', p);
  process.exit(1);
}
console.log('OK — a duck left standing at reload is taken back, and only once per load');
