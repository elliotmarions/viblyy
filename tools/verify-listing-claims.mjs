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

// ------------------------------------------------------------ the names advertised

const labels = [...registry.ai, ...registry.music].map(p => p.label ?? p.id);

/** The service names the description promises, off the two lines that list them. */
const advertised = ['AI', 'Music'].flatMap(kind => {
  const m = description.match(new RegExp(`^${kind}:\\s*([^\\n]*(?:\\n(?!\\n)[^\\n]*)*)`, 'm'));
  if (!m) { problems.push(`the description has no "${kind}:" line listing services`); return []; }
  return m[1].replace(/—.*$/s, '').split(/,|\band\b/)
    .map(s => s.replace(/[.\s]+$/, '').trim()).filter(Boolean);
});

/* Loose in both directions on purpose: the listing says "Microsoft Copilot" where the
   registry label is "Copilot", and a listing that has to repeat an internal label
   word-for-word is a listing written for the code rather than for a reader. */
const relates = (a, b) => {
  const x = a.toLowerCase(), y = b.toLowerCase();
  return x === y || x.includes(y) || y.includes(x);
};

for (const name of advertised) {
  if (!labels.some(l => relates(name, l))) {
    problems.push(`the description advertises "${name}", which is not a provider in the registry`);
  }
}

for (const label of labels) {
  if (!advertised.some(name => relates(name, label))) {
    problems.push(
      `the registry supports "${label}" and the description never mentions it — ` +
      'a service nobody is told about is one nobody uses');
  }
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

// ------------------------------------------------------------

if (problems.length) {
  console.error('verify-listing-claims: the listing does not describe this extension\n');
  for (const p of problems) console.error(`  - ${p}`);
  process.exitCode = 1;
} else {
  console.log(
    `verify-listing-claims: ok — ${ORIGINS} origins, ${SERVICES} services, ` +
    `${advertised.length} names advertised, all of them in the registry`);
}
