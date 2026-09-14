#!/usr/bin/env node
/**
 * Viblyy — does the privacy policy people can actually read match the one in this repo?
 *
 * **`docs/privacy.html` is the source.** What people read is `site/privacy.html` — the same
 * words set in the website's design — served at the address the settings page links to and
 * the store listing names. This check holds the second against the first over the network:
 * not what the repository says the site contains, but what the site actually answers with.
 *
 * It exists because remembering failed. On 2026-09-03 the source and the published copy
 * drifted apart inside a single day, in opposite directions — the published copy corrected
 * while the source was not, then the source corrected while the published copy was not.
 *
 * WHY IT IS STILL NEEDED now that both files live in this repository. Its sibling
 * `verify-site-privacy.mjs` holds site/privacy.html against docs/privacy.html offline, on
 * every build, and catches a change made to one and not the other. It cannot catch the
 * other half: a commit that is correct and never reaches the internet. Cloudflare builds on
 * every push to main and on 2026-09-13 it did not build at all, which nothing in the
 * repository could show. The gap between "correct in git" and "correct at the address a
 * reviewer opens" is what this measures, and only a request can measure it.
 *
 * WHAT IS COMPARED changed with the domain on 2026-09-14. The published copy used to be a
 * byte-for-byte duplicate of the source, so the check was a file comparison. It is now the
 * site's own page — the same policy inside a header, a footer and a stylesheet — so the
 * comparison is the policy itself: the source's <main> against the served page's
 * <article class="policy">, runs of whitespace collapsed, exactly the rule
 * verify-site-privacy.mjs applies. The site may wrap the policy in any design it likes. It
 * may not change a word, a link, or a date.
 *
 * THE ADDRESS IS NOT WRITTEN HERE. It is read out of `options.html`, because that link is
 * the thing being checked: a policy served correctly at an address nothing points to is not
 * a policy anybody reads. `verify-ui-copy.mjs` pins the literal there, which makes that file
 * the single place the address lives on the extension's side.
 *
 * This is NOT part of the `verify-*` suite, and the distinction is deliberate. Those run
 * offline against stubs and gate every build; a check that reaches the network cannot do
 * that without making the gate depend on the site being up. This one is run by hand, and it
 * is the last thing to run before a store submission: a policy that disagrees with the
 * extension's declared behaviour is the one inconsistency Google names as risking the
 * publisher account, not just the listing.
 *
 * Run:  node tools/check-published-privacy.mjs
 */

import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = dirname(dirname(fileURLToPath(import.meta.url)));
const SOURCE = join(ROOT, 'docs', 'privacy.html');
const OPTIONS = join(ROOT, 'extension', 'src', 'ui', 'options.html');

const collapse = s => s.replace(/\s+/g, ' ').trim();

/** The policy markup inside a wrapper, or null with a reason already printed. */
function policy(text, re, what) {
  const m = text.match(re);
  if (!m) {
    console.error(`FAIL: ${what} has no ${re.source.split('(')[0]}…> this check can read.`);
    console.error('      Either the markup moved or the page is not the page it should be.');
    process.exitCode = 1;
    return null;
  }
  return collapse(m[1]);
}

/*
  The address the settings page actually sends people to. Taken from the href rather than
  written out again here: two copies of a URL is how the last drift started.
*/
const link = readFileSync(OPTIONS, 'utf8')
  .match(/<a href="(https:\/\/[^"]*privacy[^"]*)"[^>]*>\s*Read the privacy policy/);

if (!link) {
  console.error('FAIL: options.html has no "Read the privacy policy" link with an https address.');
  console.error('      That link is a condition of being published — see verify-ui-copy.mjs.');
  process.exitCode = 1;
}

const PUBLISHED = link?.[1];
const local = policy(readFileSync(SOURCE, 'utf8'), /<main>([\s\S]*?)<\/main>/, SOURCE);
let served;

/*
  `process.exitCode` throughout, never `process.exit()`. Killing the process while the
  fetch's handle is still open aborts Node on Windows with a libuv assertion, and the
  shell then sees 127 instead of the 1 this script meant. A check whose exit code cannot
  be trusted is worse than no check, because sooner or later something runs it unattended.
*/
if (PUBLISHED && local != null) {
  try {
    const res = await fetch(PUBLISHED, { cache: 'no-store' });
    if (res.ok) {
      served = policy(await res.text(), /<article class="policy">([\s\S]*?)<\/article>/, PUBLISHED);
    } else {
      console.error(`FAIL: ${PUBLISHED} answered ${res.status}`);
      console.error('      The settings page links there, and a reviewer will open it.');
      process.exitCode = 1;
    }
  } catch (e) {
    console.error(`FAIL: could not reach ${PUBLISHED} — ${e?.message ?? e}`);
    console.error('      The settings page links there, and a reviewer will open it.');
    process.exitCode = 1;
  }
}

if (served != null && local != null) {
  if (served === local) {
    console.log(`OK — ${PUBLISHED} carries docs/privacy.html (${local.length} characters)`);
  } else {
    // Say WHERE they differ. "They differ" sends you to a diff tool; the first character
    // that differs, with enough either side to find it, is usually the whole answer.
    let i = 0;
    while (i < local.length && local[i] === served[i]) i++;
    const around = s => s.slice(Math.max(0, i - 70), i + 70);

    console.error('FAIL: the policy being served is not the one in this repo.');
    console.error(`      source:    ${SOURCE} (${local.length} characters)`);
    console.error(`      published: ${PUBLISHED} (${served.length} characters)`);
    console.error(`      source:    …${around(local)}…`);
    console.error(`      published: …${around(served)}…`);
    console.error('      If site/privacy.html already carries it — verify-site-privacy.mjs says so —');
    console.error('      then the site has not been deployed since the change. Check the build.');
    process.exitCode = 1;
  }
}
