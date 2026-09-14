#!/usr/bin/env node
/**
 * Viblyy — the website's privacy page says what the policy says, word for word.
 *
 * The policy now exists three times. `docs/privacy.html` is the source. The copy GitHub
 * Pages serves from the registry repo is what the settings page and the store link to,
 * and `check-published-privacy.mjs` holds that one — over the network, so outside the
 * gate. `site/privacy.html` is the third: the same text set in the website's design.
 *
 * The third is in this repo, so unlike the second it can be held offline, and it is.
 * What is compared is the markup inside the policy — the source's <main> against the
 * site's <article class="policy"> — with runs of whitespace collapsed, because
 * indentation is not a claim. The site may wrap the article in any header, footer and
 * style it likes. It may not change a word, a link, or a date.
 *
 * So a change to the policy is a change to two files in one commit, and this is what
 * fails when only one of them moved.
 *
 *   node tools/verify-site-privacy.mjs
 */

import { readFileSync } from 'node:fs';

const read = p => readFileSync(new URL(p, import.meta.url), 'utf8');
const collapse = s => s.replace(/\s+/g, ' ').trim();

const problems = [];

function inner(text, re, what) {
  const m = text.match(re);
  if (!m) { problems.push(`${what} has no ${re.source.split('[')[0]}…> this file can read`); return null; }
  return collapse(m[1]);
}

const source = inner(read('../docs/privacy.html'), /<main>([\s\S]*?)<\/main>/, 'docs/privacy.html');
const site = inner(read('../site/privacy.html'),
  /<article class="policy">([\s\S]*?)<\/article>/, 'site/privacy.html');

if (source != null && site != null && source !== site) {
  // Say WHERE: the first character that differs, with enough either side to find it.
  let i = 0;
  while (i < source.length && source[i] === site[i]) i++;
  const around = s => s.slice(Math.max(0, i - 60), i + 60);
  problems.push(
    'site/privacy.html does not carry the policy in docs/privacy.html:\n' +
    `        source: …${around(source)}…\n` +
    `        site:   …${around(site)}…\n` +
    '        Copy the <main> of docs/privacy.html into the site\'s <article class="policy">.');
}

if (problems.length) {
  console.error('verify-site-privacy: the website\'s policy is not the policy\n');
  for (const p of problems) console.error(`  - ${p}`);
  process.exitCode = 1;
} else {
  console.log(`verify-site-privacy: ok — site/privacy.html carries docs/privacy.html (${source.length} characters)`);
}
