/**
 * The level card in the popup draws the level Viblyy actually set, and the curve on it
 * draws what the music actually did.
 *
 * Since 2026-09-26 the popup is Viblyy Desktop's flyout, and the card is the flyout's: a
 * mini curve of the last fifteen minutes and, under it, the level the tabs are at now.
 * It replaced the eighteen-bar strip, and it keeps the strip's one contract — the number
 * IS `duckVolume`. The obvious way to build it is the wrong one: "15 %" written into the
 * markup looks right on the day it is written, at the default, and lies for every user
 * who moves the slider. So the number comes from the status payload, through JS, in every
 * state, and the card is hidden when there is no level of Viblyy's own to show.
 *
 * The curve adds a second contract, and it is the honesty rule the app's screenshots
 * are held to: the dips on it are ones the worker recorded. They come from `dips` in the
 * session state, opened and closed by the worker as the music is held and let go
 * (index.js, `recordDips`), and this file drives the real worker through a real duck and
 * restore to see that one dip appears, with a start and an end and nothing else in it.
 *
 * The scenarios run the real popup.js in a fake DOM built out of popup.html's own ids,
 * against a status payload the real service worker produced — only the fields under test
 * are set by this file, so the shape stays the worker's rather than this test's idea of it.
 *
 *   node tools/verify-level-card.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const POPUP_HTML = readFileSync(url('../extension/src/ui/popup.html'), 'utf8');
const POPUP_JS = readFileSync(url('../extension/src/ui/popup.js'), 'utf8');

const problems = [];

// ------------------------------------------------------------ the markup

for (const id of ['level', 'level-curve', 'level-value']) {
  if (!POPUP_HTML.includes(`id="${id}"`)) problems.push(`popup.html has no #${id} for the level card`);
}

// The strip is replaced, not joined: two meters in one popup is two answers to one question.
if (POPUP_HTML.includes('id="status-strip"')) {
  problems.push('popup.html still carries the eighteen-bar strip (#status-strip) beside the level card');
}

// A level written into the markup is the failure this file exists for.
const baked = POPUP_HTML.match(/id="level-value"[^>]*>([^<]+)</);
if (baked && baked[1].trim()) {
  problems.push(`popup.html writes "${baked[1].trim()}" into the level card — it has to come from duckVolume`);
}

// ------------------------------------------------------------ the service worker

const A = { id: 11, url: 'https://claude.ai/chat/abc', title: 'Chord practice — Claude', active: true };
const M = { id: 33, url: 'https://open.spotify.com/', title: 'Spotify', audible: true, active: false };
let openTabs = [A, M];
// Whether a tab answers that it turned something down: set for the worker's own duck below.
let affects = false;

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
    sendMessage: async () => ({ ok: true, affected: affects ? 1 : 0, elements: [] }),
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
 * Mounts the popup against one status payload and gives back what the level card was told.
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

  return { card: byId.get('level'), value: byId.get('level-value'), curve: byId.get('level-curve') };
}

// ------------------------------------------------------------ the scenarios

const scenarios = [
  {
    what: 'music playing, no duck held',
    patch: { settings: { enabled: true, mode: 'duck', duckVolume: 0.4 }, session: { duckedTabs: [], pausedTabs: [] } },
    value: '100 %',
  },
  {
    /*
      THE SCENARIO THIS FILE WAS WRITTEN FOR. The slider is at 40 %, so the card says
      40 % — not the 15 % that is the default.
    */
    what: 'turned down to 40 %',
    patch: { settings: { enabled: true, mode: 'duck', duckVolume: 0.4 }, session: { duckedTabs: [M.id], pausedTabs: [] } },
    value: '40 %',
  },
  {
    what: 'turned down to 5 %',
    patch: { settings: { enabled: true, mode: 'duck', duckVolume: 0.05 }, session: { duckedTabs: [M.id], pausedTabs: [] } },
    value: '5 %',
  },
  {
    // Paused is not a low level: it is no level, and the card says so in a word.
    what: 'paused',
    patch: { settings: { enabled: true, mode: 'pause', duckVolume: 0.4 }, session: { duckedTabs: [], pausedTabs: [M.id] } },
    value: 'Paused',
  },
  {
    // Off holds nothing down, so there is no level of Viblyy's to show.
    what: 'Viblyy switched off',
    patch: { settings: { enabled: false, mode: 'duck', duckVolume: 0.4 }, session: { duckedTabs: [], pausedTabs: [] } },
    value: null,
  },
];

for (const s of scenarios) {
  const got = await mount(s.patch);
  if (!got?.card || !got.value) { problems.push('the level card is not in popup.html'); break; }
  if (s.value === null) {
    if (!got.card.hidden) problems.push(`${s.what}: the level card is shown ("${got.value.textContent}") with no level to show`);
  } else if (got.card.hidden) {
    problems.push(`${s.what}: the level card is hidden, expected ${s.value}`);
  } else if (got.value.textContent !== s.value) {
    problems.push(`${s.what}: the card says ${JSON.stringify(got.value.textContent)}, expected ${JSON.stringify(s.value)}`);
  }
}

// The curve takes its dips from the payload, and only from there.
{
  const now = Date.now();
  const dips = [{ start: now - 6 * 60_000, end: now - 5 * 60_000 }, { start: now - 30_000, end: null }];
  const got = await mount({ settings: { enabled: true, mode: 'duck', duckVolume: 0.2 }, session: { duckedTabs: [M.id], pausedTabs: [], dips } });
  if (got?.curve?.dataset.dips !== '2') {
    problems.push(`the curve drew ${got?.curve?.dataset.dips ?? 'nothing'} dip(s) from a payload with 2`);
  }
}

// ------------------------------------------------------------ the worker records the dips

/*
  A real duck and a real restore through the worker's own control messages, with the
  music tab answering that it turned something down. One dip must open on the duck, close
  on the restore, and carry times and nothing else — no tab, no service, no page.
*/
{
  // Copied as they are read: the stubbed storage hands out the objects it holds, where
  // Chrome's hands out copies, and the restore would otherwise close the dip in `held` too.
  const read = async () => JSON.parse(JSON.stringify((await ask('status')).session));
  affects = true;
  const before = ((await read()).dips ?? []).length;
  await ask('duck');
  const held = await read();
  await ask('restore');
  const after = await read();
  affects = false;

  const opened = held.dips ?? [];
  const closed = after.dips ?? [];
  if (!(held.duckedTabs ?? []).length && !(held.pausedTabs ?? []).length) {
    problems.push('the worker held nothing down after a duck — the scenario did not reach the dips');
  } else if (opened.length !== before + 1 || opened[opened.length - 1].end != null) {
    problems.push(`a duck did not open one dip: ${JSON.stringify(opened)}`);
  } else if (closed.length !== before + 1 || typeof closed[closed.length - 1].end !== 'number') {
    problems.push(`the restore did not close the dip: ${JSON.stringify(closed)}`);
  } else {
    const keys = Object.keys(closed[closed.length - 1]).sort().join(',');
    if (keys !== 'end,start') problems.push(`a dip carries more than its times: ${keys}`);
  }
}

if (missingIds.length) {
  problems.push(`popup.js looks up elements popup.html does not declare: ${[...new Set(missingIds)].join(', ')}`);
}

// ------------------------------------------------------------ outcome

if (problems.length) {
  console.error('verify-level-card: the level card is not drawing what Viblyy did\n');
  for (const p of problems) console.error(`  - ${p}`);
  process.exitCode = 1;
} else {
  console.log(`verify-level-card: ok — the number follows duckVolume in ${scenarios.length} states, and the curve's dips are the worker's own`);
}
