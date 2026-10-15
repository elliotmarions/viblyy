/**
 * The status card names no service.
 *
 * It used to name two: "Spotify is playing" on the line, "Claude is writing." under it,
 * and a chip for each beside them. Every one of those is true — the registry knows the
 * music service by domain and the AI by provider id — and none of them is the question
 * the card answers. What the card is for is what Viblyy is doing right now: the music is
 * up, or it is down to this much, or it is paused. Which brands happen to be involved is
 * the one thing the reader can already see, in the two tabs they just came from.
 *
 * Removed on request 2026-09-16, together with the chips. The line is now "Music
 * playing" and the sub-line speaks about the answer rather than about whoever is writing
 * it. The card of 2026-10-10 has a box for what is playing, and it says "Music" too.
 *
 * THE PICKER IS THE EXCEPTION AND IT IS DELIBERATE. "Watch this AI tab" exists to tell
 * two tabs apart, and a name is the only thing that can do that, so this file asserts the
 * card is quiet AND that the picker still speaks. Without the second half a tidy-up could
 * strip the names from the one control that needs them and stay green.
 *
 * The labels are read out of the bundled registry rather than listed here, so a service
 * added tomorrow is covered by the same assertion.
 *
 *   node tools/verify-status-names.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const REGISTRY = JSON.parse(readFileSync(url('../extension/src/registry/providers.json'), 'utf8'));
const POPUP_HTML = readFileSync(url('../extension/src/ui/popup.html'), 'utf8');
const POPUP_JS = readFileSync(url('../extension/src/ui/popup.js'), 'utf8');

const problems = [];

/** Every name the registry knows, longest first so the report names the whole one. */
const LABELS = [...new Set([...(REGISTRY.music ?? []), ...(REGISTRY.ai ?? [])].map(p => p.label))]
  .filter(Boolean)
  .sort((a, b) => b.length - a.length);

// ------------------------------------------------------------ the service worker

const A = { id: 11, url: 'https://claude.ai/chat/abc', title: 'Chord practice — Claude', active: true };
const M = { id: 33, url: 'https://open.spotify.com/', title: 'Late Night Focus', audible: true, active: false };
const openTabs = [A, M];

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

const REAL = await ask('status');

// ------------------------------------------------------------ the popup's DOM

const ids = [...POPUP_HTML.matchAll(/\bid="([^"]+)"/g)].map(m => m[1]);

class El {
  constructor(tag = 'div') {
    this.tagName = tag.toUpperCase();
    this.children = [];
    this.dataset = {};
    this.style = { setProperty() {}, removeProperty() {}, getPropertyValue: () => '' };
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
  /** Everything a reader would see in this element, its children included. */
  get text() {
    const own = this.hidden ? '' : this.textContent;
    return [own, ...this.children.map(c => (c instanceof El ? c.text : ''))].join(' ').trim();
  }
}

let byId = new Map();

const document = {
  getElementById: id => byId.get(id) ?? new El(),
  querySelectorAll: () => [],
  createElement: tag => new El(tag),
  createElementNS: (_ns, tag) => new El(tag),
  createTextNode: text => Object.assign(new El('#text'), { textContent: String(text) }),
  addEventListener() {},
};

async function mount(patch) {
  byId = new Map(ids.map(id => [id, new El()]));

  const payload = {
    ...REAL,
    settings: { ...REAL.settings, ...(patch.settings ?? {}) },
    session: { ...REAL.session, ...(patch.session ?? {}) },
    // Nothing has driven the music in a fresh worker, so `controllingTabId` is null and
    // the three phases of a live turn are unreachable without saying who is driving and
    // how far along the turn is. Both are fields the worker fills in production.
    aiTabs: { ...REAL.aiTabs, ...(patch.aiTabs ?? {}) },
    detection: { ...REAL.detection, ...(patch.detection ?? {}) },
    desktop: patch.desktop ?? REAL.desktop,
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
  return byId;
}

// ------------------------------------------------------------ the scenarios

const held = { duckedTabs: [M.id], pausedTabs: [] };
const idle = { duckedTabs: [], pausedTabs: [] };

/** The tab the worker says is driving, and how far along its turn is. */
const driving = { controllingTabId: A.id };
const turn = (pending, responded) => ({ tabs: { [String(A.id)]: { pending, responded } } });

/** Viblyy Desktop linked, with its turn in this phase: what the worker's `desktopView` returns. */
const linkedTo = phase => ({
  linked: true,
  owns: true,
  state: { surface: 'claude-code', phase, ducked: phase === 'answered', paused: false, mode: 'duck', level: 15, duckAt: 'on-response-end' },
});

const scenarios = [
  { what: 'music playing, no AI tab', patch: { settings: { enabled: true, mode: 'duck' }, session: idle } },
  {
    what: 'music playing, waiting',
    patch: { settings: { enabled: true, mode: 'duck' }, session: idle, aiTabs: driving, detection: turn([], false) },
  },
  {
    what: 'music playing, working',
    patch: { settings: { enabled: true, mode: 'duck' }, session: idle, aiTabs: driving, detection: turn(['network'], false) },
  },
  {
    what: 'music playing, writing',
    patch: { settings: { enabled: true, mode: 'duck' }, session: idle, aiTabs: driving, detection: turn(['network'], true) },
  },
  { what: 'turned down', patch: { settings: { enabled: true, mode: 'duck', duckVolume: 0.15 }, session: { ...held, duckedBy: 'claude' } } },
  { what: 'paused', patch: { settings: { enabled: true, mode: 'pause' }, session: { duckedTabs: [], pausedTabs: [M.id], duckedBy: 'claude' } } },
  { what: 'switched off', patch: { settings: { enabled: false }, session: idle } },
  // Viblyy Desktop linked: the card names the app, never the service behind it.
  {
    what: 'music playing, no AI tab, Viblyy Desktop working', desktop: true,
    patch: { settings: { enabled: true, mode: 'duck' }, session: idle, desktop: linkedTo('working') },
  },
  {
    what: 'turned down by Viblyy Desktop', desktop: true,
    patch: { settings: { enabled: true, mode: 'duck', duckVolume: 0.15 }, session: { ...held, duckedBy: 'desktop' }, desktop: linkedTo('answered') },
  },
];

/** The sub-line each scenario produced, for the progression check further down. */
const subsByScenario = new Map();

for (const s of scenarios) {
  const page = await mount(s.patch);
  if (!page) break;
  subsByScenario.set(s.what, page.get('status-sub')?.text ?? '');

  const card = [page.get('status-line'), page.get('status-sub'), page.get('status-chips')]
    .map(el => el?.text ?? '')
    .join(' ')
    .trim();

  const named = LABELS.filter(label => card.includes(label));
  if (named.length) {
    problems.push(`${s.what}: the card names ${named.join(', ')} — "${card}"`);
  }

  const chips = page.get('status-chips');
  if (chips?.children.length) {
    problems.push(`${s.what}: the card still carries ${chips.children.length} chip(s)`);
  }

  // Linked, the header says so and the card says what the app is doing; not linked, neither.
  // While the app owns the music the controls step aside for the hand-off panel, which
  // says where the work is. Not linked, the controls are the reader's and there is no panel.
  const handoff = page.get('handoff');
  const controls = ['mode-section', 'volume-section', 'control-section'];
  if (s.desktop) {
    // The title is static markup, which the stub DOM does not read: shown here, worded there.
    if (handoff?.hidden !== false) problems.push(`${s.what}: the hand-off panel is not shown`);
    if (!POPUP_HTML.includes('Working in Viblyy Desktop')) {
      problems.push('popup.html: the hand-off panel does not say the work is in Viblyy Desktop');
    }
    const shown = controls.filter(id => page.get(id)?.hidden === false);
    if (shown.length) problems.push(`${s.what}: ${shown.join(', ')} still shown while Viblyy Desktop owns the music`);
    if (!(page.get('handoff-sub')?.text ?? '').includes('15 %')) {
      problems.push(`${s.what}: the panel does not say what the app has chosen — "${page.get('handoff-sub')?.text}"`);
    }
  } else {
    if (handoff?.hidden === false) problems.push(`${s.what}: the hand-off panel is shown with no app linked`);
    if (s.patch.settings?.enabled !== false && page.get('mode-section')?.hidden === true) {
      problems.push(`${s.what}: "What to do" is hidden with no app linked`);
    }
  }

  const mark = page.get('desktop-link');
  if (s.desktop) {
    if (mark?.hidden !== false) problems.push(`${s.what}: the header does not show the link to Viblyy Desktop`);
    // Named in the header and the hand-off panel already; a third time in the card was
    // reported as too many (2026-09-25).
    if (card.includes('Viblyy Desktop')) problems.push(`${s.what}: the card names Viblyy Desktop again — "${card}"`);
    if (!(page.get('status-sub')?.text ?? '').length) problems.push(`${s.what}: the card says nothing about the app's turn`);
  } else if (mark?.hidden === false) {
    problems.push(`${s.what}: the header shows a link to Viblyy Desktop that is not there`);
  }

  // The card has to keep saying something. An empty line would pass every assertion above.
  if (!(page.get('status-line')?.text ?? '').length) {
    problems.push(`${s.what}: the status line is empty`);
  }
}

/*
  THE THREE PHASES ARE STILL THREE SENTENCES.

  They used to differ by the verb after a service name — "Waiting for Claude", "Claude is
  working", "Claude is writing". Take the name out carelessly and all three collapse into
  one sentence about an answer, and the box stops being readable as a progression, which
  is the whole reason the phases were split apart in the first place.
*/
const phaseLines = new Set(
  ['music playing, waiting', 'music playing, working', 'music playing, writing']
    .map(w => subsByScenario.get(w) ?? ''),
);
if (phaseLines.size !== 3) {
  problems.push(`the three phases of a live turn read as ${phaseLines.size} sentence(s): ${[...phaseLines].join(' | ')}`);
}

// The markup must not keep an empty slot around for chips that no longer exist.
if (POPUP_HTML.includes('id="status-chips"')) {
  problems.push('popup.html still declares #status-chips');
}

// ------------------------------------------------------------ and the picker still names the tab

const page = await mount({ settings: { enabled: true, mode: 'duck' }, session: idle });
const rows = (page?.get('aiTabs')?.children ?? []).map(c => c.text);
if (!rows.some(t => t.includes('Chord practice'))) {
  problems.push(`the picker no longer names the tab it is watching: ${rows.join(' | ') || '(no rows)'}`);
}

// ------------------------------------------------------------ outcome

if (problems.length) {
  console.error('verify-status-names: the status card is naming services\n');
  for (const p of problems) console.error(`  - ${p}`);
  process.exitCode = 1;
} else {
  console.log(`verify-status-names: ok — ${scenarios.length} states, none of the ${LABELS.length} registry names in the card, and the picker still names its tab`);
}
