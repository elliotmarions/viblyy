/**
 * What appearance a fresh installation gets, and where the choice is made.
 *
 * DARK, since 2026-09-26 — Elliot's call, the same day as in Viblyy Desktop: one look
 * everyone starts from, and Light for whoever picks it. The choice is Light or Dark; the
 * third option, following the system, went with it. Four claims, none of which any other
 * file holds:
 *
 * 1. The default is 'dark'. It is written in more places than one — DEFAULTS in the
 *    worker, the markup of both pages, the rule in theme-init.js and the fallbacks in
 *    options.js — and a literal like that is exactly the kind that gets changed to match
 *    whatever the author had on screen that day.
 *
 * 2. Every read lands on dark unless Light was chosen: a fresh install, a failed read, a
 *    stored 'system' from before, and a value nobody wrote. `data-theme="blue"` matches no
 *    rule in theme.css, and the page would lose its palette.
 *
 * 3. The choice is made in one place, the settings page, and it offers two options. The
 *    popup carries no theme control — two controls for one setting is a question the user
 *    is asked twice and can answer inconsistently.
 *
 * 4. The controls hold the hit-target floor, 28×28 px on desktop, now that they are the
 *    app's (theme.css): the segmented control's buttons and the buttons themselves.
 *
 *   node tools/verify-theme-default.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const url = p => new URL(p, import.meta.url);
const read = p => readFileSync(url(p), 'utf8');

const WORKER = read('../extension/src/background/index.js');
const INIT = read('../extension/src/ui/theme-init.js');
const OPTIONS_HTML = read('../extension/src/ui/options.html');
const OPTIONS_JS = read('../extension/src/ui/options.js');
const POPUP_HTML = read('../extension/src/ui/popup.html');

const problems = [];

// ============================================================ 1: the default is dark

const declared = WORKER.match(/theme:\s*'(\w+)'/);
if (!declared) {
  problems.push('index.js: DEFAULTS has no `theme` at all — a fresh install has no appearance');
} else if (declared[1] !== 'dark') {
  problems.push(`index.js: DEFAULTS.theme is '${declared[1]}', not 'dark'`);
}

// The first frame is the markup's, before any script has read anything.
for (const [name, html] of [['popup.html', POPUP_HTML], ['options.html', OPTIONS_HTML]]) {
  if (!/<html[^>]*data-theme="dark"/.test(html)) {
    problems.push(`${name}: <html> does not carry data-theme="dark" — the first frame is not the default`);
  }
}

// The fallbacks options.js uses when the worker cannot answer. They are the fresh-install
// path in practice: the worker may be asleep when a page opens.
{
  const falls = [...OPTIONS_JS.matchAll(/\?\?\s*'(\w+)'|applyTheme\('(\w+)'\)/g)]
    .map(m => m[1] ?? m[2])
    .filter(v => ['system', 'light', 'dark'].includes(v));
  const wrong = falls.filter(v => v !== 'dark');
  if (!falls.length) problems.push('options.js: no theme fallback found — the read has no floor');
  if (wrong.length) problems.push(`options.js: falls back to '${wrong[0]}' instead of 'dark'`);
}

// ============================================================ 2: every read

/**
 * Runs the real theme-init.js against a stub and answers with what it stamped on
 * <html>. `undefined` means nothing was stamped — the markup's own `data-theme="dark"`
 * then stands, which claim 1 holds.
 */
function stampedBy({ stored, lastError = undefined, throws = false }) {
  const root = { dataset: {} };
  const sandbox = {
    document: { documentElement: root },
    chrome: {
      runtime: { get lastError() { return lastError; } },
      storage: {
        local: {
          get(key, cb) {
            if (throws) throw new Error('no storage');
            cb(stored);
          },
        },
      },
    },
  };
  vm.createContext(sandbox);
  vm.runInContext(INIT, sandbox);
  return root.dataset.theme;
}

const cases = [
  ['a fresh install: the key does not exist', { stored: {} }, 'dark'],
  ['an install with other settings but no theme', { stored: { 'vibly/settings': { enabled: true } } }, 'dark'],
  ['system, chosen before 2026-09-26', { stored: { 'vibly/settings': { theme: 'system' } } }, 'dark'],
  ['light chosen', { stored: { 'vibly/settings': { theme: 'light' } } }, 'light'],
  ['dark chosen', { stored: { 'vibly/settings': { theme: 'dark' } } }, 'dark'],
  // Nothing read: the markup's dark stands.
  ['storage answers with an error', { stored: {}, lastError: { message: 'gone' } }, undefined],
  ['there is no storage API at all', { stored: {}, throws: true }, undefined],
  ['a value from the future', { stored: { 'vibly/settings': { theme: 'blue' } } }, 'dark'],
];

for (const [name, input, expected] of cases) {
  let got;
  try { got = stampedBy(input); }
  catch (e) { problems.push(`${name}: theme-init.js threw — ${e.message}`); continue; }
  if (got !== expected) {
    problems.push(`${name}: stamped ${JSON.stringify(got)}, expected ${JSON.stringify(expected)}`);
  }
}

// ============================================================ 3: one control, two choices

const pickers = (POPUP_HTML.match(/id="theme"|data-value="(system|light|dark)"/g) ?? []).length;
if (pickers) {
  problems.push(`popup.html: carries a theme control (${pickers} marker(s)) — the choice belongs to the settings page`);
}
if (!/theme-init\.js/.test(POPUP_HTML)) {
  problems.push('popup.html: does not load theme-init.js — it cannot follow the choice at all');
}

const themeIds = (OPTIONS_HTML.match(/id="theme"/g) ?? []).length;
if (themeIds !== 1) problems.push(`options.html: ${themeIds} elements with id="theme", expected exactly 1`);

const control = OPTIONS_HTML.slice(OPTIONS_HTML.indexOf('id="theme"'));
const choices = [...control.slice(0, control.indexOf('</div>')).matchAll(/data-value="(\w+)"/g)].map(m => m[1]);
if (choices.join(',') !== 'light,dark') {
  problems.push(`options.html: the theme control offers ${JSON.stringify(choices)}, not Light and Dark in that order`);
}

// ============================================================ 4: the hit-target floor

const CSS = readFileSync(url('../extension/src/ui/theme.css'), 'utf8');
for (const selector of ['.seg button {', '.btn {']) {
  const at = CSS.indexOf(`
${selector}`);
  const rule = at < 0 ? '' : CSS.slice(at, CSS.indexOf('}', at));
  const px = Number(rule.match(/min-height:\s*(\d+)px/)?.[1] ?? 0);
  if (px < 28) problems.push(`theme.css: ${selector.slice(0, -2)} is ${px || 'not given a'}px tall, below the 28px desktop floor`);
}

// ============================================================ outcome

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — a fresh install gets dark, every read has a floor, and the choice is Light or Dark, made once');
process.exit(0);
