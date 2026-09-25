/**
 * That a filled control can be seen, and that its label can be read, in both appearances.
 *
 * A filled control is read against the panel behind it AND, for the slider, against the
 * unfilled part of its own track — and that track is light in one mode and dark in the
 * other. Light wants a fill darker than #CBD2E1, dark wants one lighter than #33405B, and
 * 0.181 < 0.254, so the set of single values clearing 3:1 on both is empty. The indigo
 * that shipped for months sat at 1.65:1 there and nothing ever said so.
 *
 * The navy is used in both modes regardless — one accent was judged worth more than the
 * ratio — so two rows sit under their floor on purpose. That makes this file's job the
 * harder one: not "everything passes", but "everything passes except these, and these are
 * exactly this bad and no worse". An exception that cannot get quietly worse, and that
 * complains when it stops being needed, is the difference between a lowered floor and a
 * deleted check.
 *
 * Five claims:
 *
 * 1. Every contrast the header table states is recomputed here from the declarations in
 *    theme.css and held against its floor. The numbers are read out of the stylesheet,
 *    not copied from it, so editing a token either keeps the floors or turns this red.
 *
 * 1b. `--brand-ink`, the brand as text rather than as a fill, clears 4.5:1 on both the
 *    ground and the panel in each mode — and the six indigo values the navy replaced are
 *    banned by hex, because a palette grows an exception back one literal at a time.
 *
 * 2. There is one dark palette. Until 2026-09-26 theme.css wrote it twice — behind
 *    `prefers-color-scheme` for the system setting and behind `[data-theme="dark"]` for the
 *    toggle — and this claim held the two copies together. The system is no longer asked
 *    (dark is the default, Light a choice), so the claim is now that the second copy does
 *    not come back: a palette in two places is two places to edit and one to forget.
 *
 * 3. Nothing that sits on a filled control hard-codes a colour. Four rules used to say
 *    `#fff` — the pressed segment's label, `.btn.on`, the switch knob and the slider's
 *    handle — and every one of them was white on white the moment the fill turned light.
 *    Those on the navy must go through `--on-brand`. The slider is Viblyy Desktop's since
 *    2026-09-26 and no longer sits on the navy: its fill is `--brand-ink`, and its handle
 *    is the card's colour with a `--brand-ink` dot, so the handle must be drawn from those
 *    two tokens rather than from a literal.
 *
 * 4. `--on-brand` exists wherever `--brand` does. A mode that defines the fill and not
 *    what sits on it inherits the other mode's label colour, which is the exact bug
 *    claim 3 is about, arrived at from the other direction.
 *
 * What is deliberately NOT tested is the slider handle's face against the bare track:
 *   the handle straddles the boundary and has two neighbours. What carries it is its dot,
 *   `--brand-ink` on `--card`, and that IS checked.
 *
 *   node tools/verify-contrast.mjs
 */

import { readFileSync } from 'node:fs';

const CSS = readFileSync(new URL('../extension/src/ui/theme.css', import.meta.url), 'utf8');

const problems = [];

// ============================================================ reading the declarations

/** The block behind a selector, or behind the media query when `media` is set. */
function block(selector, { media = false } = {}) {
  const source = media
    ? CSS.slice(CSS.indexOf('@media (prefers-color-scheme: dark)'))
    : CSS;
  const at = source.indexOf(selector);
  if (at === -1) return null;
  const open = source.indexOf('{', at);
  const close = source.indexOf('}', open);
  return source.slice(open + 1, close);
}

function tokens(text) {
  const found = {};
  for (const m of text.matchAll(/(--[\w-]+)\s*:\s*([^;]+);/g)) found[m[1]] = m[2].trim();
  return found;
}

const LIGHT = tokens(block(':root {') ?? '');
const DARK_STAMP = tokens(block(':root[data-theme="dark"]') ?? '');

// The dark blocks only override; everything else falls through from :root.
const DARK = { ...LIGHT, ...DARK_STAMP };

// ============================================================ colour maths

const hex = (v) => {
  const m = String(v).trim().match(/^#([0-9a-f]{3}|[0-9a-f]{6})$/i);
  if (!m) return null;
  const h = m[1].length === 3 ? [...m[1]].map((c) => c + c).join('') : m[1];
  return [0, 2, 4].map((i) => parseInt(h.slice(i, i + 2), 16));
};

function luminance(value) {
  const rgb = hex(value);
  if (!rgb) return null;
  const [r, g, b] = rgb
    .map((v) => v / 255)
    .map((c) => (c <= 0.03928 ? c / 12.92 : Math.pow((c + 0.055) / 1.055, 2.4)));
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

function contrast(a, b) {
  const [la, lb] = [luminance(a), luminance(b)];
  if (la === null || lb === null) return null;
  const [hi, lo] = la > lb ? [la, lb] : [lb, la];
  return (hi + 0.05) / (lo + 0.05);
}

// ============================================ 1: the filled controls hold their ratios

/*
  Where each one is actually read. The panel is --surface, which is what the status box
  and the segmented control sit on; the slider's fill is read against --line-strong,
  which is the unfilled remainder of its own track and the tighter of the two.
*/
const CHECKS = [
  ['the label on a filled control', (t) => [t['--on-brand'], t['--brand']], 4.5],
  ['a filled control on the panel', (t) => [t['--brand'], t['--surface']], 3.0],
  // The app's slider (since 2026-09-26): its fill is the brand's ink, not the navy, and
  // the handle is the card with a dot of the same ink.
  ['the slider fill on its own track', (t) => [t['--brand-ink'], t['--line-strong']], 3.0],
  ['the slider handle dot on the handle', (t) => [t['--brand-ink'], t['--card']], 3.0],
];

/*
  TWO ROWS ARE BELOW THEIR FLOOR ON PURPOSE, and they are listed rather than waived.

  The accent is one navy in both appearances. In dark that puts the fill at 1.31:1 on
  the panel and 1.26:1 on the slider's own track — a fill cannot be both darker than a
  light track and lighter than a dark one, so this is the price of a single accent and
  not a value that could be tuned out. It was taken with the numbers on screen: the
  alternative cleared every ratio and was rejected on sight.

  An exception carries the ratio it was accepted at. Anything WORSE than that fails, so
  the pair cannot drift further while looking approved, and anything that climbs back
  over its floor drops off this list on its own. A deleted check would have done none of
  that, which is the difference between lowering a floor once and removing it.
*/
const EXCEPTIONS = {
  'dark|a filled control on the panel': 1.31,
  // The slider's two rows left this list on 2026-09-26: drawn in the brand's ink as the
  // app draws it, the fill is 3.6:1 on its dark track where the navy was 1.26:1.
};

for (const [mode, set] of [['light', LIGHT], ['dark', DARK]]) {
  for (const [what, pick, floor] of CHECKS) {
    const [a, b] = pick(set);
    if (a === undefined || b === undefined) {
      problems.push(`${mode}: ${what} — a token in this pair is not declared at all`);
      continue;
    }
    const ratio = contrast(a, b);
    if (ratio === null) {
      problems.push(`${mode}: ${what} — cannot read ${a} against ${b} as hex colours`);
      continue;
    }
    if (ratio >= floor) continue;

    const accepted = EXCEPTIONS[`${mode}|${what}`];
    if (accepted === undefined) {
      problems.push(`${mode}: ${what} is ${ratio.toFixed(2)}:1 (${a} on ${b}), below the ${floor}:1 floor`);
    } else if (ratio < accepted - 0.005) {
      problems.push(
        `${mode}: ${what} is ${ratio.toFixed(2)}:1 (${a} on ${b}), worse than the ${accepted}:1 ` +
        `this exception was accepted at — the exception covers that value, not any value`
      );
    }
  }
}

// An exception nobody needs any more is a claim about the palette that has stopped being
// true, and it would silently re-approve a future regression.
for (const key of Object.keys(EXCEPTIONS)) {
  const [mode, what] = key.split('|');
  const set = mode === 'dark' ? DARK : LIGHT;
  const check = CHECKS.find(([name]) => name === what);
  if (!check) {
    problems.push(`the exception '${key}' names a check that no longer exists`);
    continue;
  }
  const ratio = contrast(...check[1](set));
  if (ratio !== null && ratio >= check[2]) {
    problems.push(`the exception '${key}' is stale: that row now clears its floor at ${ratio.toFixed(2)}:1 — delete the entry`);
  }
}

// ============================================ 1b: the text variant, and no indigo left

/*
  `--brand-ink` is the brand as *text* — links, the settings page's summaries, the
  ducking meter's bars. It is never on a fill, so it is measured against the grounds it
  actually sits on, and against the tighter of the two: --surface, not --bg.
*/
for (const [mode, set] of [['light', LIGHT], ['dark', DARK]]) {
  for (const ground of ['--bg', '--surface']) {
    const ratio = contrast(set['--brand-ink'], set[ground]);
    if (ratio === null) {
      problems.push(`${mode}: cannot read --brand-ink against ${ground}`);
    } else if (ratio < 4.5) {
      problems.push(`${mode}: --brand-ink is ${ratio.toFixed(2)}:1 on ${ground} (${set['--brand-ink']} on ${set[ground]}), below the 4.5:1 floor`);
    }
  }
}

/*
  The accent used to be indigo, and these six values are what it left behind in the
  tokens that were not the fill. They survived the fill changing earlier the same day, and
  were the reason dark mode read as muddy: a periwinkle link beside a violet label on a blue panel is
  three chromatic families in one small window.

  THE PROOF HERE IS AN ABSENCE. A palette grows an exception back one literal at a time,
  and each one looks reasonable on its own — so the hexes themselves are banned rather
  than any one place they might reappear.
*/
const RETIRED = ['#4f46e5', '#4338ca', '#6366f1', '#818cf8', '79 70 229', '99 102 241'];
for (const dead of RETIRED) {
  // The prose above talks about them on purpose; only declarations count.
  const live = CSS.split('\n').filter((l) => l.toLowerCase().includes(dead) && /^\s*--/.test(l));
  if (live.length) {
    problems.push(`the retired indigo ${dead} is declared again: ${live.map((l) => l.trim()).join(' | ')}`);
  }
}

// ============================================ 2: one dark palette

if (!Object.keys(DARK_STAMP).length) problems.push('no dark block behind :root[data-theme="dark"]');
if (/@media\s*\(prefers-color-scheme:\s*dark\)/.test(CSS)) {
  problems.push('a second dark palette is back behind @media (prefers-color-scheme: dark) — the system is not asked');
}

// ============================================ 3: nothing on a fill hard-codes a colour

/*
  Each of these draws on top of --brand. Matching the declaration rather than the whole
  rule keeps this readable when the rules move around, which they do.

  The `color` patterns are anchored: an unanchored /color:/ matches inside border-color,
  and .btn.on sets border-color first — so the test read the border and called the label
  broken. It found that on its first run against correct code.
*/
const ON_FILL = [
  ['.seg button[aria-pressed="true"]', /\.seg button\[aria-pressed="true"\]\s*\{[^}]*\}/, /[;{]\s*color:\s*([^;]+);/],
  ['.btn.on', /\.btn\.on\s*\{[^}]*\}/, /[;{]\s*color:\s*([^;]+);/],
  ['the switch knob on a checked track', /\.switch input:checked \+ \.track::after\s*\{[^}]*\}/, /background:\s*([^;}]+)/],
];

// The slider's handle is not on the navy any more. It is drawn from the card and the ink,
// so it follows the mode; a literal here would be right in one mode only.
{
  const thumb = CSS.match(/\.range::-webkit-slider-thumb\s*\{[^}]*\}/)?.[0] ?? '';
  const face = thumb.match(/background:\s*([^;]+);/)?.[1] ?? '';
  if (!thumb) problems.push('the slider handle: the rule is gone, or was renamed — this test can no longer see it');
  else if (!face.includes('var(--brand-ink)') || !face.includes('var(--card)')) {
    problems.push(`the slider handle draws '${face}' instead of a --brand-ink dot on --card`);
  }
}

for (const [name, rule, decl] of ON_FILL) {
  const found = CSS.match(rule);
  if (!found) {
    problems.push(`${name}: the rule is gone, or was renamed — this test can no longer see it`);
    continue;
  }
  const value = found[0].match(decl)?.[1]?.trim();
  if (!value) {
    problems.push(`${name}: no colour declaration found inside the rule`);
  } else if (!value.includes('var(--on-brand)')) {
    problems.push(`${name} draws '${value}' on the fill instead of var(--on-brand) — it will vanish in one of the two modes`);
  }
}

// ============================================ 4: the pair is complete in both modes

for (const [mode, set] of [['light', LIGHT], ['dark', DARK_STAMP]]) {
  const hasBrand = set['--brand'] !== undefined;
  const hasOn = set['--on-brand'] !== undefined;
  if (mode !== 'light' && hasBrand !== hasOn) {
    problems.push(`${mode}: --brand and --on-brand must be redefined together; only ${hasBrand ? '--brand' : '--on-brand'} is`);
  }
}
if (LIGHT['--brand'] === undefined) problems.push('light: --brand is not declared');
if (LIGHT['--on-brand'] === undefined) problems.push('light: --on-brand is not declared');

// ============================================================ outcome

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

const say = (mode, set) => CHECKS.slice(0, 3)
  .map(([, pick]) => contrast(...pick(set)).toFixed(1))
  .join(' / ');

// A green run must not read as "everything clears its floor" while two rows are under
// theirs by decision. The count is part of the pass line for that reason.
const pinned = Object.keys(EXCEPTIONS).length;

console.log(
  `OK — label/panel/track at ${say('light', LIGHT)} light and ${say('dark', DARK)} dark; ` +
  `${pinned} pinned exception${pinned === 1 ? '' : 's'} in dark, none worse than accepted; ` +
  `one dark palette, no indigo is left, nothing on a fill is hard-coded`
);
process.exit(0);
