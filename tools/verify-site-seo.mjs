/**
 * What a search engine is told about the website, held against what the website is.
 *
 * The site is served from three hostnames — viblyy.com, www.viblyy.com and the
 * workers.dev address the deploy is checked on — and every page answers on two paths,
 * `/privacy` and `/privacy.html`. That is six addresses for one page, all of them 200,
 * and nothing in the markup said which one is the page. A canonical link is what says it,
 * and this file is what keeps one on every page and pointing at the right address.
 *
 * The other half is the sitemap, which is the piece that rots: a page added to site/ and
 * forgotten here is a page Google finds late or not at all, and a page removed from site/
 * and left in the sitemap is a 404 offered to a crawler. The list is therefore compared
 * against the directory rather than read.
 *
 * NO RATINGS AND NO REVIEWS IN THE STRUCTURED DATA. An extension with no ratings yet that
 * claims stars in its JSON-LD is inventing them, which is a fabricated review whatever the
 * intent, and Google removes the rich result and the trust with it. The check is here
 * because the fields are easy to add and impossible to see once added.
 *
 *   node tools/verify-site-seo.mjs
 */

import { readdirSync, readFileSync, existsSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const url = p => new URL(p, import.meta.url);
const SITE = url('../site/');
const ORIGIN = 'https://viblyy.com';

const problems = [];
const read = name => readFileSync(new URL(name, SITE), 'utf8');

const pages = readdirSync(fileURLToPath(SITE)).filter(f => f.endsWith('.html')).sort();
if (!pages.length) problems.push('no pages in site/');

/** The address a page is served at: index is the root, the rest drop the extension. */
const addressOf = file => (file === 'index.html' ? `${ORIGIN}/` : `${ORIGIN}/${file.replace(/\.html$/, '')}`);

const titles = new Map();
const descriptions = new Map();

for (const file of pages) {
  const html = read(file);
  const want = addressOf(file);
  const at = what => `${file}: ${what}`;

  const one = (re, what) => {
    const all = [...html.matchAll(re)];
    if (all.length !== 1) {
      problems.push(at(`has ${all.length} ${what}, expected 1`));
      return null;
    }
    return all[0][1];
  };

  // ---- the address of the page
  const canonical = one(/<link rel="canonical" href="([^"]+)"/g, 'canonical links');
  if (canonical && canonical !== want) {
    problems.push(at(`the canonical says ${canonical}, and the page is served at ${want}`));
  }

  // ---- what is offered to a search result, and to a shared link
  const title = one(/<title>([^<]+)<\/title>/g, 'titles');
  const description = one(/<meta name="description" content="([^"]+)"/g, 'descriptions');

  if (title) {
    if (title.length > 65) problems.push(at(`the title is ${title.length} characters — Google shows about 60`));
    if (titles.has(title)) problems.push(at(`the title is the same as ${titles.get(title)}`));
    titles.set(title, file);
  }
  if (description) {
    if (description.length < 50 || description.length > 160) {
      problems.push(at(`the description is ${description.length} characters, and the useful range is 50–160`));
    }
    if (descriptions.has(description)) problems.push(at(`the description is the same as ${descriptions.get(description)}`));
    descriptions.set(description, file);
  }

  // ---- the card a shared link turns into
  const og = Object.fromEntries(
    [...html.matchAll(/<meta property="og:([a-z_:]+)" content="([^"]*)"/g)].map(m => [m[1], m[2]]),
  );
  for (const key of ['type', 'site_name', 'url', 'title', 'description']) {
    if (!og[key]) problems.push(at(`no og:${key}`));
  }
  if (og.url && og.url !== want) problems.push(at(`og:url says ${og.url}, and the page is served at ${want}`));
  // The card repeats the page, so a card that disagrees with the page is one of them wrong.
  if (og.title && title && og.title !== title) problems.push(at('og:title and <title> say different things'));
  if (og.description && description && og.description !== description) {
    problems.push(at('og:description and the meta description say different things'));
  }
  if (!/<meta name="twitter:card" content="/.test(html)) problems.push(at('no twitter:card'));
}

// ------------------------------------------------------------ robots and the sitemap

if (!existsSync(new URL('robots.txt', SITE))) {
  problems.push('site/robots.txt is missing');
} else {
  const robots = read('robots.txt');
  if (!robots.includes(`Sitemap: ${ORIGIN}/sitemap.xml`)) {
    problems.push('site/robots.txt does not name the sitemap');
  }
  if (/^Disallow: \/$/m.test(robots)) {
    problems.push('site/robots.txt disallows the whole site');
  }
}

if (!existsSync(new URL('sitemap.xml', SITE))) {
  problems.push('site/sitemap.xml is missing');
} else {
  const listed = [...read('sitemap.xml').matchAll(/<loc>([^<]+)<\/loc>/g)].map(m => m[1]).sort();
  // A page that asks not to be indexed — the sign-in page, which is only for people sent
  // there by the app — stays out: a sitemap that offers a page the page itself refuses is
  // two instructions that disagree.
  const hidden = new Set(pages.filter(f => /<meta name="robots" content="[^"]*noindex/.test(read(f))).map(addressOf));
  const expected = pages.map(addressOf).filter(u => !hidden.has(u)).sort();

  for (const missing of expected.filter(u => !listed.includes(u))) {
    problems.push(`sitemap.xml does not list ${missing}, which site/ serves`);
  }
  for (const extra of listed.filter(u => !expected.includes(u))) {
    problems.push(hidden.has(extra)
      ? `sitemap.xml lists ${extra}, which asks not to be indexed`
      : `sitemap.xml lists ${extra}, and site/ has no such page`);
  }
}

// ------------------------------------------------------------ the questions people search for

/*
  The support page is twelve questions, and each one is a sentence somebody types into
  Google — "my music plays in the spotify app", "it gets quiet at the wrong moment". A
  <summary> is not a heading, so until now the page offered one h1, one h2 and twelve
  passages of unmarked text; a heading each is what lets the answer be found on its own
  rather than as part of a page about support in general.

  The ids are the other half of the same thing: an answer that cannot be linked to cannot
  be sent to anyone, and the page already relies on one of them — the script opens
  whichever question the hash names.
*/
const support = read('support.html');
const questions = [...support.matchAll(/<details class="qa"([^>]*)>\s*<summary>([\s\S]*?)<\/summary>/g)];

if (!questions.length) problems.push('support.html: no questions found');

const ids = new Set();
for (const [, attrs, summary] of questions) {
  const id = attrs.match(/id="([^"]+)"/)?.[1];
  const heading = summary.match(/<h3[^>]*>([\s\S]*?)<\/h3>/);
  const asked = (heading?.[1] ?? summary).replace(/<[^>]*>/g, '').replace(/\s+/g, ' ').trim();

  if (!id) {
    problems.push(`support.html: "${asked}" has no id, so nothing can link to it`);
  } else if (ids.has(id)) {
    problems.push(`support.html: two questions share the id "${id}"`);
  } else {
    ids.add(id);
  }

  if (!heading) {
    problems.push(`support.html: "${asked}" is not a heading — a <summary> on its own is not one`);
  }
}

// An anchor that points at nothing is a dead link on the page and a dead end for a crawler.
for (const page of pages) {
  const html = read(page);
  const targets = new Set([...html.matchAll(/\bid="([^"]+)"/g)].map(m => m[1]));
  for (const [, href] of html.matchAll(/href="#([^"]+)"/g)) {
    if (!targets.has(href)) problems.push(`${page}: links to #${href}, which is nowhere on the page`);
  }
}

// ------------------------------------------------------------ the structured data

const index = read('index.html');
const blocks = [...index.matchAll(/<script type="application\/ld\+json">([\s\S]*?)<\/script>/g)].map(m => m[1]);
if (!blocks.length) {
  problems.push('index.html carries no JSON-LD');
} else {
  for (const raw of blocks) {
    let data;
    try {
      data = JSON.parse(raw);
    } catch (e) {
      problems.push(`the JSON-LD in index.html does not parse: ${e.message}`);
      continue;
    }
    const flat = JSON.stringify(data);
    if (!/"@type":\s*"SoftwareApplication"/.test(flat)) {
      problems.push('the JSON-LD does not describe a SoftwareApplication');
    }
    if (/aggregateRating|"review"|"ratingValue"/i.test(flat)) {
      problems.push('the JSON-LD claims ratings or reviews — Viblyy has none, and inventing them is a fabricated review');
    }
    if (!flat.includes(ORIGIN)) {
      problems.push('the JSON-LD does not name the site it describes');
    }
  }
}

// ------------------------------------------------------------ outcome

if (problems.length) {
  console.error('verify-site-seo: the site does not say what it is\n');
  for (const p of problems) console.error(`  - ${p}`);
  process.exitCode = 1;
} else {
  console.log(`verify-site-seo: ok — ${pages.length} pages, each with its own address, title, description and card`);
}
