#!/usr/bin/env node
/**
 * Viblyy — the site answers the registry with the header that makes it fetchable.
 *
 * `viblyy.com` is not in `host_permissions` and is meant to stay out of it: the granted
 * domains are the services Viblyy reaches into, and the settings page shows them as the
 * whole of its reach. Adding one for the sake of a header would widen that list and make
 * the page say something less true.
 *
 * The price of leaving it out is that the service worker's twice-daily fetch is an ordinary
 * cross-origin request, and an ordinary cross-origin request needs
 * `Access-Control-Allow-Origin`. GitHub Pages sent it on every response, so for six weeks
 * nothing had to know this. Cloudflare does not, so `worker/index.js` sets it on that one
 * path — and a header set in code is a header someone can delete while tidying.
 *
 * WHAT THE FAILURE LOOKS LIKE IF NOBODY CHECKS, which is why this file exists rather than a
 * note in a document: every installation goes on working, on the registry bundled with it,
 * and never takes another update. `refreshNow()` returns a result object instead of
 * throwing, the event buffer gets `registry-update-failed`, and the user is told nothing
 * because there is nothing they could do. The protection that makes it harmless is the
 * same thing that makes it silent. The next broken selector then stays broken for everyone
 * until someone ships a release, and the registry's whole reason for existing is gone
 * without a single red build.
 *
 * Offline, against the real module with a stubbed ASSETS binding, so it gates every build.
 * Whether the address is reachable at all is `check-published-registry.mjs`, over the
 * network and outside the gate.
 *
 *   node tools/verify-registry-cors.mjs
 */

import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

import worker from '../worker/index.js';

const ROOT = dirname(dirname(fileURLToPath(import.meta.url)));
const problems = [];

/** The path the extension actually asks for, taken from the constant it asks with. */
const REGISTRY_URL = readFileSync(join(ROOT, 'extension', 'src', 'background', 'registry.js'), 'utf8')
  .match(/^const REGISTRY_URL = '([^']+)';$/m)?.[1];

if (!REGISTRY_URL) {
  problems.push('registry.js has no REGISTRY_URL constant this file can read');
}

const path = REGISTRY_URL ? new URL(REGISTRY_URL).pathname : '/providers.json';

/*
  The asset the Worker is wrapping. Given a distinctive body and a header of its own, so the
  two things that could go wrong — serving something else, or dropping what the assets
  already said — are both visible.
*/
const BODY = '{"version":34}';
let asked = null;

const env = {
  ASSETS: {
    async fetch(request) {
      asked = new URL(request.url).pathname;
      return new Response(BODY, {
        status: 200,
        headers: { 'Content-Type': 'application/json', 'Cache-Control': 'max-age=60' },
      });
    },
  },
};

const res = await worker.fetch(new Request(`https://viblyy.com${path}`), env);

if (res.headers.get('Access-Control-Allow-Origin') !== '*') {
  problems.push(
    `GET ${path} answers without \`Access-Control-Allow-Origin: *\` ` +
    `(got ${JSON.stringify(res.headers.get('Access-Control-Allow-Origin'))}).\n` +
    '        Every installation would stop taking registry updates, silently and forever.');
}

if (asked !== path) {
  problems.push(`GET ${path} did not reach the assets — ASSETS was asked for ${JSON.stringify(asked)}`);
}

const body = await res.text();
if (body !== BODY) {
  problems.push(`GET ${path} did not return the asset's own bytes — got ${JSON.stringify(body)}`);
}

if (res.status !== 200) {
  problems.push(`GET ${path} turned the asset's 200 into ${res.status}`);
}

// The wrapping must add a header, not replace the set. Content-Type is the one that decides
// whether `res.json()` in registry.js is parsing JSON or a download.
if (res.headers.get('Content-Type') !== 'application/json') {
  problems.push(`GET ${path} lost the asset's Content-Type — got ${JSON.stringify(res.headers.get('Content-Type'))}`);
}

/*
  The route has to be listed in run_worker_first, or the assets answer it directly and the
  Worker above never runs — the code would be right and the header still absent.
*/
const wrangler = readFileSync(join(ROOT, 'wrangler.jsonc'), 'utf8');
const config = JSON.parse(wrangler.replace(/^\s*\/\/.*$/gm, ''));
const first = config.assets?.run_worker_first ?? [];

if (!first.includes(path)) {
  problems.push(
    `wrangler.jsonc does not list ${path} in assets.run_worker_first (it lists ${JSON.stringify(first)}).\n` +
    '        The assets would answer it before the Worker runs, and the header above never happens.');
}

// The site has to actually contain the file the route serves.
try {
  const published = JSON.parse(readFileSync(join(ROOT, 'site', 'providers.json'), 'utf8'));
  if (typeof published.version !== 'number') {
    problems.push('site/providers.json has no numeric `version` — every installation would refuse it');
  }
} catch (e) {
  problems.push(`site/providers.json is missing or not JSON — ${e?.message ?? e}`);
}

if (problems.length) {
  console.error('verify-registry-cors: the registry would not be fetchable\n');
  for (const p of problems) console.error(`  - ${p}`);
  process.exitCode = 1;
} else {
  console.log(`verify-registry-cors: ok — ${path} is worker-first and answers with the header`);
}
