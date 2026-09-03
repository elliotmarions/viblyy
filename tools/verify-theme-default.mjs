/**
 * What appearance a fresh installation gets, and where the choice is made.
 *
 * Three claims, none of which any other file holds:
 *
 * 1. The default is 'system'. It is written in three places that must agree — DEFAULTS
 *    in the worker, the fallback in theme-init.js, and the fallback in options.js — and
 *    two of them are `?? 'system'` buried in an expression, which is exactly the kind of
 *    literal that gets changed to match whatever the author had on screen that day.
 *
 * 2. A failed or empty read must land on 'system' rather than on nothing at all. This is
 *    the fresh-install path: `vibly/settings` does not exist yet, so every branch here is
 *    the one every new user takes.
 *
 * 3. The choice is made in one place. The popup carries no theme control and must not
 *    grow one — two controls for one setting is a question the user is asked twice and
 *    can answer inconsistently.
 *
 * What is deliberately NOT tested here is whether the palette follows the operating
 * system while a page is open. That is `@media (prefers-color-scheme: dark)` in
 * theme.css doing it, and the browser re-evaluates it live with no script involved —
 * measured 2026-08-27, background rgb(255,255,255) to rgb(11,15,23) on an open page
 * that was never reloaded. A test here could only assert that the media query is still
 * written, which verify-theme-modes.mjs already does.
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

// ============================================================ 1: the default is system

const declared = WORKER.match(/theme:\s*'(\w+)'/);
if (!declared) {
  problems.push('index.js: DEFAULTS has no `theme` at all — a fresh install has no appearance');
} else if (declared[1] !== 'system') {
  problems.push(`index.js: DEFAULTS.theme is '${declared[1]}', not 'system'`);
}

// The two fallbacks the interface uses when the worker cannot answer. They are the
// fresh-install path in practice: the worker may be asleep when a page opens.
for (const [name, src] of [['theme-init.js', INIT], ['options.js', OPTIONS_JS]]) {
  const falls = [...src.matchAll(/\?\?\s*'(\w+)'|applyTheme\('(\w+)'\)/g)]
    .map(m => m[1] ?? m[2])
    .filter(v => ['system', 'light', 'dark'].includes(v));
  const wrong = falls.filter(v => v !== 'system');
  if (!falls.length) problems.push(`${name}: no theme fallback found — the read has no floor`);
  if (wrong.length) problems.push(`${name}: falls back to '${wrong[0]}' instead of 'system'`);
}

// ============================================================ 2: the fresh-install read

/**
 * Runs the real theme-init.js against a stub and answers with what it stamped on
 * <html>. `undefined` means nothing was stamped, which IS system mode — the whole
 * design rests on the absence of the attribute, so the test has to be able to tell
 * "absent" from "present and wrong".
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
  ['a fresh install: the key does not exist', { stored: {} }, undefined],
  ['an install with other settings but no theme', { stored: { 'vibly/settings': { enabled: true } } }, undefined],
  ['system chosen explicitly', { stored: { 'vibly/settings': { theme: 'system' } } }, undefined],
  ['light chosen', { stored: { 'vibly/settings': { theme: 'light' } } }, 'light'],
  ['dark chosen', { stored: { 'vibly/settings': { theme: 'dark' } } }, 'dark'],
  ['storage answers with an error', { stored: {}, lastError: { message: 'gone' } }, undefined],
  ['there is no storage API at all', { stored: {}, throws: true }, undefined],
  // A value nobody wrote must not become a stamp. `data-theme="blue"` matches neither
  // guard in theme.css, and the page would lose both palettes.
  ['a value from the future', { stored: { 'vibly/settings': { theme: 'blue' } } }, undefined],
];

for (const [name, input, expected] of cases) {
  let got;
  try { got = stampedBy(input); }
  catch (e) { problems.push(`${name}: theme-init.js threw — ${e.message}`); continue; }
  if (got !== expected) {
    problems.push(`${name}: stamped ${JSON.stringify(got)}, expected ${JSON.stringify(expected)}`);
  }
}

// ============================================================ 3: one control, in the foot

const pickers = (POPUP_HTML.match(/id="theme"|data-value="(system|light|dark)"/g) ?? []).length;
if (pickers) {
  problems.push(`popup.html: carries a theme control (${pickers} marker(s)) — the choice belongs to the settings page`);
}
if (!/theme-init\.js/.test(POPUP_HTML)) {
  problems.push('popup.html: does not load theme-init.js — it cannot follow the choice at all');
}

const themeIds = (OPTIONS_HTML.match(/id="theme"/g) ?? []).length;
if (themeIds !== 1) problems.push(`options.html: ${themeIds} elements with id="theme", expected exactly 1`);

// The picker moved into the footer on 2026-08-27. "In the footer" is measured as
// "after the support block opens", which is what makes it the last thing on the page.
const footAt = OPTIONS_HTML.indexOf('class="support"');
const themeAt = OPTIONS_HTML.indexOf('id="theme"');
if (footAt < 0) problems.push('options.html: the support block is gone');
else if (themeAt < footAt) {
  problems.push('options.html: the theme control sits above the footer again');
}

// ------------------------------------------------------------ the hit-target floor

/*
  The footer's controls are deliberately smaller than the same controls in the card.
  The floor they may not pass is 28x28 on desktop, 20x20 absolute — measured and
  written up in theme.css and architecture.md, and until now held only by prose.
  Making them smaller is what put weight on it, so it is checked here.
*/
const footStyles = OPTIONS_HTML.match(/\.support-row[^{]*\{[^}]*min-height:\s*(\d+)px/g) ?? [];
if (!footStyles.length) {
  problems.push('options.html: no min-height on the footer controls — nothing holds the hit-target floor');
}
for (const rule of footStyles) {
  const px = Number(rule.match(/min-height:\s*(\d+)px/)[1]);
  if (px < 28) problems.push(`options.html: a footer control is ${px}px tall, below the 28px desktop floor`);
}

// ============================================================ outcome

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — a fresh install gets system, the read has a floor, and the choice is made once');
process.exit(0);
