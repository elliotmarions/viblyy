/**
 * Does the command reach a tab that has become too quiet to count as audible?
 *
 * `broadcast` finds recipients with `chrome.tabs.query({ audible: true })`, and a
 * a tab turned down far enough no longer counts as audible. Every command that
 * LOWERS the volume therefore destroys the search for itself, and whatever should
 * the music finds nobody to talk to.
 *
 * The stub below is deliberately stricter than the browser that was measured: in real
 * Chromium 2026-08-20 the flag flips at EXACTLY zero and nowhere else — 0.004 still
 * counts as audible — but where the line sits is the browser's business and can move.
 * The test should fell the code if it moves, not only if it stays put.
 *
 * The pause had the bug first and was solved with `pausedTabs`. The preview and the
 * duck carried it until 2026-08-15: the "turn down to" slider went to 0, and a drag
 * there left the music silent with no way back.
 *
 * The test runs the REAL service worker against a stubbed `chrome.*` where the tab's
 * `audible` follows its volume — that is, the browser property that felled us.
 * Both earlier tests for this bug stubbed out the worker itself, and missed it.
 *
 *   node tools/verify-quiet-tab-reach.mjs
 */

import { readFileSync } from 'node:fs';

const url = u => new URL(u, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const problems = [];

// The tab mirrors a real player: the volume drops when the tap gets a command, and
// `audible` follows the volume exactly as Chrome lets it.
const AUDIBLE_FLOOR = 0.05;   // stricter than reality, see the note at the top
const tab = { id: 7, url: 'https://open.spotify.com/', title: 'Spotify', volume: 0.8, muted: false };
Object.defineProperty(tab, 'audible', { get: () => tab.volume > AUDIBLE_FLOOR, enumerable: true });

/** What the tap received, in order. */
const received = [];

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
  permissions: ns('permissions', {
    getAll: async () => ({ origins: manifest.host_permissions, permissions: [] }),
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
      let out = [tab];
      if (q?.audible) out = out.filter(t => t.audible);
      if (q?.muted === false) out = out.filter(t => !t.muted);
      return out;
    },
    get: async id => {
      if (id !== tab.id) throw new Error('no such tab');
      return tab;
    },
    // The tap in miniature: it does to the tab's volume what the real one does to the element's.
    sendMessage: async (id, msg) => {
      if (id !== tab.id) throw new Error('no such tab');
      received.push(msg.cmd);
      if (msg.cmd === 'preview') tab.volume = 0.8 * msg.volume;
      if (msg.cmd === 'duck') tab.volume = 0.8 * msg.volume;
      if (msg.cmd === 'preview-end' || msg.cmd === 'restore') tab.volume = 0.8;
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

// ------------------------------------------------- 1: drag all the way down to zero

{
  received.length = 0;
  await control('preview', { volume: 0.15 });
  await control('preview', { volume: 0 });          // reglaget i botten
  if (tab.audible) problems.push('the premise broke: the tab still counts as audible');

  await control('preview-end');
  await wait(50);

  if (!received.includes('preview-end')) {
    problems.push(`preview-end never reached the tab. The tap got: ${received.join(', ') || '(nothing)'}`);
  }
  if (tab.volume < 0.7) {
    problems.push(`the music did not come back: ${tab.volume.toFixed(2)} against 0.80`);
  }
}

// ------------------------------------------------- 2: an ordinary turn, deeply ducked
//
// The same trap in the main vibly. With a duck below the threshold, restore finds no
// tab to talk to, and the music stays down for the rest of the session.

{
  received.length = 0;
  tab.volume = 0.8;
  await control('settings', { patch: { duckVolume: 0.02 } });

  await control('duck');
  await wait(20);
  if (tab.audible) problems.push('the premise broke: the tab is audible despite a deep duck');

  await control('restore');
  await wait(50);

  if (!received.includes('restore')) {
    problems.push(`restore never reached the tab. The tap got: ${received.join(', ') || '(nothing)'}`);
  }
  if (tab.volume < 0.7) {
    problems.push(`the music did not come back after the turn: ${tab.volume.toFixed(2)} against 0.80`);
  }
}

// ------------------------------------------------- 3: the drag continues upwards
//
// The trap springs MID-DRAG already, not only at the release. If the slider pauses at
// the bottom, Chrome has time to stop counting the tab as audible — measured in real
// Chromium 2026-08-20 it takes a good second — and the next preview in the same drag
// then searches a list the drag just emptied. The music doesn't come back up with it,
// however far you drag, until you release.

{
  received.length = 0;
  tab.volume = 0.8;
  await control('preview', { volume: 0.15 });
  await control('preview', { volume: 0 });          // reglaget i botten
  if (tab.audible) problems.push('the premise broke: the tab still counts as audible');

  await control('preview', { volume: 0.5 });        // and up again, without releasing
  await wait(50);

  if (received.filter(c => c === 'preview').length < 3) {
    problems.push(`the preview on the way up never reached the tab. The tap got: ${received.join(', ') || '(nothing)'}`);
  }
  if (tab.volume < 0.35) {
    problems.push(`the music did not follow the slider up: ${tab.volume.toFixed(2)} against 0.40`);
  }

  await control('preview-end');
  await wait(50);
}

if (problems.length) {
  console.error(`FAIL (${problems.length}):`);
  for (const p of problems) console.error(`  - ${p}`);
  process.exit(1);
}
console.log('All green: the command arrives even when the tab has gone quiet below the threshold.');
