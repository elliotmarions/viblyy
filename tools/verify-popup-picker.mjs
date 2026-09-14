/**
 * Runs the real popup against the real service worker and checks that the tab
 * picker is drawn.
 *
 * Exists because an empty picker cannot be told from a broken one by looking. The
 * section is hidden with `hidden`, and every route there — a thrown `listAiTabs`, a
 * message that doesn't arrive, an empty list — gives exactly the same picture:
 * nothing. That cost two debugging rounds of guessing instead of measuring.
 *
 * The DOM is fake but the elements are taken from popup.html, so an id change there
 * fells the test instead of slipping past it.
 *
 *   node tools/verify-popup-picker.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const POPUP_HTML = readFileSync(url('../extension/src/ui/popup.html'), 'utf8');
const POPUP_JS = readFileSync(url('../extension/src/ui/popup.js'), 'utf8');

const problems = [];

const A = { id: 11, url: 'https://claude.ai/chat/abc', title: 'Vibly-arkitektur — Claude', active: true };
const B = { id: 22, url: 'https://claude.ai/code/xyz', title: 'vibly — Claude Code', active: false };
const M = { id: 33, url: 'https://open.spotify.com/', title: 'Spotify', audible: true, active: false };

let openTabs = [A, B, M];

// ------------------------------------------------------------ the service worker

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

// ------------------------------------------------------------ the popup's DOM

/**
 * The elements are taken from popup.html rather than enumerated here. If anyone changes one
 * id in the markup the test should fail, not silently draw against an element that isn't there.
 */
const ids = [...POPUP_HTML.matchAll(/\bid="([^"]+)"/g)].map(m => m[1]);

class El {
  constructor(tag = 'div') {
    this.tagName = tag.toUpperCase();
    this.children = [];
    this.dataset = {};
    this.style = { setProperty() {} };
    this._attrs = {};
    this._on = {};
    this.hidden = false;
    this.textContent = '';
    this.className = '';
    this.title = '';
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
  /** The text of the row, assembled from the children — what the user actually reads. */
  get text() {
    if (this.textContent) return this.textContent;
    return this.children.map(c => (c instanceof El ? c.text : '')).join(' ').trim();
  }
}

let byId = new Map(ids.map(id => [id, new El()]));

/*
  A lookup the markup no longer declares is recorded, not answered with null.

  null stops the run at the first miss, inside whichever handler happened to ask, and
  what comes out is a TypeError rather than the id that moved. The throwaway element
  keeps the run going, so one run names every miss. Same rule as in
  verify-options-page.mjs, and the same reason: this seam breaks silently.
*/
let missingIds = [];

function elementById(id) {
  if (byId.has(id)) return byId.get(id);
  missingIds.push(id);
  return new El();
}

/** The test's own reads go through the same guard, for the same reason. */
function pick(id) {
  if (byId.has(id)) return byId.get(id);
  problems.push(`the test reads #${id}, and popup.html no longer declares it`);
  return new El();
}

const document = {
  getElementById: elementById,
  querySelectorAll: () => [],
  createElement: tag => new El(tag),
  createElementNS: (_ns, tag) => new El(tag),
  createTextNode: text => Object.assign(new El('#text'), { textContent: String(text) }),
  addEventListener() {},
};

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
    // The popup's only route to the worker. Goes through the same listener as in production.
    sendMessage: msg => new Promise((resolve, reject) => {
      const timer = setTimeout(() => reject(new Error(`no answer to ${msg.cmd}`)), 4000);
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

/**
 * Opens the popup: a fresh DOM, a fresh context, the real popup.js.
 *
 * A function and not a one-off, because how the picker is drawn depends on how many
 * AI tabs are open — and that is exactly what has to be measured in more than one
 * state. `document` and the chrome stub are shared: both read `byId` as it is now,
 * so a remount is enough to give them a new page.
 */
function mountPopup() {
  byId = new Map(ids.map(id => [id, new El()]));
  missingIds = [];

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
    return null;
  } catch (e) {
    return e;
  }
}

const threw = mountPopup();
if (threw) problems.push(`popup.js threw at load: ${threw.message}`);

await new Promise(r => setTimeout(r, 400));

// ------------------------------------------------------------ what came out

if (missingIds.length) {
  problems.push(`popup.js looks up elements popup.html does not declare: ${[...new Set(missingIds)].join(', ')}`);
}

const section = pick('control-section');
const picker = pick('aiTabs');

if (section.hidden) {
  problems.push('the tab picker is hidden despite two open AI tabs');
}

// One row per AI tab and nothing else. The music tab must not be included, and neither
// must an option that is not a tab: "Follow last used" stood first here until 2026-09-01
// and was removed on report as confusing. It was a mode sitting in a list of things.
if (picker.children.length !== 2) {
  problems.push(`the picker got ${picker.children.length} rows, expected 2 ` +
                `(one per AI tab): ${picker.children.map(c => c.text).join(' | ')}`);
}

const rows = picker.children.map(c => c.text);
if (!rows.some(t => t.includes('Vibly-arkitektur'))) {
  problems.push(`the tab title is not visible in the picker: ${rows.join(' | ')}`);
}
// Chrome appends the service name to the title; it must not appear twice on one row.
if (rows.some(t => (t.match(/Claude Code/g) ?? []).length > 1)) {
  problems.push(`the service name appears twice: ${rows.join(' | ')}`);
}

/*
  EVERY VALUE THE PICKER CAN HOLD IS A TAB IN THE LIST, and this is the assertion that
  replaces "the automatic option is preselected". There is no longer a value that means
  a rule instead of a tab, so the failure to guard against is a selection pointing at
  nothing — an empty-looking dropdown on a screen with two tabs to choose from.

  The picker has been a dropdown since 2026-08-22, not a vertical list of buttons, so the
  choice is read from `select.value` rather than from `aria-pressed` per row.
*/
const values = picker.children.map(c => c.value);
if (!values.includes(picker.value)) {
  problems.push(`the picker's value "${picker.value}" is not one of its rows: ${values.join(' | ')}`);
}

// And it is the tab that actually controls the music, not merely any of them. The worker
// settles that the moment a second tab appears — see `lockOnceThereIsAChoice` — so a
// picker showing a different tab would be reporting a control that is somewhere else.
const controlling = await popupChrome.runtime.sendMessage({ channel: 'vibly/control', cmd: 'ai-tabs' });
if (picker.value !== String(controlling.pinnedTabId ?? controlling.controllingTabId)) {
  problems.push(`the picker shows ${picker.value} but the controlling tab is ` +
                `${controlling.pinnedTabId ?? controlling.controllingTabId}`);
}

// ------------------------------------------------------------ a choice locks

const aiTabId = picker.children.find(c => c.value !== picker.value)?.value;
picker.value = aiTabId;
for (const fn of picker._on?.change ?? []) fn({ target: picker });
await new Promise(r => setTimeout(r, 300));

const after = pick('aiTabs');
if (after.value !== aiTabId) {
  problems.push(`a choice in the picker did not lock the tab (value=${after.value}, expected ${aiTabId})`);
}

// The lock has to reach the worker, not just the dropdown. A picker that remembers its
// own selection and changes nothing is the failure this whole section exists to catch.
const locked = await popupChrome.runtime.sendMessage({ channel: 'vibly/control', cmd: 'ai-tabs' });
if (String(locked.pinnedTabId) !== aiTabId) {
  problems.push(`the choice did not reach the worker: pinnedTabId=${locked.pinnedTabId}, expected ${aiTabId}`);
}

/*
  THERE IS NO WAY BACK, and that is now deliberate rather than missing. Choosing the
  automatic option used to release the lock, because the lock was one of two modes. With
  the mode gone there is nothing to return to: the question "which tab" always has an
  answer, and the only thing that can change it is another answer.
*/

// ------------------------------------------------------------ a single tab

openTabs = [A, M];
stores.session.clear();

const info = await popupChrome.runtime.sendMessage({ channel: 'vibly/control', cmd: 'ai-tabs' });
if (info.tabs.length !== 1) {
  problems.push(`with one AI tab open the worker listed ${info.tabs.length}`);
}

/*
  With one AI tab there is nothing to choose, so the picker must not pretend there is.

  "Follow last used" is an answer to a question that only exists with two tabs open —
  offered alone next to the single tab, it reads as two different modes when both do
  precisely the same thing. The row therefore names the tab and nothing else, and the
  option comes back the moment a second tab appears.

  The popup is remounted rather than nudged: this is how the page looks when it is
  opened with one tab, which is the state being measured.
*/
const soloThrew = mountPopup();
if (soloThrew) problems.push(`popup.js threw with one AI tab: ${soloThrew.message}`);
await new Promise(r => setTimeout(r, 400));

const solo = pick('aiTabs');

if (solo.children.length !== 1) {
  problems.push(`with one AI tab the picker offered ${solo.children.length} options: ` +
                solo.children.map(c => c.text).join(' | '));
}
if (solo.children.some(o => o.value === 'auto')) {
  problems.push('"Follow last used" is offered with only one AI tab open');
}
if (solo.value !== String(A.id)) {
  problems.push(`the single tab is not selected (value=${solo.value}, expected ${A.id})`);
}
// It is not a lock, so it must not be labelled as one — the row answers the question
// in the label above it, which is which tab controls the music.
if (/lock/i.test(solo.children[0]?.text ?? '')) {
  problems.push(`the only tab is offered as a lock: "${solo.children[0].text}"`);
}
if (!(solo.children[0]?.text ?? '').includes('Vibly-arkitektur')) {
  problems.push(`the tab name is not in the row: "${solo.children[0]?.text}"`);
}
// The section stays visible: a control that disappears cannot be told from a broken one.
if (pick('control-section').hidden) {
  problems.push('the picker is hidden with one AI tab open');
}
/*
  AND IT DOES NOT OPEN. One tab is one row, so every click on the dropdown costs the
  reader a menu that offers back the thing already showing. That is the same failure the
  empty state is disabled for — a control that answers a click with nothing — and the
  only difference here is that the nothing wears a tab name.

  Disabled and not hidden, and the row still names the tab: the label above asks which
  tab Viblyy is watching, and with one open there is an answer worth reading. What goes is
  the invitation to change it, because there is nothing to change it to. `--text-3` on a
  disabled select is 5,2:1 light and 6,0:1 dark, so the name stays legible while the
  control reads as inert.

  Reported 2026-09-03.
*/
if (!solo.disabled) {
  problems.push('the picker can be opened with one AI tab, onto a menu holding that same tab');
}

// ------------------------------------------------------------ no AI tab at all

/*
  With no AI tab open the picker stays on the page and says so.

  It used to be hidden, and that made the popup's most important control come and go
  on its own. Someone who opens Viblyy to find out which tab is in charge, and finds no
  row at all, cannot tell "nothing to choose between" from "Viblyy is broken" — the same
  confusion this file was written for, one state further down.

  The row therefore answers the label above it in the one state where the answer is
  nobody, and the dropdown is disabled because there is genuinely nothing to open.
  Nothing is sent to the worker: there is no tab to lock, and no choice to record.
*/
openTabs = [M];
stores.session.clear();

const emptyThrew = mountPopup();
if (emptyThrew) problems.push(`popup.js threw with no AI tab: ${emptyThrew.message}`);
await new Promise(r => setTimeout(r, 400));

const empty = pick('aiTabs');

if (pick('control-section').hidden) {
  problems.push('the picker is hidden when no AI tab is open');
}
if (empty.children.length !== 1) {
  problems.push(`with no AI tab the picker drew ${empty.children.length} rows: ` +
                empty.children.map(c => c.text).join(' | '));
}
if ((empty.children[0]?.text ?? '') !== 'Waiting for an AI tab') {
  problems.push(`the empty picker does not name its state: "${empty.children[0]?.text}"`);
}
// A dropdown that opens onto nothing is a control that answers a click with silence.
if (!empty.disabled) {
  problems.push('the empty picker can be opened, and there is nothing in it to choose');
}
/*
  The empty state used to be measured twice: once in the row inside the dropdown, and
  once in a help line under it that had to differ from the single-tab line. The help line
  went on 2026-09-02 — see "NOTHING IS WRITTEN UNDER THE PICKER" in popup.js — so the row
  above carries the state on its own, and it is the only place the distinction now lives.
  `tools/verify-ui-copy.mjs` holds the absence.
*/

// With tabs open again the picker has to be live. What this measures is the draw, not
// a leftover flag: the popup is remounted, so the select is new. The lifting itself is
// written on every draw rather than only where the flag is raised — nothing redraws the
// picker out of the empty state without a click today, but a `true` that is never
// cleared is a trap laid for the first thing that does.
openTabs = [A, B, M];
stores.session.clear();

const backThrew = mountPopup();
if (backThrew) problems.push(`popup.js threw when the tabs came back: ${backThrew.message}`);
await new Promise(r => setTimeout(r, 400));

if (pick('aiTabs').disabled) {
  problems.push('the picker is disabled although AI tabs are open');
}

// `viblyTabs()` is the debugging path the README points to, and at the same time the only
// thing that tells this version from an older one in the console. If it disappears there
// is no way to answer "am I even running the new code?".
if (typeof globalThis.viblyTabs !== 'function') {
  problems.push('viblyTabs() is missing from the worker — the debugging path in the README does not work');
} else if (!Array.isArray((await globalThis.viblyTabs())?.tabs)) {
  problems.push('viblyTabs() did not answer with a tab list');
}

const status = await popupChrome.runtime.sendMessage({ channel: 'vibly/control', cmd: 'status' });
if (!Array.isArray(status?.aiTabs?.tabs)) {
  problems.push('viblyStatus().aiTabs is missing — the debugging path in the README does not work');
}

// ------------------------------------------------------------ outcome

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — the popup draws the tab picker, and a choice locks');
process.exit(0);
