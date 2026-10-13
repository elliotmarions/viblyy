/**
 * The page that lists the services names the services the extension actually knows.
 *
 * The list has three homes and only one source. `extension/src/registry/providers.json`
 * is the source: the sensor matches against it and the settings page prints it. The store
 * description is forbidden from carrying it — listing brands there was read as keyword
 * spam and the submission was refused — so the listing points at viblyy.com instead, and
 * viblyy.com is this page. A page that is where a claim was sent to live, and that nothing
 * checks, is a claim that goes stale the first time a service is added.
 *
 * So this file compares the page against the registry in both directions: every service
 * the registry knows is on the page, and nothing on the page is a service the registry
 * does not know. The second half is the one worth having — an invented row costs nothing
 * to write, reads perfectly, and is a promise the extension will not keep.
 *
 * The domains are held too, against the match patterns rather than against a list here,
 * because a right name beside a wrong address sends the reader to a tab Viblyy is not
 * watching.
 *
 * COUNTS ARE NOT ASSERTED, and that is deliberate. Fifteen product names, thirteen
 * services, fourteen origins — three true numbers for one list, and the noun decides
 * which one is meant. verify-listing-claims.mjs already carries that lesson; this page
 * prints no number at all and therefore cannot get it wrong.
 *
 *   node tools/verify-works-with.mjs
 */

import { readFileSync, existsSync } from 'node:fs';

const url = p => new URL(p, import.meta.url);
const REGISTRY = JSON.parse(readFileSync(url('../extension/src/registry/providers.json'), 'utf8'));

const problems = [];
const PAGE = url('../site/works-with.html');

if (!existsSync(PAGE)) {
  problems.push('site/works-with.html is missing, and the store listing points at it');
} else {
  const html = readFileSync(PAGE, 'utf8');

  for (const kind of ['music', 'ai']) {
    const block = html.match(new RegExp(`<ul class="svc-list" data-kind="${kind}">([\\s\\S]*?)</ul>`));
    if (!block) {
      problems.push(`the page has no <ul class="svc-list" data-kind="${kind}">`);
      continue;
    }

    const rows = [...block[1].matchAll(/<li>\s*<b>([^<]+)<\/b>\s*<span>([^<]+)<\/span>/g)]
      .map(m => ({ label: m[1].trim(), domain: m[2].trim() }));

    const known = REGISTRY[kind] ?? [];
    const onPage = new Set(rows.map(r => r.label));

    for (const provider of known) {
      if (!onPage.has(provider.label)) {
        problems.push(`${kind}: the registry knows ${provider.label} and the page does not list it`);
      }
    }
    for (const row of rows) {
      const provider = known.find(p => p.label === row.label);
      if (!provider) {
        problems.push(`${kind}: the page lists ${row.label}, and the registry has no such service`);
        continue;
      }
      /*
        The address beside the name has to be one the sensor would actually match, and
        the comparison is per host and path rather than by substring: `tidal.com` is a
        substring of `listen.tidal.com` and a different site to a browser, so a substring
        test calls the wrong address right. Measured — it did, on the first run.
      */
      const addresses = (provider.match ?? []).map(m => m.replace(/^\*:\/\//, '').replace(/\/?\*?$/, ''));
      const shown = row.domain.replace(/^\*\./, '').replace(/\/$/, '');
      if (!addresses.some(a => a.replace(/^\*\./, '') === shown)) {
        problems.push(
          `${kind}: the page sends ${row.label} to ${row.domain}, and the sensor watches ` +
          `${addresses.join(', ')}`);
      }
    }
  }
}

/*
  Until 2026-10-13 the same list stood in one sentence on the landing page, under the demo,
  and this held it against the registry name by name. Since 1.1.0 a site outside the list
  is one "Allow" away, so the sentence says "anything that plays in Chrome" and the eight
  names read as a limit that is no longer there. It is now held the other way: it names
  none of them, so the list has one home on the site and cannot go stale in a second.
*/
const index = readFileSync(url('../site/index.html'), 'utf8');
const works = index.match(/<p class="works">([\s\S]*?)<\/p>/);
if (!works) {
  problems.push('index.html no longer carries the "Works with" sentence');
} else {
  for (const provider of REGISTRY.music ?? []) {
    if (works[1].includes(provider.label)) {
      problems.push(`the landing page's "Works with" sentence names ${provider.label}: it works with anything that plays, and the list lives on works-with.html`);
    }
  }
  // And it has to lead somewhere: an orphan page is a page Google finds late and a reader
  // never finds at all.
  if (!/href="works-with(\.html)?"/.test(index)) {
    problems.push('nothing on the landing page links to the list');
  }
}

if (problems.length) {
  console.error('verify-works-with: the list on the site is not the list in the registry\n');
  for (const p of problems) console.error(`  - ${p}`);
  process.exitCode = 1;
} else {
  const n = (REGISTRY.music ?? []).length + (REGISTRY.ai ?? []).length;
  console.log(`verify-works-with: ok — ${n} services on the page, each one the registry's, each at its own domain`);
}
