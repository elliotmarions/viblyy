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
function run({
  diagnostics = [],
  hasWebRequest = true,
  granted = [],
  // What ships in the manifest. Defaults to everything granted, but the two are not
  // the same thing — a permission the person granted from this page can be taken
  // back, and one in the manifest cannot. The page draws them differently, so the
  // test has to be able to tell them apart.
  manifest = granted,
  desktop = { available: false },
}) {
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
      getManifest: () => ({ host_permissions: manifest }),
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

const CATALOG_GRANTED = ['*://open.spotify.com/*', '*://claude.ai/*', '*://chatgpt.com/*'];

const quiet = run({
  // A domain typed into the field, granted, and in no catalogue — the case the
  // "Added by you" group exists for.
  granted: [...CATALOG_GRANTED, '*://radio.example.com/*'],
  manifest: CATALOG_GRANTED,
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

/*
  A closed drawer still has to report, and what it reports is what Flow knows about —
  thirteen catalogue services plus anything added by hand. Not the number of granted
  origins: those were the same thirteen, so the line looked right while measuring
  something else, and it would have gone wrong the first time a service shipped
  ungranted.
*/
const servicesState = pick(quiet, 'services-state');
if (!servicesState.textContent.startsWith('14 ')) {
  problems.push(`the Services summary says "${servicesState.textContent}" for 13 catalogue services and 1 added by hand`);
}

/*
  The list is pills, and the three shapes have to stay apart.

  A service Flow already reaches is a plain pill and nothing else: the manifest grants
  all thirteen, so anything more on it would be thirteen repetitions of the same word —
  which is what the row list before it was. A service that still needs permission is
  the only pressable one, so it is a BUTTON. And a service the registry cannot detect
  says so in words: allowing it would succeed and change nothing.
*/
const textOf = node =>
  typeof node === 'string' ? node : node.textContent || node.children.map(textOf).join(' ');

const isButton = node => node.tagName === 'BUTTON';
const pillFor = (id, host) => pick(quiet, id).children.find(el => el._attrs?.title === host || el.title === host);

const builtIn = pillFor('ai', 'claude.ai');
// A music service is the honest optional case here: every AI service the registry does
// not know is drawn as "not supported yet" instead, which is the third shape.
const optional = pillFor('music', 'listen.tidal.com');
const unknown = pillFor('ai', 'gemini.google.com');

if (!builtIn) {
  problems.push(`no pill for claude.ai among ${pick(quiet, 'ai').children.length} AI pills`);
} else {
  if (isButton(builtIn)) problems.push('a permission that is already given was drawn as a button');
  if (builtIn.children.some(isButton)) {
    problems.push('a manifest permission offers a cross that permissions.remove() cannot honour');
  }
  if (textOf(builtIn).trim() !== 'Claude') {
    problems.push(`the built-in pill says more than the service's name: "${textOf(builtIn)}"`);
  }
}

if (!optional) {
  problems.push('no pill for listen.tidal.com');
} else {
  if (!isButton(optional)) problems.push(`an optional service was not pressable: "${textOf(optional)}"`);
  // The plus is decorative — the button's own name carries the service and the host,
  // or the pill is announced twice.
  const glyph = optional.children.find(c => c.tagName === 'SVG');
  if (glyph && glyph.getAttribute('aria-hidden') !== 'true') {
    problems.push('the plus inside an offered service is not hidden from screen readers');
  }
  const label = optional.getAttribute('aria-label') ?? '';
  if (!label.includes('Tidal') || !label.includes('listen.tidal.com')) {
    problems.push(`an offered service is announced as "${label}", without its name and host`);
  }
}

if (unknown && !textOf(unknown).toLowerCase().includes('not supported yet')) {
  problems.push(`an undetectable service does not say so: "${textOf(unknown)}"`);
}
if (unknown && isButton(unknown)) {
  problems.push('a service the registry cannot detect offers an enable that would do nothing');
}

/*
  And what was typed in by hand is shown, with the cross the manifest's services cannot
  have — otherwise a domain someone added looks as though it vanished, and there is no
  way back out of it from the only page that can grant it.
*/
const customGroup = pick(quiet, 'custom-group');
const customPills = pick(quiet, 'granted').children;
if (customGroup.hidden) problems.push('the group for hand-added domains stayed hidden with one in it');
if (customPills.length !== 1) {
  problems.push(`expected 1 hand-added domain, drew ${customPills.length}`);
} else {
  if (!textOf(customPills[0]).includes('radio.example.com')) {
    problems.push(`the hand-added pill reads "${textOf(customPills[0])}"`);
  }
  if (!customPills[0].children.some(isButton)) {
    problems.push('a permission granted from this page cannot be removed from it');
  }
}

// Nothing added by hand, nothing to show: an empty heading reads as something lost.
const bare = run({ granted: CATALOG_GRANTED });
await settle();
if (!pick(bare, 'custom-group').hidden) {
  problems.push('the group for hand-added domains was shown with nothing in it');
}
if (bare.threw) problems.push(`options.js threw with no hand-added domains: ${bare.threw.message}`);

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
