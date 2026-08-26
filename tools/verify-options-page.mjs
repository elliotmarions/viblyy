/**
 * Runs the real options.js against a DOM built from the real options.html.
 *
 * The seam this covers has broken twice, and both times silently. options.js reaches
 * for about twenty elements by id; the markup declares them. Nothing checks that the
 * two lists still agree, so a renamed id gives `null.textContent` — one throw, in one
 * handler, in a page nobody had a test for. During the 2026-08-24 redesign
 * `theme-help` was deleted from the markup while `applyTheme` was still writing to
 * it, and only reading the diff caught it.
 *
 * So the elements here are taken from options.html rather than listed, and a lookup
 * that misses is recorded rather than thrown — one run then reports every miss
 * instead of the first.
 *
 * The second half is the drawer rule from the same redesign: a quiet state may be
 * folded away, a state the person came here to find may not. That is a claim about
 * behaviour, so it is measured in both directions — nothing to report stays shut,
 * something to report opens itself.
 *
 *   node tools/verify-options-page.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';
import { LOOPBACK_ORIGIN } from '../extension/src/background/desktop-link.js';

const url = p => new URL(p, import.meta.url);
const HTML = readFileSync(url('../extension/src/ui/options.html'), 'utf8');
const JS = readFileSync(url('../extension/src/ui/options.js'), 'utf8');
const WORKER = readFileSync(url('../extension/src/background/index.js'), 'utf8')
  + readFileSync(url('../extension/src/background/ai-detector.js'), 'utf8');

const problems = [];

// ------------------------------------------------------------ the module boundary

/*
  options.js is an ES module and the scenarios below need it run more than once, which
  an import cannot do — a module is instantiated once per process. It is therefore run
  through `vm`, with the one import replaced by the value the real module exports.

  The replacement is the risk, so it is checked rather than assumed: if the import line
  changes shape, this fails instead of injecting something that no longer matches.
*/
const IMPORT = "import { LOOPBACK_ORIGIN } from '../background/desktop-link.js';";
if (!JS.includes(IMPORT)) {
  problems.push('the import line in options.js has changed — this test injects the wrong thing');
}
const SOURCE = JS.replace(IMPORT, `const LOOPBACK_ORIGIN = ${JSON.stringify(LOOPBACK_ORIGIN)};`);

/*
  The status payload below is a stub, and a stub can drift from what the worker really
  answers without anyone noticing. These two keys carry the whole drawer rule, so their
  presence in the worker is checked here — cheaply, but at least once.
*/
for (const key of ['hasWebRequest', 'diagnostics']) {
  if (!WORKER.includes(key)) {
    problems.push(`neither index.js nor ai-detector.js mentions ${key} — the stub below is out of date`);
  }
}

// ------------------------------------------------------------ the page's DOM

const declaredIds = new Set([...HTML.matchAll(/\bid="([^"]+)"/g)].map(m => m[1]));

/* The three theme buttons are read out of the markup for the same reason as the ids. */
const themeBlock = HTML.match(/id="theme"[\s\S]*?<\/div>/)?.[0] ?? '';
const themeValues = [...themeBlock.matchAll(/data-value="([^"]+)"/g)].map(m => m[1]);
if (themeValues.length < 2) problems.push('found no theme buttons in options.html');

class El {
  constructor(tag = 'div') {
    this.tagName = tag.toUpperCase();
    this.children = [];
    this.dataset = {};
    this._attrs = {};
    this._classes = new Set();
    this.hidden = false;
    this.open = false;
    this.textContent = '';
    this.value = '';
    this.checked = false;
    this.classList = {
      add: c => this._classes.add(c),
      remove: c => this._classes.delete(c),
      contains: c => this._classes.has(c),
      toggle: (c, on) => (on ?? !this._classes.has(c)) ? this._classes.add(c) : this._classes.delete(c),
    };
  }
  get className() { return [...this._classes].join(' '); }
  set className(v) { this._classes = new Set(String(v).split(/\s+/).filter(Boolean)); }
  append(...nodes) { this.children.push(...nodes); }
  replaceChildren(...nodes) { this.children = nodes; }
  setAttribute(k, v) { this._attrs[k] = String(v); }
  getAttribute(k) { return this._attrs[k] ?? null; }
  addEventListener() {}
  closest() { return null; }
  querySelectorAll() { return []; }
}

/**
 * One scenario: a fresh DOM, a stubbed chrome.*, and the real options.js run against
 * both. Returns the elements so the assertions can read what was drawn.
 */
function run({ diagnostics = [], hasWebRequest = true, granted = [], desktop = { available: false } }) {
  const byId = new Map([...declaredIds].map(id => [id, new El()]));
  const missing = [];
  const themeButtons = themeValues.map(v => Object.assign(new El('button'), { dataset: { value: v } }));

  const document = {
    // A miss is recorded and then answered with a throwaway element. Returning null
    // here would stop the run at the first one, and the point is to see them all.
    getElementById(id) {
      if (byId.has(id)) return byId.get(id);
      missing.push(id);
      return new El();
    },
    querySelectorAll(selector) {
      const id = selector.match(/^#([\w-]+)/)?.[1];
      if (id && !declaredIds.has(id)) missing.push(`${id} (via "${selector}")`);
      return selector === '#theme button' ? themeButtons : [];
    },
    documentElement: Object.assign(new El('html'), { dataset: {} }),
    activeElement: null,
    createElement: tag => new El(tag),
    createElementNS: (_ns, tag) => new El(tag),
    addEventListener() {},
    visibilityState: 'visible',
  };

  const status = {
    settings: { theme: 'system', resumeMode: 'respect-manual' },
    detection: {
      hasWebRequest,
      providers: [
        { id: 'claude', label: 'Claude', signal: 'network' },
        { id: 'chatgpt', label: 'ChatGPT', signal: 'network' },
      ],
    },
    session: { diagnostics },
  };

  const chrome = {
    runtime: {
      getManifest: () => ({ host_permissions: granted }),
      sendMessage: async msg => {
        if (msg.cmd === 'status') return status;
        if (msg.cmd === 'registry-info') return { version: 14, source: 'bundled', url: '' };
        if (msg.cmd === 'desktop-info') return desktop;
        return {};
      },
    },
    permissions: {
      getAll: async () => ({ origins: granted }),
      contains: async () => hasWebRequest,
      request: async () => true,
      remove: async () => true,
    },
  };

  const context = {
    console: { log() {}, warn() {}, error() {} },
    document, chrome,
    setTimeout, clearTimeout, setInterval: () => 0, clearInterval,
    Promise, JSON, Math, Number, String, Object, Set, Map, Array, Date, URL, Error, RegExp, Boolean,
  };
  context.window = context;
  vm.createContext(context);

  let threw = null;
  try {
    vm.runInContext(SOURCE, context);
  } catch (e) {
    threw = e;
  }

  return { byId, missing, themeButtons, threw, document };
}

const settle = () => new Promise(r => setTimeout(r, 150));

/*
  Reading an element the markup no longer declares must give the seam report above, not
  a TypeError three lines later. The dummy keeps the run going so every check still
  reports.
*/
function pick(scenario, id) {
  const el = scenario.byId.get(id);
  if (el) return el;
  problems.push(`the test reads #${id}, and options.html no longer declares it`);
  return new El();
}

// ------------------------------------------------- 1: the quiet page stays folded

const quiet = run({
  granted: ['*://open.spotify.com/*', '*://claude.ai/*', '*://chatgpt.com/*'],
});
await settle();

if (quiet.threw) problems.push(`options.js threw at load: ${quiet.threw.message}`);

/*
  The seam. Every id the page reaches for has to be in the markup — this is the check
  that would have caught `theme-help` surviving in the code after it left the page.
*/
if (quiet.missing.length) {
  problems.push(`options.js looks up elements options.html does not declare: ${[...new Set(quiet.missing)].join(', ')}`);
}

const advancedState = pick(quiet, 'advanced-state');
const advanced = pick(quiet, 'advanced');

if (advanced.open) problems.push('the Advanced drawer opened itself with nothing to report');
if (advancedState.classList.contains('warn')) problems.push('a quiet page marked Advanced as a warning');
if (!/nothing to report/i.test(advancedState.textContent)) {
  problems.push(`a quiet page says "${advancedState.textContent}" on the Advanced summary`);
}

// A closed drawer still has to report the count, or folding it away hides the state.
const servicesState = pick(quiet, 'services-state');
if (!servicesState.textContent.startsWith('3 ')) {
  problems.push(`the Services summary says "${servicesState.textContent}" for three granted origins`);
}

/*
  A service that ships in the manifest cannot be enabled from here — the permission is
  already given — so its row carries the word and no button.

  Worth its own check since the badge around the word was removed: the word is now the
  whole of what that row shows, and an empty span next to a service name looks like a
  rendering fault rather than a state. The check mark beside it must stay decorative, or
  the row is announced twice to anyone listening.
*/
const textOf = node =>
  typeof node === 'string' ? node : node.textContent || node.children.map(textOf).join(' ');

const aiRows = pick(quiet, 'ai').children;
const builtIn = aiRows.find(li => textOf(li).includes('claude.ai'));
// A music service is the honest optional case here: every AI service the registry does
// not know is drawn as "not supported yet" instead, which is the third shape.
const optional = pick(quiet, 'music').children.find(li => textOf(li).includes('listen.tidal.com'));
const unknown = aiRows.find(li => textOf(li).includes('gemini.google.com'));

if (!builtIn) {
  problems.push(`no row for claude.ai among ${aiRows.length} AI rows`);
} else {
  if (!textOf(builtIn).includes('Included')) {
    problems.push(`the built-in row does not say it is included: "${textOf(builtIn)}"`);
  }
  if (builtIn.children.some(c => c.tagName === 'BUTTON')) {
    problems.push('the built-in row offers a button for a permission that is already given');
  }
  const mark = builtIn.children.flatMap(c => c.children ?? []).find(c => c.tagName === 'SVG');
  if (mark && mark.getAttribute('aria-hidden') !== 'true') {
    problems.push('the check beside "Included" is not hidden from screen readers, so the row reads twice');
  }
}

// The other two shapes have to stay distinguishable: an optional service is a button, and
// one the registry cannot detect says so rather than offering an enable that does nothing.
if (optional && !optional.children.some(c => c.tagName === 'BUTTON')) {
  problems.push(`an optional service drew no button: "${textOf(optional)}"`);
}
if (unknown && !textOf(unknown).includes('Not supported yet')) {
  problems.push(`an undetectable service does not say so: "${textOf(unknown)}"`);
}

// The theme buttons are pressed from the setting, not from a click.
const pressed = quiet.themeButtons.filter(b => b.getAttribute('aria-pressed') === 'true');
if (pressed.length !== 1 || pressed[0].dataset.value !== 'system') {
  problems.push(`theme "system" left ${pressed.length} button(s) pressed: ${pressed.map(b => b.dataset.value).join(', ')}`);
}

// The stamp on <html> is what the CSS reads. "system" must stamp nothing at all.
if ('theme' in quiet.document.documentElement.dataset) {
  problems.push('theme "system" stamped data-theme on the page, which is what the system already owns');
}

// ------------------------------------------------- 2: something to report opens itself

const loud = run({
  hasWebRequest: false,
  granted: ['*://open.spotify.com/*'],
  diagnostics: [
    { origin: 'https://music.example.com', reason: 'ducking-unsupported' },
    { origin: 'https://open.spotify.com', reason: 'player-restored-volume-late', afterMs: 4200 },
  ],
});
await settle();

if (loud.threw) problems.push(`options.js threw with diagnostics present: ${loud.threw.message}`);

const loudState = pick(loud, 'advanced-state');
if (!pick(loud, 'advanced').open) {
  problems.push('the Advanced drawer stayed shut with three things to report');
}
if (!loudState.classList.contains('warn')) problems.push('the Advanced summary was not marked as a warning');
if (!loudState.textContent.startsWith('3 ')) {
  problems.push(`three things to report gave the summary "${loudState.textContent}"`);
}

/*
  The rows that are the problem have to be told apart from the rows that merely report
  which signal is carrying — otherwise the drawer opens on six identical lines. Two
  anomalies plus the missing permission is three; the two provider rows are not marked.
*/
const rows = pick(loud, 'diagnostics').children;
const marked = rows.filter(li => li.children.some(c => c.classList?.contains('warn')));
if (rows.length !== 5) problems.push(`expected 5 diagnostics rows, drew ${rows.length}`);
if (marked.length !== 3) problems.push(`expected 3 marked rows among the diagnostics, found ${marked.length}`);

/*
  And the mark is never the only carrier: each marked row has to read as a problem in
  words too, for anyone who cannot see the colour.
*/
for (const li of marked) {
  const text = li.children.map(c => c.textContent).join(' ');
  if (!/missing|wins|released|blocked|reset/i.test(text)) {
    problems.push(`a marked row says nothing about the problem in words: "${text.trim()}"`);
  }
}

// ------------------------------------------------------------ outcome

if (problems.length) {
  console.error(`FAIL (${problems.length}):`);
  for (const p of problems) console.error(`  ${p}`);
  process.exit(1);
}

console.log('OK — the page and its markup agree, and only a loud state opens the drawer');
