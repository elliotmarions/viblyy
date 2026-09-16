/**
 * Checks what the popup says while Viblyy is holding a duck.
 *
 * Viblyy ducks when an answer has LANDED, not while it is being written. The sub-line
 * said `${label} is writing.` in exactly that state — the opposite of what had
 * happened — and it named the tab that happens to be driving rather than the one that
 * finished. Those are two faults in one sentence, and the second outlives the first:
 * switch AI tab while the music is down and the line credits the wrong service.
 *
 * Nothing in the session state remembered the cause. `duckedTabs` holds music tab ids
 * and says nothing about who ended the turn, so the popup had to guess from
 * `controllingTabId`.
 *
 * The test drives the real service worker through a real tier 2 turn and reads the
 * real sub-line out of the real popup, mounted over a DOM built from popup.html. The
 * harness is the one from verify-popup-picker.mjs, for the reason it exists there: a
 * status line asserted against a stub is a sentence agreeing with itself.
 *
 *   node tools/verify-duck-attribution.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const POPUP_HTML = readFileSync(url('../extension/src/ui/popup.html'), 'utf8');
const POPUP_JS = readFileSync(url('../extension/src/ui/popup.js'), 'utf8');

const problems = [];
const wait = ms => new Promise(r => setTimeout(r, ms));

// Two tier 2 services, because the fault only shows when they differ: one finishes the
// turn, the other is left driving.
// Cowork is the focused tab to begin with, so it is the one the detector adopts and
// rule 5 lets its turn through. Copilot takes the controls afterwards — which is the
// whole point of the second assertion.
const COWORK = { id: 11, url: 'https://claude.ai/cowork/cse_x', title: 'Test — Claude', active: true };
const COPILOT = { id: 22, url: 'https://copilot.microsoft.com/chats/y', title: 'Copilot', active: false };
const MUSIC = { id: 33, url: 'https://open.spotify.com/', title: 'Spotify', audible: true, active: false };

const openTabs = [COWORK, COPILOT, MUSIC];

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
    // `affected: 1` is what makes this a real duck. duck() only records a tab it
    // actually lowered, so a stub answering 0 leaves duckedTabs empty, `holding` false,
    // and the popup never reaches the state under test at all.
    sendMessage: async tabId => ({ ok: true, affected: tabId === MUSIC.id ? 1 : 0, elements: [] }),
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  if (!String(u).startsWith('file:')) throw new Error('network disabled in the test');
  return { ok: true, json: async () => readJson(u) };
};

await import('../extension/src/background/index.js');
await wait(300);

/** One message in, through the same listener production uses. */
function toWorker(msg, sender = { id: 'vibly-test', url: chrome.runtime.getURL('src/ui/popup.html') }) {
  return new Promise(resolve => {
    let answered = false;
    const done = v => { if (!answered) { answered = true; resolve(v); } };
    for (const l of messageListeners) l(msg, sender, done);
    // The tier 2 channels answer nothing, by design. Don't hang on them.
    setTimeout(() => done(undefined), 250);
  });
}

const fromTab = tab => ({ tab: { id: tab.id, url: tab.url } });

// ------------------------------------------------------------ the popup's DOM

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
  get text() {
    if (this.textContent) return this.textContent;
    return this.children.map(c => (c instanceof El ? c.text : '')).join(' ').trim();
  }
}

let byId = new Map(ids.map(id => [id, new El()]));

function elementById(id) { return byId.get(id) ?? new El(); }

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

async function mountPopup() {
  byId = new Map(ids.map(id => [id, new El()]));
  const context = {
    console: { log() {}, warn() {}, error() {} },
    document,
    chrome: popupChrome,
    fetch: globalThis.fetch,
    requestAnimationFrame: fn => setTimeout(fn, 0),
    setTimeout, clearTimeout, Promise, JSON, Math, Number, String, Object, Set, Map,
    Array, Date, RegExp, Error, isNaN, parseInt, parseFloat,
  };
  context.window = context;
  vm.createContext(context);
  try {
    vm.runInContext(POPUP_JS, context);
  } catch (e) {
    problems.push(`popup.js threw at load: ${e.message}`);
  }
  await wait(500);
  return { line: pick('status-line').text, sub: pick('status-sub').text };
}

// ============================================================ a tier 2 turn

// The turn has to start before it can end: noteDomIdle returns without acting when the
// tab has no pending turn, which is what keeps a page load from ducking by itself.
await toWorker({ channel: 'vibly/ai-generating', signal: 'dom-stopbutton' }, fromTab(COWORK));
await wait(400);
await toWorker({ channel: 'vibly/ai-idle', signal: 'dom-stopbutton' }, fromTab(COWORK));
await wait(400);

const session = (await toWorker({ channel: 'vibly/control', cmd: 'status' }))?.session ?? {};
if (!(session.duckedTabs ?? []).length) {
  problems.push('the turn ended and nothing was ducked — the test never reached the state it measures');
}

// Copilot takes over the controls while the music is still down. Nothing about the
// finished Cowork turn changed.
await toWorker({ channel: 'vibly/control', cmd: 'pin-ai-tab', tabId: COPILOT.id });
await wait(200);

const held = await mountPopup();

if (/is writing/i.test(held.sub)) {
  problems.push(
    `while a duck is held the sub-line says "${held.sub}" — in this state the answer is ` +
    'finished, and the music is down only because it finished');
}

/*
  THE LINE NAMES NOBODY, since 2026-09-16 — and that is this fault's answer rather than a
  retreat from it.

  It used to have to name the CAUSE, Cowork, the turn that ended and took the music down,
  because it was naming somebody and the somebody it picked was whichever tab happened to
  be driving by the time you opened the popup. The card names no service at all now, so
  the wrong name cannot be printed: the assertion that Copilot must not appear is the half
  that survives, and it survives for both of them.

  What is still measured below is the other half of the original fault — that the sentence
  follows the phase of the turn that ducked the music, and is not a claim about a turn that
  has barely begun. tools/verify-status-names.mjs holds the absence in every other state.
*/
if (/cowork|copilot/i.test(held.sub)) {
  problems.push(
    `while a duck is held the sub-line says "${held.sub}" — the card names no service, ` +
    'and naming one is how it came to credit the wrong one');
}

// ============================================================ the same duck, other mode

// The assertion above is right for `on-response-end` and was applied to both modes.
// Under `on-response-start` the duck follows the answer STARTING, so the model is still
// writing while the music is down — and "finished writing" was then a claim about a turn
// that had barely begun. Measured on the reporting machine 2026-09-01: gemini spends up
// to fifteen seconds writing after the duck lands.
//
// The mode is read where the line is drawn, so switching it under a held duck exercises
// exactly the branch that was wrong. The held state is the previous turn's on purpose:
// what is under test is the rendering, not a second route into the duck.
await toWorker({ channel: 'vibly/control', cmd: 'settings', patch: { duckAt: 'on-response-start' } });
await wait(200);

const atStart = await mountPopup();

if (/finished writing/i.test(atStart.sub)) {
  problems.push(
    `under on-response-start the sub-line says "${atStart.sub}" — the duck follows the ` +
    'answer starting, so the answer is being written right now, not over');
}

// The wording moved with the names — "Cowork is writing the answer." became "The answer
// is being written." — but the claim it has to make is the one it always had to make.
if (!/being written/i.test(atStart.sub)) {
  problems.push(
    `under on-response-start the sub-line says "${atStart.sub}" — it has to name the ` +
    'phase, which is the answer arriving');
}

if (/cowork|copilot/i.test(atStart.sub)) {
  problems.push(`the mode changed and a service name came back: "${atStart.sub}"`);
}

await toWorker({ channel: 'vibly/control', cmd: 'settings', patch: { duckAt: 'on-response-end' } });
await wait(200);

// ============================================================ and back up

await toWorker({ channel: 'vibly/control', cmd: 'restore' });
await wait(300);

const after = (await toWorker({ channel: 'vibly/control', cmd: 'status' }))?.session ?? {};
if (after.duckedBy != null) {
  problems.push(
    `duckedBy survived the restore as ${JSON.stringify(after.duckedBy)} — it is written ` +
    'with duckedTabs and has to be cleared with them, or the popup can name a turn that ' +
    'is long over');
}

// ============================================================ the music is up

/*
  The other half of the turn, and until 2026-09-01 the readout said "<music> is playing"
  through all of it. Under `on-response-start` that half is where the answer containers
  earn their keep: the music deliberately stays up while the model thinks, searches and
  runs tools. Reported the same day — the box says the same thing before you send, while
  the model works and while the answer streams, so waiting on purpose cannot be told
  apart from Viblyy having missed the turn.

  Idle and working are the two states the popup can reach without a duck, and the
  distinction between them is the whole of the report.
*/
await toWorker({ channel: 'vibly/control', cmd: 'pin-ai-tab', tabId: COWORK.id });
await wait(200);

const idle = await mountPopup();
if (!/waiting/i.test(idle.sub)) {
  problems.push(`with no turn in flight the sub-line says "${idle.sub}" — nothing is happening, and the line has to say so`);
}

await toWorker({ channel: 'vibly/ai-generating', signal: 'dom-stopbutton' }, fromTab(COWORK));
await wait(400);

const working = await mountPopup();
if (!/working/i.test(working.sub)) {
  problems.push(
    `while the turn is in flight the sub-line says "${working.sub}" — the model is working ` +
    'and the music is up on purpose, which is exactly the state that read as a fault');
}

if (working.sub === idle.sub) {
  problems.push('the sub-line is the same before the turn and during it — the phase is not being read');
}

await toWorker({ channel: 'vibly/ai-idle', signal: 'dom-stopbutton' }, fromTab(COWORK));
await wait(300);

// ============================================================ who ended the turn, when
// the tab has no history yet

/*
  THE FIRST EVENT IN A TAB MUST STILL NAME THE SERVICE. Reported 2026-09-09 as "sometimes
  it says unknown instead of Cowork", and sometimes is the tell: the id was read out of
  the tab's stored state, which is written by the ANSWER. Nothing had answered yet on the
  first send or the first stop in a tab, so the fallback ran and 'unknown' went out as if
  it were a provider id.

  It is not cosmetic. The same id is the popup's sub-line, the event log's host, and the
  key `seen()` writes per service — so a run of firsts invents a service called unknown in
  the support report, which is the one document a stranger reads to answer "does Viblyy
  work on Cowork".

  The id is not missing at the seam. Both message handlers already resolve the provider
  from the tab's URL and then pass only the tab id on. This asserts they hand over what
  they already know.
*/

await toWorker({ channel: 'vibly/control', cmd: 'restore' });
await wait(300);

// A tab id nothing in this run has touched, so its stored state is genuinely empty.
const FRESH = { id: 44, url: 'https://claude.ai/cowork/cse_fresh', title: 'Cowork', active: true };
openTabs.push(FRESH);
await toWorker({ channel: 'vibly/control', cmd: 'pin-ai-tab', tabId: FRESH.id });
await wait(200);

await toWorker({ channel: 'vibly/ai-stopped', signal: 'dom-stopbutton' }, fromTab(FRESH));
await wait(400);

const firstStop = (await toWorker({ channel: 'vibly/control', cmd: 'status' }))?.session ?? {};
if (firstStop.duckedBy === 'unknown') {
  problems.push(
    'a stop pressed before anything had answered in the tab was attributed to "unknown" — ' +
    'the handler resolved the provider from the URL and then threw it away');
} else if (firstStop.duckedBy != null && firstStop.duckedBy !== 'cowork') {
  problems.push(`the stop was attributed to ${JSON.stringify(firstStop.duckedBy)}, not cowork`);
}

/*
  And the commoner half of the same fault: the FIRST SEND in a tab. It runs before any
  answer has written the tab's state, so it took the same fallback — and `seen()` keys the
  per-service sighting map by whatever id it is handed. A run of firsts therefore wrote a
  service called `unknown` into storage that no registry entry will ever match again.

  Read out of the storage stub rather than out of the support report on purpose: the
  report's `detection` list walks the REGISTRY's domains, so a key no provider owns is
  invisible there. The stats map is where the damage actually lands, so that is what is
  asserted.
*/

// A SECOND untouched tab, and the reason is a trap this test fell into first: the abort
// above WRITES the tab's state as it attributes, so a send into that same tab would find
// a stored id and never reach the fallback. Asserted against the unfixed code it passed —
// a test agreeing with itself. The send has to arrive somewhere nothing has touched.
const FRESH_SEND = { id: 55, url: 'https://claude.ai/cowork/cse_send', title: 'Cowork', active: true };
openTabs.push(FRESH_SEND);
await toWorker({ channel: 'vibly/control', cmd: 'pin-ai-tab', tabId: FRESH_SEND.id });
await wait(200);

await toWorker({ channel: 'vibly/ai-sent', signal: 'enter' }, fromTab(FRESH_SEND));
await wait(400);

const statsSeen = (stores.local.get('vibly/stats') ?? {}).seen ?? {};
if (Object.keys(statsSeen).includes('unknown')) {
  problems.push(
    'the first send in a tab recorded a service called "unknown" in the sighting map — ' +
    `seen() was handed the fallback instead of the id the handler had resolved: ${JSON.stringify(statsSeen)}`);
}
if (!Object.keys(statsSeen).includes('cowork')) {
  problems.push(`the send was never credited to cowork at all: ${JSON.stringify(statsSeen)}`);
}

// ------------------------------------------------------------ report

if (problems.length) {
  console.error('verify-duck-attribution: FAIL');
  for (const p of problems) console.error(`  - ${p}`);
  process.exit(1);
}

console.log('verify-duck-attribution: ok');
