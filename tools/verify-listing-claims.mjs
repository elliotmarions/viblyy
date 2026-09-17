#!/usr/bin/env node
/**
 * Viblyy — the store listing says what the extension does, measured rather than believed.
 *
 * docs/store-listing.md is not notes. Every line of it is pasted into the developer
 * dashboard, and Google treats a disagreement between the listing, the privacy policy and
 * the extension's actual behaviour as a policy violation that can reach the publisher
 * account rather than just the listing. That makes it the one document in the repo with
 * the same standing as code and, until this file, the only one with nothing checking it:
 * `grep -rln store-listing tools/` returned nothing, and three false claims survived a
 * pass whose whole purpose was to remove false claims.
 *
 * WHAT SURVIVED, and why each needed a machine rather than a reader.
 *
 * "Install it, allow the services you use" described a consent step that does not exist.
 * All fourteen origins are required `host_permissions`, granted at installation; the
 * field that let a person add one of their own went with the wildcard optional permission
 * before the first submission. The same sentence had already been removed from the README
 * and from the privacy policy, twice, and grew back here — which is what an unchecked
 * document does.
 *
 * "Fourteen named sites — the services listed above" put THREE different counts in one
 * clause, and the reader is the one who finds out:
 *
 *   15  product names in the description   Claude, Claude Code and Cowork are three
 *                                          products sharing claude.ai
 *   14  origins in host_permissions        Bandcamp holds two — albums play on artist
 *                                          subdomains, hence *.bandcamp.com
 *   13  services on the settings page      which is what "13 supported" prints
 *
 * None of the three is wrong; the noun decides which one is meant. `origins` is exact,
 * `sites` and `services` are not, and the version of the sentence that got it right was
 * eighty lines further down in the same file.
 *
 * So the rules below are literal about vocabulary on purpose, in the same spirit as
 * verify-ui-copy.mjs: this is not refactorable prose. Changing one of these words changes
 * a claim made to a regulator, and it should take a deliberate edit here rather than
 * happening as a side effect of tidying a sentence.
 *
 * Offline, like the rest of the gate — everything it compares is in the repo. The two
 * checks that reach the network are the published copies, and they are check-* by
 * convention and run outside it.
 *
 *   node tools/verify-listing-claims.mjs
 */

import { readFileSync } from 'node:fs';

const url = p => new URL(p, import.meta.url);
const read = p => readFileSync(url(p), 'utf8');

const manifest = JSON.parse(read('../extension/manifest.json'));
const registry = JSON.parse(read('../extension/src/registry/providers.json'));
const listing = read('../docs/store-listing.md');
const readme = read('../README.md');
const optionsJs = read('../extension/src/ui/options.js');
const optionsHtml = read('../extension/src/ui/options.html');

const problems = [];

// ------------------------------------------------------------ the three counts

const ORIGINS = manifest.host_permissions.length;

/**
 * The number the settings page prints, read out of the page rather than written here a
 * second time. `CATALOG_SERVICES` is the length of the catalogue, so the catalogue is
 * counted the way options.js counts it: entries, not origins — an entry with an `also`
 * is still one service.
 */
const SERVICES = (() => {
  const block = optionsJs.match(/const CATALOG = \{[\s\S]*?\n\};/);
  if (!block) {
    problems.push('options.js no longer has a `const CATALOG = { … };` this file can read');
    return null;
  }
  // Every entry is one `{ id: … }`, on its own line, in both groups.
  return (block[0].match(/\{\s*id:/g) ?? []).length;
})();

const NUMBER_WORDS = {
  ten: 10, eleven: 11, twelve: 12, thirteen: 13, fourteen: 14, fifteen: 15,
  sixteen: 16, seventeen: 17, eighteen: 18, nineteen: 19, twenty: 20,
};

const wordFor = n => Object.keys(NUMBER_WORDS).find(w => NUMBER_WORDS[w] === n) ?? String(n);

/** Every `<number word> <noun>` in a document, with the line it sits on. */
function claims(text, noun) {
  const out = [];
  const re = new RegExp(`\\b(${Object.keys(NUMBER_WORDS).join('|')})\\s+(?:named\\s+)?${noun}\\b`, 'gi');
  for (const [i, line] of text.split('\n').entries()) {
    for (const m of line.matchAll(re)) {
      out.push({ line: i + 1, word: m[1].toLowerCase(), text: line.trim() });
    }
  }
  return out;
}

const DOCS = [['docs/store-listing.md', listing], ['README.md', readme],
              ['extension/src/ui/options.html', optionsHtml]];

for (const [name, text] of DOCS) {
  for (const c of claims(text, 'origins')) {
    if (NUMBER_WORDS[c.word] !== ORIGINS) {
      problems.push(
        `${name}:${c.line} claims ${c.word} origins; the manifest has ${ORIGINS} ` +
        `(say "${wordFor(ORIGINS)}")`);
    }
  }

  if (SERVICES != null) {
    for (const c of claims(text, 'services')) {
      if (NUMBER_WORDS[c.word] !== SERVICES) {
        problems.push(
          `${name}:${c.line} claims ${c.word} services; the settings page prints ` +
          `${SERVICES} (say "${wordFor(SERVICES)}")`);
      }
    }
  }

  /*
    The noun that cannot be checked, because it does not name one of the three counts.
    "Sites" reads as origins to a reviewer and as services to a user, and the two numbers
    differ by exactly the Bandcamp subdomain — so the word hides a discrepancy instead of
    stating one.
  */
  for (const c of claims(text, 'sites')) {
    problems.push(
      `${name}:${c.line} counts "sites", which is ambiguous between ${ORIGINS} origins ` +
      `and ${SERVICES} services — name whichever is meant\n        ${c.text}`);
  }
}

// ------------------------------------------------------------ the detailed description

/** The block that is pasted into the dashboard, and nothing else from the file. */
const description = (() => {
  const start = listing.indexOf('### Detailed description');
  if (start < 0) { problems.push('docs/store-listing.md has no "### Detailed description"'); return ''; }
  const rest = listing.slice(start);
  const end = rest.indexOf('\n---');
  return (end < 0 ? rest : rest.slice(0, end))
    .split('\n').filter(l => l.startsWith('>')).map(l => l.replace(/^>\s?/, '')).join('\n');
})();

/**
 * A consent step the extension does not have.
 *
 * Lifts by itself the day the manifest grows `optional_host_permissions` — the promise
 * becomes true then, and a rule that has to be remembered to be deleted is a rule that
 * outlives its reason. v1.1 gets the field back and this check stands down with it.
 */
if (!manifest.optional_host_permissions) {
  const forbidden = [
    /\ballow the services\b/i,
    /\bservices you allow\b/i,
    /\byou allow\b/i,
    /\bapprove each\b/i,
    /\badd (?:a |your own )?site\b/i,
  ];
  for (const re of forbidden) {
    const hit = description.match(re);
    if (hit) {
      problems.push(
        `the description offers a choice the user is never given — "${hit[0]}".\n` +
        '        Every host permission is required and granted at installation, and the\n' +
        '        field for adding one is parked until optional_host_permissions returns.');
    }
  }
}

// ------------------------------------------------------------ no list of names

/**
 * The description names no services.
 *
 * It used to be the other way round: this section required an "AI:" and a "Music:" line
 * naming every provider in the registry, on the reasoning that a service nobody is told
 * about is one nobody uses. Submitting 1.0.4 on 2026-09-14 was refused for exactly those
 * two lines — the store's keyword-spam policy reads a run of brand names as keyword
 * stuffing, whatever the reason for it. The list lives on viblyy.com and on the settings
 * page, where it is information rather than a listing.
 *
 * One name in passing is not a list, so the rule counts distinct names and allows one.
 * Matched on word boundaries, case-sensitively, so "claude.ai" in an address would count
 * but the word "tidal" in a sentence would not.
 */
const labels = [...registry.ai, ...registry.music].map(p => p.label ?? p.id);
const escape = s => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
const named = [...new Set(labels)].filter(l => new RegExp(`\\b${escape(l)}\\b`).test(description));

if (named.length > 1) {
  problems.push(
    `the description names ${named.length} services (${named.join(', ')}) — the store ` +
    'refused 1.0.4 for a list of brands; point to viblyy.com instead');
}

// ------------------------------------------------------------ the short description

/**
 * One sentence, in two places, and Chrome shows the manifest's copy on the extensions
 * page while the store shows the listing's. A user who reads both should not find two
 * products.
 */
const shortRow = listing.match(/\|\s*\*\*Short description\*\*\s*\|\s*(.+?)\s*\|/);
if (!shortRow) {
  problems.push('docs/store-listing.md has no "Short description" row this file can read');
} else if (shortRow[1] !== manifest.description) {
  problems.push(
    'the listing\'s short description is not the manifest\'s:\n' +
    `        listing:  ${shortRow[1]}\n` +
    `        manifest: ${manifest.description}`);
}

// Google's limit, and being under it is not the same as having checked.
if (manifest.description.length > 132) {
  problems.push(`the manifest description is ${manifest.description.length} characters, over the 132 the store allows`);
}

// ------------------------------------------------------------ the name

/**
 * The name is in two places and only one of them is the product.
 *
 * `manifest.name` is what the store prints, at the top of the listing and in every search
 * result it appears in; the row in docs/store-listing.md is what gets reviewed before it
 * is submitted. Nothing held them together until the name stopped being the bare word
 * "Viblyy", and a document describing a different name than the one being shipped is the
 * exact failure this whole file exists for.
 *
 * Two limits come with it. Forty-five characters is what the store shows before it cuts,
 * and a name that is cut mid-word is worse than a shorter one. And the keyword-spam rule
 * that refused 1.0.4 applies to the name at least as hard as to the description: a
 * descriptor is a name saying what the thing does; a run of brands is a list.
 *
 * `short_name` is the other half. Chrome falls back to it where the full name will not
 * fit — the extensions page, the toolbar — so a descriptive name without one puts the
 * descriptor in places built for a word.
 */
const nameRow = listing.match(/\|\s*\*\*Name\*\*\s*\|\s*(.+?)\s*\|/);
if (!nameRow) {
  problems.push('docs/store-listing.md has no "Name" row this file can read');
} else if (nameRow[1] !== manifest.name) {
  problems.push(
    'the name in the listing is not the name in the manifest:\n' +
    `        listing:  ${nameRow[1]}\n` +
    `        manifest: ${manifest.name}`);
}

if (manifest.name.length > 45) {
  problems.push(`the name is ${manifest.name.length} characters; the store shows 45 before it cuts`);
}

const namedInName = [...new Set(labels)].filter(
  // Doubled on purpose: a single backslash-b inside a template literal is the backspace
  // character, and a regex built out of one matches nothing at all. Same as line 191.
  l => new RegExp(`\\b${escape(l)}\\b`).test(manifest.name));
if (namedInName.length > 1) {
  problems.push(
    `the name lists ${namedInName.length} services (${namedInName.join(', ')}) — the store ` +
    'refused 1.0.4 for a list of brands, and the name is the most visible place to repeat that');
}

if (manifest.name.length > 12 && !manifest.short_name) {
  problems.push(
    `the name is ${manifest.name.length} characters and there is no short_name; Chrome needs ` +
    'one where the full name does not fit');
}
if (manifest.short_name && manifest.short_name.length > 12) {
  problems.push(`short_name is ${manifest.short_name.length} characters, over the 12 Chrome allows`);
}

// ------------------------------------------------------------

if (problems.length) {
  console.error('verify-listing-claims: the listing does not describe this extension\n');
  for (const p of problems) console.error(`  - ${p}`);
  process.exitCode = 1;
} else {
  console.log(
    `verify-listing-claims: ok — ${ORIGINS} origins, ${SERVICES} services, ` +
    `${named.length} service names in the description`);
}
