#!/usr/bin/env node
/**
 * Viblyy — does the privacy policy people can actually read match the one in this repo?
 *
 * The policy exists twice: `docs/privacy.html` here, and a copy served by GitHub Pages
 * from the registry repo, which is the URL the settings page links to and the one a
 * store reviewer opens. Nothing connects them but a person remembering, and on
 * 2026-09-03 that failed inside a single day — the published copy was corrected while
 * the source was not, and then the source was corrected while the published copy was
 * not. Twice, in opposite directions.
 *
 * **`docs/privacy.html` is the source.** The copy in the registry repo is a deployment
 * of it and should never be edited directly.
 *
 * This is NOT part of the `verify-*` suite, and the distinction is deliberate. Those run
 * offline against stubs and gate every build; a check that reaches the network cannot do
 * that without making the gate depend on GitHub Pages being up. This one is run by hand,
 * and it is the last thing to run before a store submission: a policy that disagrees with
 * the extension's declared behaviour is the one inconsistency Google names as risking the
 * publisher account, not just the listing.
 *
 * Run:  node tools/check-published-privacy.mjs
 */

import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = dirname(dirname(fileURLToPath(import.meta.url)));
const SOURCE = join(ROOT, 'docs', 'privacy.html');
const PUBLISHED = 'https://elliotmarions.github.io/vibly-registry/privacy.html';

// Line endings differ between a checkout on Windows and what Pages serves, and that is
// not a difference anybody needs to hear about.
const normalise = text => text.replace(/\r\n/g, '\n').trimEnd();

const local = normalise(readFileSync(SOURCE, 'utf8'));
let published;

/*
  `process.exitCode` throughout, never `process.exit()`. Killing the process while the
  fetch's handle is still open aborts Node on Windows with a libuv assertion, and the
  shell then sees 127 instead of the 1 this script meant. A check whose exit code cannot
  be trusted is worse than no check, because sooner or later something runs it unattended.
*/
try {
  const res = await fetch(PUBLISHED, { cache: 'no-store' });
  if (res.ok) {
    published = normalise(await res.text());
  } else {
    console.error(`FAIL: ${PUBLISHED} answered ${res.status}`);
    console.error('      The settings page links there, and a reviewer will open it.');
    process.exitCode = 1;
  }
} catch (e) {
  console.error(`FAIL: could not reach ${PUBLISHED} — ${e?.message ?? e}`);
  process.exitCode = 1;
}

if (published === local) {
  console.log(`OK — the published policy matches docs/privacy.html (${local.split('\n').length} lines)`);
} else if (published !== undefined) {
  // Say WHERE they differ. "They differ" sends you to a diff tool; a line number and the
  // two versions of that line is usually the whole answer.
  const a = local.split('\n');
  const b = published.split('\n');

  console.error('FAIL: the published policy is not the one in this repo.');
  console.error(`      source:    ${SOURCE} (${a.length} lines)`);
  console.error(`      published: ${PUBLISHED} (${b.length} lines)`);

  let shown = 0;
  for (let i = 0; i < Math.max(a.length, b.length) && shown < 5; i++) {
    if (a[i] === b[i]) continue;
    console.error(`      line ${i + 1}:`);
    console.error(`        here:      ${a[i] ?? '(end of file)'}`);
    console.error(`        published: ${b[i] ?? '(end of file)'}`);
    shown++;
  }

  console.error('      Fix: copy docs/privacy.html into the registry repo and merge it there.');
  process.exitCode = 1;
}
