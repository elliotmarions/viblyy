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
 * The second half is the support report, and it is here rather than in its own file
 * because it is built in options.js: `buildReport` lays out what the worker allowed to
 * leave, and the worker's half is measured in verify-support-info.mjs.
 *
 * What is measured is the promise printed next to the button — plain text, domains, no
 * titles, no addresses. The payload the stub answers with therefore carries poison: a
 * tab title, a full URL with a path and a query. Neither may appear in what lands in
 * the clipboard. That is a claim the page can break on its own, by reading a field it
 * was not meant to read, and it would break silently — the blob still looks fine to
 * whoever pastes it.
 *
 *   node tools/verify-options-page.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const url = p => new URL(p, import.meta.url);
const HTML = readFileSync(url('../extension/src/ui/options.html'), 'utf8');
const JS = readFileSync(url('../extension/src/ui/options.js'), 'utf8');
const WORKER = readFileSync(url('../extension/src/background/index.js'), 'utf8')
  + readFileSync(url('../extension/src/background/ai-detector.js'), 'utf8');

const problems = [];

// ------------------------------------------------------------ the module boundary

/*
  options.js is run more than once by the scenarios below, which an import cannot do —
  a module is instantiated once per process. It is therefore run through `vm`.

  It has no imports of its own since the desktop link went, so the source goes in as it
  stands. The check is what notices if one comes back: `vm` would throw on a bare
  `import` in a plain script, and this says why instead of leaving a stack trace.
*/
if (/^s*imports/m.test(JS)) {
  problems.push('options.js has gained an import — vm cannot run it as a plain script');
}
const SOURCE = JS;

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
    this._on = {};
    this._classes = new Set();
    this.hidden = false;
    this.open = false;
    this.textContent = '';
    this.value = '';
    this.checked = false;
    // The slider under Music writes how far it is filled as a custom property.
    this.max = '60';
    this.min = '1';
    this.style = { setProperty() {} };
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
  // Captured rather than dropped: the copy button is only measurable by pressing it.
  addEventListener(type, fn) { (this._on[type] ??= []).push(fn); }
  click(ev = {}) {
    for (const fn of this._on.click ?? []) fn({ currentTarget: this, target: this, ...ev });
  }
  closest() { return null; }
  querySelectorAll() { return []; }
  focus() { this.focused = true; }
  scrollIntoView() { this.scrolled = true; }
}

/*
  The Viblyy Desktop elements start as the markup has them. `hidden` is the row's state
  off Windows and the actions' state with nothing to fix, and a stub that started them all
  shown could not tell "left hidden" from "never touched".
*/
const hiddenInMarkup = new Set(
  [...HTML.matchAll(/<[^>]*\bid="(desktop[^"]*)"[^>]*>/g)].filter(m => /\shidden[\s>]/.test(m[0])).map(m => m[1]),
);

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
  // Overrides merged into the support payload, for the scenarios that turn on one field.
  support: overrides = {},
  // Viblyy Desktop: the OS Chrome reports, the worker's answer to `desktop-status`, and
  // the address's hash — `#desktop` when the popup's suggestion opened the page.
  os = 'linux',
  desktop = { allowed: false },
  hash = '',
}) {
  const byId = new Map([...declaredIds].map(id => [id, Object.assign(new El(), { hidden: hiddenInMarkup.has(id) })]));
  const local = new Map();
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

  /*
    The poison is in here on purpose. `title` and `url` are fields the worker's
    `supportInfo()` does not send — but a page that reached for them would be reading
    something it should never have, and the only way to notice is to offer them and
    check that nothing comes out the other end.
  */
  const support = {
    version: '0.1.0',
    registry: { active: 17, bundled: 15, lastCheckedAt: Date.now() - 3 * 3600000 },
    enabled: true,
    music: [{ label: 'Spotify', host: 'open.spotify.com', controllable: true,
              title: 'SECRET PLAYLIST NAME', url: 'https://open.spotify.com/playlist/abc?si=42' }],
    aiTabs: ['Claude'],
    ducks: { today: 2, total: 41, lastAt: Date.now() - 8 * 60000 },
    detection: [
      { host: 'claude.ai', label: 'Claude', lastSeen: Date.now() - 60000 },
      { host: 'chatgpt.com', label: 'ChatGPT', lastSeen: null },
    ],
    granted: ['claude.ai', 'open.spotify.com'],
    events: [
      { t: Date.now() - 900000, code: 'music-tab-lost', detail: 'tab closed' },
      { t: Date.now() - 60000, code: 'duck', detail: 'claude.ai' },
    ],
    title: 'SECRET TAB TITLE',
    url: 'https://claude.ai/chat/9f3?ref=SECRET',
    ...overrides,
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
      getManifest: () => ({ host_permissions: manifest, version: '0.1.0' }),
      sendMessage: async msg => {
        if (msg.cmd === 'status') return status;
        if (msg.cmd === 'registry-info') return { version: 14, source: 'bundled', url: '' };
        if (msg.cmd === 'support-info') return support;
        if (msg.cmd === 'desktop-status') return desktop;
        return {};
      },
      getPlatformInfo: async () => ({ os }),
    },
    storage: {
      local: {
        get: async key => (local.has(key) ? { [key]: local.get(key) } : {}),
        set: async items => { for (const [k, v] of Object.entries(items)) local.set(k, v); },
      },
    },
    permissions: {
      getAll: async () => ({ origins: granted }),
      contains: async () => hasWebRequest,
      request: async () => true,
      remove: async () => true,
    },
  };

  const clipboard = [];
  const navigator = {
    userAgentData: { brands: [{ brand: 'Not.A/Brand', version: '99' }, { brand: 'Chromium', version: '141' }, { brand: 'Google Chrome', version: '141' }], platform: 'Windows' },
    userAgent: 'Mozilla/5.0 (Windows NT 10.0) Chrome/141.0.0.0',
    clipboard: { writeText: async text => { clipboard.push(text); } },
  };

  const context = {
    console: { log() {}, warn() {}, error() {} },
    document, chrome, navigator, clipboard, location: { hash },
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

  return { byId, missing, themeButtons, threw, document, clipboard, local };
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

/*
  The Advanced drawer is gone with the thing it held. It carried the diagnostics list,
  then a registry URL, then pairing with the Windows app, and each of those left for its
  own reason; a heading kept over the empty room reads as a section that failed to load.

  The controls that used to live in there stay gone, asserted against the ids the page
  declares. The failure mode is someone putting a URL field back and the page quietly
  gaining a way to repoint the source of every match pattern.
*/
if (declaredIds.has('advanced')) {
  problems.push('options.html declares #advanced again — the drawer has nothing to hold');
}

for (const id of ['registry-url', 'registry-refresh', 'registry-state', 'desktop-section', 'desktop-token']) {
  if (declaredIds.has(id)) problems.push(`options.html still declares #${id}; the registry has no interface`);
}

/*
  A closed drawer still has to report, and what it reports is what Viblyy knows about —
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

  A service Viblyy already reaches is a plain pill and nothing else: the manifest grants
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

// The theme buttons are pressed from the setting, not from a click. The stub stores
// 'system', the value from before 2026-09-26, when the choice became Light or Dark with
// dark first: an install that chose System must land on Dark, pressed and stamped.
const pressed = quiet.themeButtons.filter(b => b.getAttribute('aria-pressed') === 'true');
if (pressed.length !== 1 || pressed[0].dataset.value !== 'dark') {
  problems.push(`a stored "system" left ${pressed.length} button(s) pressed: ${pressed.map(b => b.dataset.value).join(', ')} — it reads as Dark now`);
}

// The stamp on <html> is what the CSS reads, and there is no mode without one any more.
if (quiet.document.documentElement.dataset.theme !== 'dark') {
  problems.push(`a stored "system" stamped ${JSON.stringify(quiet.document.documentElement.dataset.theme)} on the page, not "dark"`);
}

// ------------------------------------------------- 2: the report says only what it may

/*
  The blob is built from the payload and nothing else. Both halves matter: the sections
  the reader needs have to be there, and the poison in the stub has to be absent.
*/
const copy = pick(quiet, 'copy-diag');
copy.click();
await settle();

if (quiet.clipboard.length !== 1) {
  problems.push(`pressing "Copy diagnostic info" put ${quiet.clipboard.length} things in the clipboard`);
} else {
  const report = quiet.clipboard[0];

  for (const heading of ['State', 'Detection (last observed, not capability)', 'Permissions granted', 'Recent events']) {
    if (!report.includes(heading)) problems.push(`the report has no "${heading}" section`);
  }
  for (const fact of ['Viblyy 0.1.0', 'Enabled:', 'Music tab:', 'AI tabs:', 'Last duck:', 'Ducks:']) {
    if (!report.includes(fact)) problems.push(`the report does not carry "${fact}"`);
  }

  // The three that are easy to get wrong, because each is a computed value rather than
  // a field copied across.
  if (!/Ducks:\s+2 today \/ 41 total/.test(report)) problems.push('the duck counters are not in the report');
  if (!/claude\.ai\s+last seen \d\d:\d\d/.test(report)) problems.push('a service that has been seen does not say when');
  if (!/chatgpt\.com\s+never seen/.test(report)) problems.push('a service that has never been seen does not say so');
  if (!/min ago|just now/.test(report)) problems.push('the last duck is not given a relative time');

  /*
    The registry line is the only place the registry is visible at all, so the report is
    the only thing standing between a stalled update and nobody noticing. All three
    numbers have to be there and be distinguishable: bundled below active is a fetched
    file in use, and a stale check is the one registry failure worth attention.
  */
  if (!/Registry:\s+bundled v15 · active v17 · last check \d{4}-\d\d-\d\d \d\d:\d\d/.test(report)) {
    problems.push(`the registry line is missing or malformed: "${report.split('\n').find(l => l.includes('Registry')) ?? '—'}"`);
  }

  /*
    THE PRIVACY CLAIM. The payload carried a tab title and two full URLs with a path and
    a query on them; none of it may travel. Checked as substrings rather than by field
    name, because the failure would be the page reading a field it should not have.
  */
  for (const secret of ['SECRET PLAYLIST NAME', 'SECRET TAB TITLE', 'playlist/abc', 'si=42', 'ref=SECRET', '/chat/9f3']) {
    if (report.includes(secret)) problems.push(`the report leaked "${secret}" — it may carry domains only`);
  }
  if (/https?:\/\//.test(report)) {
    problems.push('the report contains a full URL; the promise beside the button is domains only');
  }

  // And the label answers where the finger is.
  if (!/copied/i.test(copy.textContent)) {
    problems.push(`the copy button says "${copy.textContent}" after a successful copy`);
  }
}

/*
  And an installation that has never managed a check says so in words rather than
  printing an empty column — "last check " with nothing after it reads as a bug in the
  report, which is the last thing a bug report should contain.
*/
const fresh = run({ granted: CATALOG_GRANTED, support: { registry: { active: 15, bundled: 15, lastCheckedAt: null } } });
await settle();
pick(fresh, 'copy-diag').click();
await settle();

if (!/last check never/.test(fresh.clipboard[0] ?? '')) {
  problems.push('a registry that has never been checked does not say "never"');
}

// ------------------------------------------------- 3: a broken permission says so, in the open

/*
  The one state that used to open the Advanced drawer by itself. Without webRequest
  nothing works at all, so it may not be folded away — it is now a line above the
  support row, and it has to carry the fix in words.
*/
const broken = run({ hasWebRequest: false, granted: CATALOG_GRANTED });
await settle();

if (broken.threw) problems.push(`options.js threw with the permission missing: ${broken.threw.message}`);

const warning = pick(broken, 'support-warning');
if (warning.hidden) problems.push('the missing webRequest permission was not reported anywhere on the page');
if (!/reload/i.test(warning.textContent)) {
  problems.push(`the warning does not say what to do: "${warning.textContent}"`);
}

// ...and stays quiet when there is nothing wrong, or it is furniture.
if (!pick(quiet, 'support-warning').hidden) {
  problems.push('the warning line was shown on a page with nothing wrong');
}
// ------------------------------------------------------------ the field that adds a host

/*
  WHAT THE USER TYPES BECOMES A MATCH PATTERN, and one input turned into all of them.

  The field is deliberately forgiving — people paste a whole address, and asking them to
  strip it themselves is a worse page. `new URL()` does that job, but it answers a
  different question than the one being asked: it says whether a string can be parsed as
  a URL, not whether it names one site. `*` parses, and its hostname is `*` — which the
  page then wraps into the match pattern for every site there is.

  Chrome's own dialog stands in the way, so nothing is granted behind the user's back —
  what this closes is the field OFFERING it. A settings page that answers "grant access
  to all sites?" to someone who typed a stray character has misread them, and the answer
  to a misreading should not be a permission prompt.

  The function is extracted from the source rather than reimplemented, for the same
  reason as `patternToRegex` in verify-provider-patterns.mjs: a copy would only prove
  that the copy agrees with itself.
*/
const hostFn = JS.match(/function hostFromInput\(raw\) \{[\s\S]*?\n\}/);
if (!hostFn) {
  problems.push('options.js has no hostFromInput() — the field parses its input somewhere unmeasured');
} else {
  // eslint-disable-next-line no-eval
  const hostFromInput = eval(`(${hostFn[0].replace('function hostFromInput', 'function')})`);

  const refused = [
    ['a bare wildcard', '*'],
    ['a wildcard with a scheme', 'https://*'],
    ['a wildcard TLD', '*.com'],
    ['a wildcard for everything', '*.*'],
    ['a host with a wildcard inside', 'op*n.spotify.com'],
    ['no dot at all', 'localhost'],
    ['empty', ''],
    ['spaces', '   '],
    ['not a url', 'this is not a domain'],
  ];

  for (const [what, raw] of refused) {
    const got = hostFromInput(raw);
    if (got !== null) problems.push(`the field accepted ${what} (${JSON.stringify(raw)}) as ${JSON.stringify(got)}`);
  }

  // And the forgiveness that is the reason the field parses at all.
  const accepted = [
    ['a bare domain', 'open.spotify.com', 'open.spotify.com'],
    ['a whole address', 'https://open.spotify.com/album/4?x=1', 'open.spotify.com'],
    ['an address without a scheme', 'open.spotify.com/album/4', 'open.spotify.com'],
    ['surrounding spaces', '  open.spotify.com  ', 'open.spotify.com'],
    ['upper case', 'Open.Spotify.COM', 'open.spotify.com'],
    ['a subdomain wildcard', '*.example.com', '*.example.com'],
    ['a long chain', 'a.b.c.example.co.uk', 'a.b.c.example.co.uk'],
  ];

  for (const [what, raw, want] of accepted) {
    const got = hostFromInput(raw);
    if (got !== want) problems.push(`the field turned ${what} (${JSON.stringify(raw)}) into ${JSON.stringify(got)}, not ${want}`);
  }
}

// ------------------------------------------- the way to the link with Viblyy Desktop

/*
  The popup's "Link with Viblyy Desktop" opens this page as options.html#desktop. The
  promise is that the switch is where the eye lands: brought into view, ringed and focused.
  Where there is no Viblyy Desktop the row is not there to show, and the hash must not ring
  a hidden row.
*/
{
  const arrived = run({ os: 'win', hash: '#desktop' });
  await settle();
  const row = pick(arrived, 'desktop-row');
  if (arrived.threw) problems.push(`options.js threw when opened at #desktop: ${arrived.threw.message}`);
  if (row.hidden) problems.push('on Windows the Viblyy Desktop row stayed hidden');
  if (!row.scrolled) problems.push('opened at #desktop, the page did not bring the Viblyy Desktop row into view');
  if (!row.classList.contains('spotlight')) problems.push('opened at #desktop, the Viblyy Desktop row was not ringed');
  if (!pick(arrived, 'desktopLink').focused) problems.push('opened at #desktop, the switch did not take the focus');
  if (!pick(arrived, 'desktop-actions').hidden) problems.push('with the link off, Check again and Help are shown with nothing to check');

  // Turning the switch on is finding it: the popup's suggestion goes for good.
  const box = pick(arrived, 'desktopLink');
  box.checked = true;
  for (const fn of box._on.change ?? []) await fn({ target: box, currentTarget: box });
  if (arrived.local.get('vibly/desktop-invite-hidden') !== true) {
    problems.push('the switch turned on did not hide the popup\'s "Link with Viblyy Desktop"');
  }

  const plain = run({ os: 'win' });
  await settle();
  if (pick(plain, 'desktop-row').classList.contains('spotlight')) problems.push('opened without #desktop, the row was ringed anyway');

  const elsewhere = run({ os: 'linux', hash: '#desktop' });
  await settle();
  if (!pick(elsewhere, 'desktop-row').hidden) problems.push('where there is no Viblyy Desktop its row was shown');
  if (pick(elsewhere, 'desktop-row').classList.contains('spotlight')) problems.push('where there is no Viblyy Desktop a hidden row was ringed');

  /*
    "Not found" sends people to install the app, and the way there has to be a real one.
    It said viblyy.com/windows until 2026-09-25, a page that only offers to notify you.
  */
  const missingApp = run({ os: 'win', desktop: { allowed: true, ok: false, error: 'not-installed' } });
  await settle();
  const store = pick(missingApp, 'desktop-store');
  if (store.hidden) problems.push('Chrome cannot find Viblyy Desktop, and the page offers no Microsoft Store link');
  if (!/apps\.microsoft\.com\/detail\/9MZ572TK9D35/.test(HTML)) problems.push('the Microsoft Store link does not go to Viblyy Desktop (9MZ572TK9D35)');
  if (pick(missingApp, 'desktop-actions').hidden) problems.push('Chrome cannot find Viblyy Desktop, and Check again is hidden');

  const running = run({ os: 'win', desktop: { allowed: true, ok: false, error: 'not-running' } });
  await settle();
  if (!pick(running, 'desktop-store').hidden) problems.push('the app is installed but not running, and the page still offers the Store');

  // The Mac app is not in a store: its steps name viblyy.com/mac, and the button stays away.
  const missingOnMac = run({ os: 'mac', desktop: { allowed: true, ok: false, error: 'not-installed' } });
  await settle();
  if (!pick(missingOnMac, 'desktop-store').hidden) problems.push('on a Mac the page offers the Microsoft Store');
  if (pick(missingOnMac, 'desktop-actions').hidden) problems.push('on a Mac Chrome cannot find Viblyy, and Check again is hidden');
}

// ------------------------------------------------------------ outcome

if (problems.length) {
  console.error(`FAIL (${problems.length}):`);
  for (const p of problems) console.error(`  ${p}`);
  process.exit(1);
}

console.log('OK — the page and its markup agree, and the report carries domains only');
