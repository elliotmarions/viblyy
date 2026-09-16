/**
 * The level strip in the popup's status card draws the level Viblyy actually set.
 *
 * The card used to carry three 3 px bars — a decoration that moved in two speeds, fast
 * while the music was up and slow while it was down. It said nothing a reader could
 * measure, and it said the same thing at 15 % as at 55 %. The strip that replaced it is
 * a meter: the ceiling its bars reach IS `duckVolume`, so the picture and the number in
 * the sentence beside it cannot drift apart.
 *
 * That is the whole contract, and it is worth a test because the obvious way to build it
 * is the wrong one. A rule like `.status.ducking .strip { --lvl: 15% }` looks right on
 * the day it is written — 15 % is the default — and lies for every user who moves the
 * slider. The level therefore comes from the status payload, through JS, in EVERY state,
 * and this file is what fails if it ever goes back into the stylesheet as a constant.
 *
 * The scenarios run the real popup.js in a fake DOM built out of popup.html's own ids,
 * against a status payload the real service worker produced — only the fields under test
 * (the mode, the level, whether a duck is being held) are set by this file, so the shape
 * stays the worker's rather than this test's idea of it.
 *
 *   node tools/verify-status-strip.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const POPUP_HTML = readFileSync(url('../extension/src/ui/popup.html'), 'utf8');
const POPUP_JS = readFileSync(url('../extension/src/ui/popup.js'), 'utf8');
const THEME_CSS = readFileSync(url('../extension/src/ui/theme.css'), 'utf8');

const problems = [];

// ------------------------------------------------------------ the markup and the sheet

const strip = POPUP_HTML.match(/<span class="strip" id="status-strip"[^>]*>([\s\S]*?)<\/span>/);
if (!strip) {
  problems.push('popup.html has no <span class="strip" id="status-strip"> in the status card');
} else {
  const bars = (strip[1].match(/<i><\/i>/g) ?? []).length;
  if (bars !== 18) problems.push(`the strip has ${bars} bars, expected 18`);
}

// The three-bar meter is replaced, not joined: two meters in one card is two answers to
// one question, and the smaller one is the one that cannot be read.
if (POPUP_HTML.includes('id="status-meter"')) {
  problems.push('popup.html still carries the old three-bar meter (#status-meter) beside the strip');
}

// The ceiling is a custom property the bars are sized from, and each bar takes a share of
// it — a meter that drew the same bar eighteen times would read as switched off.
if (!/height:\s*calc\([^;]*var\(--lvl\)[^;]*var\(--f\)[^;]*\)/.test(THEME_CSS)) {
  problems.push('theme.css does not size the strip from --lvl and the per-bar share --f');
}

// Paused has to sit back down. It shares the ducking class, so without a height of its own
// it would draw the level the duck last stood at — the very state the strip must not blur.
if (!/\.status\.paused \.strip i\s*\{[^}]*height:\s*2px/.test(THEME_CSS)) {
  problems.push('theme.css does not lay the strip flat when the music is paused');
}

const shares = [...THEME_CSS.matchAll(/\.strip i:nth-child\(\d+\)\s*\{[^}]*--f:\s*([\d.]+)/g)].map(m => Number(m[1]));
if (shares.length !== 18) {
  problems.push(`theme.css gives ${shares.length} of the 18 bars a share of the ceiling, expected 18`);
}
if (new Set(shares).size < 8) {
  problems.push(`the bars take ${new Set(shares).size} distinct shares — the strip reads as one flat block`);
}
if (!shares.some(f => f === 1)) {
  problems.push('no bar reaches the ceiling, so the level the strip is drawing cannot be seen');
}

// A constant level in the stylesheet is the failure this file exists for.
const constant = THEME_CSS.match(/\.status\.ducking\s+\.strip\s*\{[^}]*--lvl:\s*(\d+)%/);
if (constant) {
  problems.push(`theme.css pins the ducked level at ${constant[1]} % — it has to come from duckVolume`);
}

// ------------------------------------------------------------ the service worker

const A = { id: 11, url: 'https://claude.ai/chat/abc', title: 'Chord practice — Claude', active: true };
const M = { id: 33, url: 'https://open.spotify.com/', title: 'Spotify', audible: true, active: false };
let openTabs = [A, M];

const stores = { local: new Map(), session: new Map() };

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

const readJson = u => JSON.parse(readFileSync(new URL(u), 'utf8'));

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
    contains: async () => false,
  }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    executeScript: async () => [],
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
    sendMessage: async () => ({ ok: true, affected: 0, elements: [] }),
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  if (!String(u).startsWith('file:')) throw new Error('network disabled in the test');
  return { ok: true, json: async () => readJson(u) };
};

await import('../extension/src/background/index.js');

const ask = cmd => new Promise((resolve, reject) => {
  const timer = setTimeout(() => reject(new Error(`no answer to ${cmd}`)), 4000);
  let answered = false;
  for (const l of messageListeners) {
    l({ channel: 'vibly/control', cmd }, { id: 'vibly-test', url: chrome.runtime.getURL('src/ui/popup.html') }, value => {
      if (answered) return;
      answered = true;
      clearTimeout(timer);
      resolve(value);
    });
  }
});

/** The shape under test is the worker's own, produced once and varied per scenario. */
const REAL = await ask('status');

// ------------------------------------------------------------ the popup's DOM

const ids = [...POPUP_HTML.matchAll(/\bid="([^"]+)"/g)].map(m => m[1]);

class El {
  constructor(tag = 'div') {
    this.tagName = tag.toUpperCase();
    this.children = [];
    this.dataset = {};
    this._props = {};
    this.style = {
      setProperty: (k, v) => { this._props[k] = String(v); },
      removeProperty: k => { delete this._props[k]; },
      getPropertyValue: k => this._props[k] ?? '',
    };
    this._attrs = {};
    this._on = {};
    this.hidden = false;
    this.textContent = '';
    this.className = '';
    this.value = '0';
    this.max = '100';
    this.checked = false;
    this.disabled = false;
  }
  append(...nodes) { this.children.push(...nodes); }
  replaceChildren(...nodes) { this.children = nodes; }
  setAttribute(k, v) { this._attrs[k] = String(v); }
  getAttribute(k) { return this._attrs[k] ?? null; }
  addEventListener(type, fn) { (this._on[type] ??= []).push(fn); }
  querySelectorAll() { return []; }
}

let byId = new Map();
let missingIds = [];

const document = {
  getElementById: id => {
    if (byId.has(id)) return byId.get(id);
    missingIds.push(id);
    return new El();
  },
  querySelectorAll: () => [],
  createElement: tag => new El(tag),
  createElementNS: (_ns, tag) => new El(tag),
  createTextNode: text => Object.assign(new El('#text'), { textContent: String(text) }),
  addEventListener() {},
};

/**
 * Mounts the popup against one status payload and gives back what the strip was told.
 *
 * `patch` is applied over the worker's own payload, so a scenario says only what it is
 * about: the mode, the level, and whether a duck is being held.
 */
async function mount(patch) {
  byId = new Map(ids.map(id => [id, new El()]));
  missingIds = [];

  const payload = {
    ...REAL,
    settings: { ...REAL.settings, ...(patch.settings ?? {}) },
    session: { ...REAL.session, ...(patch.session ?? {}) },
  };

  const popupChrome = {
    storage: { onChanged: { addListener: () => {} } },
    runtime: {
      id: 'vibly-test',
      getURL: p => url(`../extension/${p}`).href,
      lastError: null,
      openOptionsPage() {},
      sendMessage: async msg => (msg.cmd === 'status' ? payload : ask(msg.cmd)),
    },
  };

  const context = {
    console: { log() {}, warn() {}, error() {} },
    document,
    chrome: popupChrome,
    fetch: globalThis.fetch,
    requestAnimationFrame: fn => setTimeout(fn, 0),
    setTimeout, clearTimeout, Promise, JSON, Math, Number, String, Object, Set, RegExp, Error,
  };
  context.window = context;
  vm.createContext(context);

  try {
    vm.runInContext(POPUP_JS, context);
  } catch (e) {
    problems.push(`popup.js threw at load: ${e.message}`);
    return null;
  }

  await new Promise(r => setTimeout(r, 300));

  // Not `byId.get(...) ?? null`: an id that moved has to be named here too, or every
  // scenario below goes quiet at once and the run looks like a markup problem only.
  const el = byId.get('status-strip');
  if (!el) problems.push('popup.html declares no #status-strip for the popup to write to');
  return el ?? null;
}

// ------------------------------------------------------------ the scenarios

const scenarios = [
  {
    what: 'music playing, no duck held',
    patch: { settings: { enabled: true, mode: 'duck', duckVolume: 0.4 }, session: { duckedTabs: [], pausedTabs: [] } },
    lvl: '100%',
  },
  {
    /*
      THE SCENARIO THIS FILE WAS WRITTEN FOR. The slider is at 40 %, so the strip stands at
      40 % — not at the 15 % that was the default on the day the strip was drawn.
    */
    what: 'turned down to 40 %',
    patch: { settings: { enabled: true, mode: 'duck', duckVolume: 0.4 }, session: { duckedTabs: [M.id], pausedTabs: [] } },
    lvl: '40%',
  },
  {
    what: 'turned down to 5 %',
    patch: { settings: { enabled: true, mode: 'duck', duckVolume: 0.05 }, session: { duckedTabs: [M.id], pausedTabs: [] } },
    lvl: '5%',
  },
  {
    // Paused is not a low level: it is no level, and the strip is flat.
    what: 'paused',
    patch: { settings: { enabled: true, mode: 'pause', duckVolume: 0.4 }, session: { duckedTabs: [], pausedTabs: [M.id] } },
    lvl: '0%',
  },
  {
    what: 'Viblyy switched off',
    patch: { settings: { enabled: false, mode: 'duck', duckVolume: 0.4 }, session: { duckedTabs: [], pausedTabs: [] } },
    lvl: '0%',
  },
];

for (const s of scenarios) {
  const el = await mount(s.patch);
  if (!el) break;
  const got = el._props['--lvl'];
  if (got !== s.lvl) {
    problems.push(`${s.what}: the strip stands at ${got || '(nothing)'}, expected ${s.lvl}`);
  }
}

if (missingIds.length) {
  problems.push(`popup.js looks up elements popup.html does not declare: ${[...new Set(missingIds)].join(', ')}`);
}

// ------------------------------------------------------------ outcome

if (problems.length) {
  console.error('verify-status-strip: the strip is not drawing the level\n');
  for (const p of problems) console.error(`  - ${p}`);
  process.exitCode = 1;
} else {
  console.log(`verify-status-strip: ok — 18 bars, ${new Set(shares).size} shares, and the ceiling follows duckVolume in ${scenarios.length} states`);
}
