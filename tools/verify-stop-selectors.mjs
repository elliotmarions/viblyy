/**
 * Checks that each tier 2 provider's stop button selector matches the markup that was
 * actually measured on the page.
 *
 * This is the layer `verify-stop-settle.mjs` stubs away. That test asks whether the
 * watcher reacts once the button is up, and it answers with a `querySelector` that
 * compares the selector to itself — `sel === config.dom.stopButton`. A selector that
 * matches nothing on the real page passes it every time.
 *
 * The failure that produced this file, measured on Cowork 2026-08-27: the registry
 * asked for `button[data-testid="chat-input-stop"]` and the button carries no
 * `data-testid` at all. Under tier 2 there is no network signal to fall back on, and
 * Cowork's `confirmWithinMs: 0` means no undo either — so the completion signal simply
 * disappeared. The music went up on send and never came down again, for the whole life
 * of the tab, with `sent: enter` still in the console looking healthy.
 *
 * A fixture is a measurement, not a guess. Providers without one are reported as
 * unmeasured and are NOT asserted — a fabricated fixture would turn this test into a
 * copy of the registry that agrees with itself, which is the very thing that let the
 * fault through.
 *
 *   node tools/verify-stop-selectors.mjs
 */

import { readFileSync } from 'node:fs';

const problems = [];
const url = p => new URL(p, import.meta.url);
const registry = JSON.parse(readFileSync(url('../extension/src/registry/providers.json'), 'utf8'));

/**
 * Stop buttons as they were found on the page, attribute for attribute.
 *
 * `at` is the day it was read off a live turn. Anything not measured is absent rather
 * than approximated.
 */
const FIXTURES = {
  cowork: {
    at: '2026-08-27',
    how: 'read off a live turn in the page console while the answer was being written',
    tag: 'button',
    attrs: {
      'type': 'button',
      'data-cds': 'Button',
      'data-cds-icon-only': '',
      'data-cds-ghost': '',
      'class': 'cds-reset group/btn relative isolate inline-flex shrink-0 items-center justify-center gap-1.5 whitespace-nowrap select-none cursor-[var(--cds-cursor-interactive)] aria-disabled:cursor-default data-[disabled]:cursor-default border-0 outline-none focus-visible:outline-hidden [&[data-initial-focus]:focus]:outline-hidden rounded h-control font-sans text-body [&:disabled:not([aria-busy])]:opacity-disabled disabled:pointer-events-none transition-shadow duration-fast text-primary font-normal aria-pressed:text-accent focus-visible:shadow-focus [&[data-initial-focus]:focus]:shadow-focus aspect-square w-control px-0',
      'aria-label': 'Stop response',
      // Generated per render — `_r_p2_` on the turn that was measured. Never selectable.
      'id': '_r_p2_',
      'data-trigger-disabled': '',
    },
    // Seven anonymous divs up to the composer, not one carrying a data-testid. There is
    // no structural anchor to hang a selector on, which is why the label is the handle.
    ancestors: 'button < div < div < div < div < div < div',
  },
};

// ------------------------------------------------------------ a small matcher

/**
 * Matches `tag[attr="value"]`, `tag[attr]` and `tag[attr*="value"]`, and refuses
 * everything else out loud.
 *
 * Refusing is the point. A matcher that silently returns false on a selector shape it
 * does not understand reports every provider as broken; one that silently returns true
 * reports none. Both are worse than stopping.
 */
function matches(selector, fixture) {
  const m = /^([a-z]+)((?:\[[^\]]+\])*)$/i.exec(selector.trim());
  if (!m) throw new Error(`the matcher does not understand the selector ${selector}`);

  const [, tag, rest] = m;
  if (tag.toLowerCase() !== fixture.tag.toLowerCase()) return false;

  for (const clause of rest.match(/\[[^\]]+\]/g) ?? []) {
    const body = clause.slice(1, -1);
    const eq = /^([A-Za-z0-9_:-]+)(\*?=)"([^"]*)"$/.exec(body);
    const bare = /^([A-Za-z0-9_:-]+)$/.exec(body);

    if (bare) {
      if (!(bare[1] in fixture.attrs)) return false;
      continue;
    }
    if (!eq) throw new Error(`the matcher does not understand the clause ${clause} in ${selector}`);

    const [, name, op, value] = eq;
    if (!(name in fixture.attrs)) return false;
    const actual = fixture.attrs[name];
    if (op === '=' && actual !== value) return false;
    if (op === '*=' && !actual.includes(value)) return false;
  }
  return true;
}

// ------------------------------------------------------------ the check

const tier2 = (registry.ai ?? []).filter(p => p.completion === 'dom');
if (!tier2.length) problems.push('no provider has completion "dom" — this test has nothing to guard');

const unmeasured = [];

for (const provider of tier2) {
  const selector = provider.dom?.stopButton;
  if (!selector) {
    problems.push(`${provider.id} has completion "dom" but no dom.stopButton — tier 2 has no signal at all`);
    continue;
  }

  // A bare tag selector matches every button on the page, which is not detection but
  // noise wearing its clothes. It would also turn this test green without fixing
  // anything, so it is refused before the fixture is consulted.
  if (!selector.includes('[')) {
    problems.push(`${provider.id}: dom.stopButton is ${selector}, with no attribute to tell that button from any other on the page`);
    continue;
  }

  const fixture = FIXTURES[provider.id];
  if (!fixture) { unmeasured.push(provider.id); continue; }

  if (!matches(selector, fixture)) {
    const has = Object.keys(fixture.attrs).join(', ');
    problems.push(
      `${provider.id}: the registry asks for ${selector}, and the button measured ` +
      `${fixture.at} does not match it.\n` +
      `      the element is <${fixture.tag}> with: ${has}\n` +
      `      aria-label = ${JSON.stringify(fixture.attrs['aria-label'] ?? null)}\n` +
      `      data-testid = ${JSON.stringify(fixture.attrs['data-testid'] ?? null)}\n` +
      `      ancestors: ${fixture.ancestors}`);
  }
}

// ------------------------------------------------------------ report

if (unmeasured.length) {
  console.log(`unmeasured, not asserted: ${unmeasured.join(', ')}`);
}

if (problems.length) {
  console.error('verify-stop-selectors: FAIL');
  for (const p of problems) console.error(`  - ${p}`);
  process.exit(1);
}

console.log(`verify-stop-selectors: ok (${tier2.length - unmeasured.length} of ${tier2.length} tier 2 providers measured)`);
