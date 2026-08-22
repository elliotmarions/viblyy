/**
 * Flow — tests that the three appearance modes hang together in theme.css.
 *
 * Why this needs its own check: an explicit choice requires the dark palette to sit in
 * TWO places — once behind `prefers-color-scheme` for the system mode, once behind
 * `[data-theme="dark"]` for the manual choice. CSS has no way to write it once and use
 * it in both, and two copies drift apart. A colour fixed in only one place is invisible
 * until someone switches mode, and then the failure looks like "the theme is broken"
 * rather than "a line is missing".
 *
 * The test also catches what was actually in the file before 2026-08-22: a colour whose
 * ONLY definition sat inside a media query. As long as the modes merely followed the
 * system it worked; the moment a manual choice existed, the switch knob would have been
 * white on white. The rule is therefore that every colour must come from a token
 * defined in the base block.
 *
 *   node tools/verify-theme-modes.mjs
 */

import { readFileSync } from 'node:fs';

const css = readFileSync(new URL('../extension/src/ui/theme.css', import.meta.url), 'utf8');
const problems = [];

// ---------------------------------------------------------------- 1. three modes

const harSystem = /@media\s*\(prefers-color-scheme:\s*dark\)\s*\{\s*:root:not\(\[data-theme="light"\]\)/.test(css);
const harMorkt = /:root\[data-theme="dark"\]\s*\{/.test(css);

if (!harSystem) {
  problems.push('the system mode is missing the guard :root:not([data-theme="light"]) — ' +
                'an explicit light choice would lose against a dark system');
}
if (!harMorkt) {
  problems.push(':root[data-theme="dark"] is missing — an explicit dark choice ' +
                'would not apply on a light system');
}

// ---------------------------------------------------------------- 2. the same palette

/** The token lines from a block, normalised so indentation doesn't count as a difference. */
function tokens(block) {
  return (block.match(/--[a-z0-9-]+\s*:\s*[^;]+;/gi) ?? [])
    .map(rad => rad.replace(/\s+/g, ' ').trim());
}

const marked = css.match(/DARK-BLOCK-START([\s\S]*?)DARK-BLOCK-END/);
if (!marked) {
  problems.push('the markers DARK-BLOCK-START/END are missing — the test cannot find the palettes');
} else {
  const [system, manual] = marked[1].split(/:root\[data-theme="dark"\]/);
  if (!manual) {
    problems.push('found only one dark block between the markers');
  } else {
    const a = tokens(system);
    const b = tokens(manual);

    if (!a.length) problems.push("the system's dark block contains no tokens");

    const only = (x, y) => x.filter(t => !y.includes(t));
    const inSystem = only(a, b);
    const inManual = only(b, a);

    for (const t of inSystem) problems.push(`only in the system's dark block: ${t}`);
    for (const t of inManual) problems.push(`only in the manual dark block: ${t}`);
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
                'parts after the system even when the user chose light');
}
const darkSchemes = (css.match(/color-scheme:\s*dark\s*;/g) ?? []).length;
if (darkSchemes < 2) {
  problems.push(`color-scheme: dark appears ${darkSchemes} time(s), expected 2 — ` +
                'both the system mode and the manual choice need it');
}

// ----------------------------------------------------------------

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — three appearance modes, and the two dark palettes are identical');
console.log('     the system stamps nothing; a choice wins in both directions');
console.log('     every colour outside the token layer is a deliberate exception');
