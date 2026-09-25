/**
 * Viblyy — tests that the two appearance modes hang together in theme.css.
 *
 * TWO MODES since 2026-09-26: Light and Dark, dark by default, as in Viblyy Desktop. The
 * system is no longer asked, so there is one dark palette — behind `[data-theme="dark"]`,
 * which the pages carry in their markup — and no media query that could put a second,
 * drifting copy of it back, or let the system's setting overrule the default.
 *
 * The rule from 2026-08-22 still stands: every colour must come from a token defined in
 * the base block, because a colour whose only definition sits in one mode's block is the
 * switch knob that was white on white. The dark block may therefore only override tokens
 * the base already defines.
 *
 *   node tools/verify-theme-modes.mjs
 */
import { readFileSync } from 'node:fs';

const css = readFileSync(new URL('../extension/src/ui/theme.css', import.meta.url), 'utf8');
const problems = [];

// ---------------------------------------------------------------- 1. two modes

if (!/:root\[data-theme="dark"\]\s*\{/.test(css)) {
  problems.push(':root[data-theme="dark"] is missing — the default would have no palette');
}
if (/prefers-color-scheme/.test(css.replace(/\/\*[\s\S]*?\*\//g, ''))) {
  problems.push('a prefers-color-scheme query is back — the system is not asked; dark is the default and Light a choice');
}

// ---------------------------------------------------------------- 2. one palette, overriding the base

/** The token names in a block. */
const names = block => [...block.matchAll(/(--[a-z0-9-]+)\s*:/gi)].map(m => m[1]);

const marked = css.match(/DARK-BLOCK-START([\s\S]*?)DARK-BLOCK-END/);
const base = css.match(/:root\s*\{([^}]*)\}/);
if (!marked) {
  problems.push('the markers DARK-BLOCK-START/END are missing — the test cannot find the dark palette');
} else if (!base) {
  problems.push('the base :root block is missing');
} else {
  const blocks = marked[1].split(/:root\[data-theme="dark"\]/).length - 1;
  if (blocks !== 1) problems.push(`${blocks} dark blocks between the markers, expected exactly 1`);
  const inBase = new Set(names(base[1]));
  const dark = names(marked[1]);
  if (!dark.length) problems.push('the dark block contains no tokens');
  for (const t of dark) {
    if (!inBase.has(t)) problems.push(`only in the dark block: ${t} — Light would have no value for it`);
  }
}

// ---------------------------------------------------------------- 3. no loose colours

/*
  Every colour must come from a token. A literal outside the token blocks applies in both
  modes, and one that looks right in one looks wrong in the other — which is exactly what
  the switch knob did.

  The exceptions are deliberate: #fff on a filled indigo button gives 6.3:1 in both modes,
  and black with alpha is a shadow, not a colour.
*/
// Comments are stripped from the WHOLE text first. Line by line is not enough: a block
// comment spans several lines, and a colour mentioned in prose — such as the brand's
// #4F46E5 in the file header — would then have been read as code.
const body = css.replace(/\/\*[\s\S]*?\*\//g, '');

// A line that DEFINES a token is the token layer, wherever in the file it sits. It is
// colours in ordinary properties that are the failure: `background: #94a0b8` applies in
// both modes and can only look right in one of them.
const IS_TOKEN = /^\s*--[a-z0-9-]+\s*:/i;
const OK_LITERALER = /#fff\b|#ffffff\b|rgb\(0 0 0/i;

for (const line of body.split('\n')) {
  if (IS_TOKEN.test(line)) continue;
  if (!/#[0-9a-f]{3,8}\b/i.test(line)) continue;
  if (OK_LITERALER.test(line)) continue;
  problems.push(`colour outside the token layer: ${line.trim()}`);
}

// ---------------------------------------------------------------- 4. color-scheme

if (!/:root\s*\{[^}]*color-scheme:\s*light\s*;/.test(css)) {
  problems.push(':root is missing color-scheme: light — Chrome then draws its own ' +
                'parts dark on a light page');
}
const darkSchemes = (css.match(/color-scheme:\s*dark\s*;/g) ?? []).length;
if (darkSchemes !== 1) {
  problems.push(`color-scheme: dark appears ${darkSchemes} time(s), expected once, in the dark block`);
}

// ----------------------------------------------------------------

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — two appearance modes, one dark palette over a base that defines every token');
console.log('     no media query: the system is not asked, dark is the default');
console.log('     every colour outside the token layer is a deliberate exception');
