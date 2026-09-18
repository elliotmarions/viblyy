/**
 * Tells the search engines that a page on viblyy.com has changed, once it has.
 *
 * IndexNow is one POST that Bing, Yandex, Seznam, Naver and Yep share between them, and
 * Bing is the index ChatGPT's search reads. Without it a changed page waits for the next
 * crawl, which for a site this new can be weeks; with it Bing usually has it within a day.
 *
 * The key is the file site/<key>.txt. Anyone can read it — that is how the engines check
 * that whoever sent the POST controls the site — so it is not a secret and lives in the
 * repository like the rest of the site.
 *
 * THE POST WAITS FOR THE DEPLOY. Cloudflare builds main on its own after a push, and a
 * ping that lands before the build is done sends the crawler to the old page, which it
 * then has no reason to fetch again. So each page is fetched until the live copy is the
 * file in this checkout byte for byte — the assets are served unchanged, which is what
 * makes that comparison possible — and nothing is sent until every one of them is.
 *
 *   node tools/indexnow.mjs site/index.html site/support.html   the pages that changed
 *   node tools/indexnow.mjs --all                               every page in the sitemap
 *   add --dry-run to wait and print without sending
 */

import { readdirSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const HOST = 'viblyy.com';
const ORIGIN = `https://${HOST}`;
const SITE = new URL('../site/', import.meta.url);
const WAIT_MS = 10 * 60 * 1000;
const EVERY_MS = 15 * 1000;

const args = process.argv.slice(2);
const dryRun = args.includes('--dry-run');
const all = args.includes('--all');

const keyFiles = readdirSync(fileURLToPath(SITE)).filter(f => /^[0-9a-f]{32}\.txt$/.test(f));
if (keyFiles.length !== 1) {
  console.error(`indexnow: expected one key file in site/, found ${keyFiles.length}`);
  process.exit(1);
}
const key = keyFiles[0].replace(/\.txt$/, '');

/** The address a page is served at — the same rule as verify-site-seo.mjs. */
const addressOf = file => (file === 'index.html' ? `${ORIGIN}/` : `${ORIGIN}/${file.replace(/\.html$/, '')}`);

const files = all
  ? readdirSync(fileURLToPath(SITE)).filter(f => f.endsWith('.html'))
  : args.filter(a => !a.startsWith('--')).map(a => a.replace(/^site\//, '')).filter(f => f.endsWith('.html'));

if (!files.length) {
  console.log('indexnow: no pages changed, nothing to send');
  process.exit(0);
}

const expected = new Map(files.map(f => [addressOf(f), readFileSync(new URL(f, SITE), 'utf8')]));
expected.set(`${ORIGIN}/${key}.txt`, key);

const sleep = ms => new Promise(r => setTimeout(r, ms));
const deadline = Date.now() + WAIT_MS;
const waiting = new Set(expected.keys());

while (waiting.size) {
  for (const address of [...waiting]) {
    try {
      const res = await fetch(`${address}${address.includes('?') ? '&' : '?'}indexnow=${Date.now()}`, { cache: 'no-store' });
      if (res.ok && (await res.text()) === expected.get(address)) waiting.delete(address);
    } catch {
      // a failed fetch is a page not live yet; the deadline decides when to give up
    }
  }
  if (!waiting.size) break;
  if (Date.now() > deadline) {
    console.error(`indexnow: not live after ${WAIT_MS / 60000} minutes, nothing sent:`);
    for (const a of waiting) console.error(`  - ${a}`);
    process.exit(1);
  }
  await sleep(EVERY_MS);
}

const urlList = [...expected.keys()].filter(a => !a.endsWith(`${key}.txt`));
console.log(`indexnow: live — ${urlList.join(', ')}`);

if (dryRun) {
  console.log('indexnow: --dry-run, not sent');
  process.exit(0);
}

const res = await fetch('https://api.indexnow.org/indexnow', {
  method: 'POST',
  headers: { 'content-type': 'application/json; charset=utf-8' },
  body: JSON.stringify({ host: HOST, key, keyLocation: `${ORIGIN}/${key}.txt`, urlList }),
});

// 200 is accepted, 202 is accepted with the key still being checked — the normal answer
// the first time a key is used. Anything else is worth failing the run over.
if (res.status === 200 || res.status === 202) {
  console.log(`indexnow: sent ${urlList.length} page(s), ${res.status}`);
} else {
  console.error(`indexnow: ${res.status} ${await res.text()}`);
  process.exit(1);
}
