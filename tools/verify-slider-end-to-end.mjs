/**
 * The whole chain: the real popup against the real service worker against a tab.
 *
 * The other slider tests each stub out one layer — one runs the tap without the
 * worker, the other the popup without the worker. Any bug living in the seam between
 * them is invisible to both, and two such bugs have already slipped through (the
 * threshold bug in `broadcast`, and the ownership flag in the tap).
 *
 * Here `popup.js` runs against the worker's real message listener, which in turn talks
 * to a tab that behaves like a player. Only `chrome.*` and the DOM are fake.
 *
 * Measured 2026-08-15 with `viblyPreview` + `viblyPreviewEnd` from the worker's console:
 * the tap and the worker do the right thing. What remained was the popup's own path.
 *
 *   node tools/verify-slider-end-to-end.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const url = u => new URL(u, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const POPUP_JS = readFileSync(url('../extension/src/ui/popup.js'), 'utf8');
const POPUP_HTML = readFileSync(url('../extension/src/ui/popup.html'), 'utf8');

const problems = [];
const START = 0.8;

// ------------------------------------------------------------- the tab

const AUDIBLE_FLOOR = 0.05;
const tab = { id: 7, url: 'https://open.spotify.com/', title: 'Spotify', volume: START, muted: false };
Object.defineProperty(tab, 'audible', { get: () => tab.volume > AUDIBLE_FLOOR, enumerable: true });

const received = [];
let base = START;   // "volumeBeforeDuck" hos spelaren, i miniatyr
let previewPending = false;

// ------------------------------------------------------------ chrome for the worker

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
    get: async id => { if (id !== tab.id) throw new Error('no such tab'); return tab; },
    sendMessage: async (id, msg) => {
      if (id !== tab.id) throw new Error('no such tab');
      received.push(msg.cmd);
      if (msg.cmd === 'preview') { previewPending = true; tab.volume = base * msg.volume; }
      if (msg.cmd === 'preview-end') {
        if (!previewPending) return { ok: true, affected: 0 };
        previewPending = false;
        tab.volume = base;
        return { ok: true, affected: 1 };
      }
      if (msg.cmd === 'duck') tab.volume = base * msg.volume;
      if (msg.cmd === 'restore') tab.volume = base;
      return { ok: true, affected: 1 };
    },
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  if (!String(u).startsWith('file:')) throw new Error('network disabled in the test');
  return { ok: true, json: async () => JSON.parse(readFileSync(new URL(u), 'utf8')) };
};

await import('../extension/src/background/index.js');

// ------------------------------------------------------------ the popup

const ids = [...POPUP_HTML.matchAll(/\bid="([^"]+)"/g)].map(m => m[1]);

class El {
  constructor(tag = 'div') {
    this.tagName = tag.toUpperCase();
    this.children = [];
    this.dataset = {};
    this.style = { setProperty() {} };
    this._on = {};
    this.hidden = false;
    this.textContent = '';
    this.className = '';
    this.title = '';
    this.value = '15';
    this.max = '100';
    this.checked = false;
  }
  append(...n) { this.children.push(...n); }
  replaceChildren(...n) { this.children = n; }
  setAttribute() {}
  getAttribute() { return null; }
  addEventListener(type, fn) { (this._on[type] ??= []).push(fn); }
  querySelectorAll() { return []; }
  async fire(type) { for (const fn of this._on[type] ?? []) await fn({ target: this }); }
}

const byId = new Map(ids.map(id => [id, new El()]));
const document = {
  getElementById: id => byId.get(id) ?? null,
  querySelectorAll: () => [],
  createElement: t => new El(t),
  createElementNS: (_n, t) => new El(t),
  createTextNode: text => Object.assign(new El('#text'), { textContent: String(text) }),
  addEventListener() {},
};

/** The popup's only route to the worker — the same listener as in production. */
const popupChrome = {
  // The popup subscribes to `storage.session` to follow a turn while it is open.
  // Stubbed here because the popup now depends on it at load: without the field the
  // script throws before it has drawn anything, which every assertion below reads as
  // its own failure.
  storage: { onChanged: { addListener: () => {} } },
  runtime: {
    id: 'vibly-test',
    getURL: p => url(`../extension/${p}`).href,
    lastError: null,
    openOptionsPage() {},
    sendMessage: msg => new Promise((resolve, reject) => {
      const timer = setTimeout(() => reject(new Error(`no answer to ${msg.cmd}`)), 3000);
      let answered = false;
      for (const l of messageListeners) {
        l(msg, { id: 'vibly-test', url: chrome.runtime.getURL('src/ui/popup.html') }, value => {
          if (answered) return;
          answered = true;
          clearTimeout(timer);
          resolve(value);
        });
      }
    }),
  },
};

const popupErrors = [];
const context = {
  console: { log() {}, warn() {}, error: (...a) => popupErrors.push(a.join(' ')) },
  document,
  chrome: popupChrome,
  fetch: globalThis.fetch,
  requestAnimationFrame: fn => setTimeout(fn, 0),
  setTimeout, clearTimeout, Promise, JSON, Math, Number, String, Object, Set, RegExp, Error,
};
context.window = context;
vm.createContext(context);

process.on('unhandledRejection', e => popupErrors.push(`obehandlat avslag: ${e?.message ?? e}`));

vm.runInContext(POPUP_JS, context);
const wait = ms => new Promise(r => setTimeout(r, ms));
await wait(300);

const slider = byId.get('duckVolume');

/** A drag: the last step and the release in one breath, the way a mouse does it. */
async function drag(values) {
  for (const [i, v] of values.entries()) {
    slider.value = String(v);
    await slider.fire('input');
    if (i < values.length - 1) await wait(5);
  }
  await slider.fire('change');
  await wait(400);
}

// ------------------------------------------------- 1: one drag
{
  received.length = 0;
  await drag([60, 30, 15]);
  if (Math.abs(tab.volume - START) > 0.01) {
    problems.push(`after one drag: ${tab.volume.toFixed(2)} against ${START} — the tap got ${received.join(', ')}`);
  }
}

// ------------------------------------------------- 2: three drags in a row
//
// The reported workflow: try several levels while the answer streams.
{
  received.length = 0;
  for (const v of [[40], [20], [10, 5]]) await drag(v);
  if (Math.abs(tab.volume - START) > 0.01) {
    problems.push(`after three drags: ${tab.volume.toFixed(2)} against ${START} — the tap got ${received.join(', ')}`);
  }
}

// ------------------------------------------------- 3: all the way down
{
  received.length = 0;
  await drag([30, 10, 0]);
  if (Math.abs(tab.volume - START) > 0.01) {
    problems.push(`after a drag to 0: ${tab.volume.toFixed(2)} against ${START} — the tap got ${received.join(', ')}`);
  }
}

if (popupErrors.length) {
  for (const e of popupErrors) problems.push(`the popup complained: ${e}`);
}

if (problems.length) {
  console.error(`FAIL (${problems.length}):`);
  for (const p of problems) console.error(`  - ${p}`);
  process.exit(1);
}
console.log('All green: the slider brings the music back, the whole chain.');
