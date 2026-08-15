/**
 * Hela kedjan: den riktiga popupen mot den riktiga service workern mot en flik.
 *
 * De andra proven av reglaget stubbar bort ett lager var — det ena kör tappen utan
 * worker, det andra popupen utan worker. Varje fel som bor i skarven mellan dem är
 * osynligt för båda, och två sådana fel har redan sluppit igenom (tröskelfelet i
 * `broadcast`, och ägarskapsflaggan i tappen).
 *
 * Här körs `popup.js` mot workerns riktiga meddelandelyssnare, som i sin tur pratar
 * med en flik som beter sig som en spelare. Bara `chrome.*` och DOM är påhittade.
 *
 * Uppmätt 2026-08-15 med `flowPreview` + `flowPreviewEnd` från workerns konsol:
 * tappen och workern gör rätt. Det som återstod var popupens egen väg.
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

// ------------------------------------------------------------ fliken

const AUDIBLE_FLOOR = 0.05;
const tab = { id: 7, url: 'https://open.spotify.com/', title: 'Spotify', volume: START, muted: false };
Object.defineProperty(tab, 'audible', { get: () => tab.volume > AUDIBLE_FLOOR, enumerable: true });

const received = [];
let base = START;   // "volumeBeforeDuck" hos spelaren, i miniatyr
let previewPending = false;

// ------------------------------------------------------------ chrome för workern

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
    id: 'flow-test',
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
    get: async id => { if (id !== tab.id) throw new Error('ingen sådan flik'); return tab; },
    sendMessage: async (id, msg) => {
      if (id !== tab.id) throw new Error('ingen sådan flik');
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
  if (!String(u).startsWith('file:')) throw new Error('nätverk avstängt i testet');
  return { ok: true, json: async () => JSON.parse(readFileSync(new URL(u), 'utf8')) };
};

await import('../extension/src/background/index.js');

// ------------------------------------------------------------ popupen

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

/** Popupens enda väg till workern — samma lyssnare som i skarp drift. */
const popupChrome = {
  runtime: {
    id: 'flow-test',
    getURL: p => url(`../extension/${p}`).href,
    lastError: null,
    openOptionsPage() {},
    sendMessage: msg => new Promise((resolve, reject) => {
      const timer = setTimeout(() => reject(new Error(`inget svar på ${msg.cmd}`)), 3000);
      let answered = false;
      for (const l of messageListeners) {
        l(msg, { id: 'flow-test' }, value => {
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

/** En dragning: sista steget och släppet i samma andetag, som en mus gör. */
async function drag(values) {
  for (const [i, v] of values.entries()) {
    slider.value = String(v);
    await slider.fire('input');
    if (i < values.length - 1) await wait(5);
  }
  await slider.fire('change');
  await wait(400);
}

// ------------------------------------------------- 1: en dragning
{
  received.length = 0;
  await drag([60, 30, 15]);
  if (Math.abs(tab.volume - START) > 0.01) {
    problems.push(`efter en dragning: ${tab.volume.toFixed(2)} mot ${START} — tappen fick ${received.join(', ')}`);
  }
}

// ------------------------------------------------- 2: tre dragningar i rad
//
// Det rapporterade arbetsflödet: prova flera nivåer medan svaret strömmar.
{
  received.length = 0;
  for (const v of [[40], [20], [10, 5]]) await drag(v);
  if (Math.abs(tab.volume - START) > 0.01) {
    problems.push(`efter tre dragningar: ${tab.volume.toFixed(2)} mot ${START} — tappen fick ${received.join(', ')}`);
  }
}

// ------------------------------------------------- 3: hela vägen ner
{
  received.length = 0;
  await drag([30, 10, 0]);
  if (Math.abs(tab.volume - START) > 0.01) {
    problems.push(`efter dragning till 0: ${tab.volume.toFixed(2)} mot ${START} — tappen fick ${received.join(', ')}`);
  }
}

if (popupErrors.length) {
  for (const e of popupErrors) problems.push(`popupen klagade: ${e}`);
}

if (problems.length) {
  console.error(`FEL (${problems.length}):`);
  for (const p of problems) console.error(`  - ${p}`);
  process.exit(1);
}
console.log('Allt grönt: reglaget tar tillbaka musiken, hela kedjan.');
