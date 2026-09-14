#!/usr/bin/env node
/**
 * Viblyy — does the registry people actually receive match the one in this repo?
 *
 * The sibling of check-published-privacy.mjs, and it exists because the same drift
 * happened here without anyone noticing. On 2026-09-04 the published file and the
 * bundled one both called themselves version 28 and were not the same document: the
 * bandcamp fix from PR #11 — `*://*.bandcamp.com/*`, which is where albums actually
 * play — reached `extension/src/registry/providers.json` and never reached the registry
 * repo. No user was affected, because equal versions are ignored by design. That is
 * precisely why nothing caught it: the protection that made it harmless also made it
 * silent.
 *
 * The cost is deferred rather than avoided. The published file is what the next edit
 * starts from, so a version bump made on top of a stale copy ships the staleness to
 * every installation at once — and the extension would accept it, because by then the
 * number would be higher.
 *
 * WHAT COUNTS AS WRONG is not "the two files differ". The remote being AHEAD is the
 * designed steady state: raising `version` there is how a broken selector is fixed
 * without a store release, and users pick it up within twelve hours. Three outcomes:
 *
 *   published == bundled            fine, nothing in flight
 *   published.version >  bundled    fine, a fix is in flight — validated here anyway
 *   published.version <= bundled    WRONG, and the two cases differ:
 *                                     equal   the channel is lying about its version
 *                                     lower   a downgrade is sitting in the channel
 *
 * The rules applied to an ahead-of-bundle file are RESTATED here rather than imported.
 * registry.js does not export `validate`, and reaching it needs the whole chrome stub
 * that verify-registry-guard.mjs builds — too much machinery for a check whose main job
 * is a comparison. The restatement is guarded instead: it runs against the bundled file
 * first, which is known good, so a restatement that has drifted from the original fails
 * here before it can pass judgement on anything. The rules themselves are measured
 * against the real module in tools/verify-registry-guard.mjs, which is where they live.
 *
 * NOT part of the `verify-*` suite, same reason as the privacy check: those run offline
 * against stubs and gate the artifact, and a gate that depends on the site being up
 * withholds the download that exists to survive a bad day. In CI this runs after the
 * upload — the run goes red, the artifact is still there.
 *
 * THE ADDRESS IS NOT WRITTEN HERE. It is read out of `registry.js`, which is the only place
 * it is declared and the address every installation actually asks. Writing it out again
 * would make this tool capable of checking a file nobody receives — which is the failure
 * it exists to prevent, arrived at from the other side.
 *
 * Since 2026-09-14 that address is on viblyy.com, served by the same Cloudflare Worker as
 * the website, from `site/providers.json`. Publishing a fix is therefore a push to main
 * rather than a commit in another repository — still no store release, which is the whole
 * point of the registry — and the two copies are now in one diff. This check does not
 * become redundant: it measures what the address answers, and a deploy that never ran
 * leaves the repository right and the internet wrong.
 *
 * Exit codes, and the third is the point:
 *   0  agreed, or a valid fix is in flight
 *   1  drift, downgrade, or a published file that would be refused
 *   2  could not reach it — unknown, not wrong
 *
 * Run:  node tools/check-published-registry.mjs
 */

import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = dirname(dirname(fileURLToPath(import.meta.url)));
const SOURCE = join(ROOT, 'extension', 'src', 'registry', 'providers.json');
const MANIFEST = join(ROOT, 'extension', 'manifest.json');
const REGISTRY_JS = join(ROOT, 'extension', 'src', 'background', 'registry.js');

/** The address the extension itself asks, read from the constant rather than repeated. */
const PUBLISHED = readFileSync(REGISTRY_JS, 'utf8')
  .match(/^const REGISTRY_URL = '([^']+)';$/m)?.[1];

if (!PUBLISHED) {
  console.error('FAIL: registry.js has no `const REGISTRY_URL = \'…\';` this tool can read.');
  console.error('      It is the address every installation fetches; nothing below can run');
  console.error('      without knowing it.');
  process.exitCode = 1;
}

const bundled = JSON.parse(readFileSync(SOURCE, 'utf8'));
const manifest = JSON.parse(readFileSync(MANIFEST, 'utf8'));

// ------------------------------------------------------------ the restated rules

/** registry.js:hostOf — the host of a match pattern, scheme and path removed. */
const hostOf = pattern => String(pattern ?? '').replace(/^[^:]*:\/\//, '').split('/')[0];

const patternsOf = data =>
  [...(data.ai ?? []), ...(data.music ?? [])].flatMap(p => p.match ?? []);

/**
 * registry.js:validate, in the order the original asks its questions. Returns a reason
 * or null.
 */
function invalid(data) {
  if (!data || typeof data !== 'object') return 'not an object';
  if (typeof data.version !== 'number') return 'version is missing or not a number';
  if (!Array.isArray(data.ai) || !Array.isArray(data.music)) return 'ai or music is not a list';
  if (!data.ai.length) return 'no AI providers';

  for (const p of [...data.ai, ...data.music]) {
    if (typeof p?.id !== 'string' || !p.id) return 'a provider is missing an id';
    if (p.label != null && typeof p.label !== 'string') return `${p.id} has a label that is not a string`;
    if (!Array.isArray(p.match) || !p.match.length) return `${p.id} has no match patterns`;
    for (const pattern of [...(p.match ?? []), ...(p.network ?? []), ...(p.abort ?? [])]) {
      if (typeof pattern !== 'string') return `${p.id} has a pattern that is not a string`;
      if (!/^(\*|https?):\/\//.test(pattern)) return `${p.id} has the pattern ${pattern} without a scheme`;
    }
    if (p.reassertWhileDucked != null && typeof p.reassertWhileDucked !== 'boolean') {
      return `${p.id} has reassertWhileDucked that is not a boolean`;
    }
  }
  return null;
}

/**
 * registry.js:outsideGrantedScope, with the manifest standing in for Chrome.
 *
 * The real check asks `chrome.permissions.contains`, which cannot be asked from a
 * terminal. What the manifest ships with IS what every installation is granted in v1 —
 * the field that let a person add a domain of their own is parked until the optional
 * permission returns — so the manifest is the whole answer here, and will stop being
 * that the day the field comes back.
 *
 * `*.example.com` in a host permission covers the bare domain and every subdomain,
 * which is Chrome's reading of it.
 */
function outsideManifest(data) {
  const granted = manifest.host_permissions.map(hostOf);

  const covers = host => granted.some(g =>
    g === host || (g.startsWith('*.') && (host === g.slice(2) || host.endsWith(g.slice(1)))));

  for (const host of new Set(patternsOf(data).map(hostOf))) {
    if (!host) return 'a pattern with no host';
    if (!covers(host)) return host;
  }
  return null;
}

// The restatement judges nothing until it has judged the file that cannot be wrong.
const selfTest = invalid(bundled) ?? outsideManifest(bundled);
if (selfTest) {
  console.error(`FAIL: the rules in this tool reject the BUNDLED registry — "${selfTest}"`);
  console.error('      Either the bundled file is broken, or this tool has drifted from');
  console.error('      registry.js. Read tools/verify-registry-guard.mjs before trusting');
  console.error('      anything below.');
  process.exitCode = 1;
}

// ------------------------------------------------------------ the published file

/*
  `process.exitCode` throughout, never `process.exit()` — same reason as the privacy
  check: killing the process with the fetch handle open aborts Node on Windows with a
  libuv assertion, and the shell sees 127 instead of the code this script meant.
*/
let published;

if (!selfTest && PUBLISHED) {
  try {
    const res = await fetch(PUBLISHED, { cache: 'no-store' });
    if (!res.ok) {
      console.error(`UNKNOWN: ${PUBLISHED} answered ${res.status}`);
      process.exitCode = 2;
    } else {
      published = JSON.parse(await res.text());
    }
  } catch (e) {
    console.error(`UNKNOWN: could not reach ${PUBLISHED} — ${e?.message ?? e}`);
    console.error('         Not a failure of the registry. Run it again when the network is back.');
    process.exitCode = 2;
  }
}

// ------------------------------------------------------------ the verdict

/** Where two registries disagree, by provider, so the answer is not "they differ". */
function differences(a, b) {
  const out = [];
  for (const kind of ['ai', 'music']) {
    const byId = list => new Map((list ?? []).map(p => [p.id, p]));
    const A = byId(a[kind]);
    const B = byId(b[kind]);
    for (const id of new Set([...A.keys(), ...B.keys()])) {
      const x = A.get(id);
      const y = B.get(id);
      if (JSON.stringify(x) === JSON.stringify(y)) continue;
      if (!x) { out.push(`${kind}/${id}: only in the published file`); continue; }
      if (!y) { out.push(`${kind}/${id}: only in the bundled file`); continue; }
      for (const field of new Set([...Object.keys(x), ...Object.keys(y)])) {
        if (field === 'note') continue;   // prose, read by nobody and by no code
        if (JSON.stringify(x[field]) === JSON.stringify(y[field])) continue;
        out.push(`${kind}/${id}.${field}`);
        out.push(`    bundled:   ${JSON.stringify(x[field])}`);
        out.push(`    published: ${JSON.stringify(y[field])}`);
      }
    }
  }
  return out;
}

if (published !== undefined) {
  const same = JSON.stringify(bundled) === JSON.stringify(published);
  const diff = differences(bundled, published);

  if (same) {
    console.log(`OK — the published registry matches the bundled one (version ${bundled.version})`);
  } else if (published.version > bundled.version) {
    /*
      A fix in flight. Every installation will take this within twelve hours, so it is
      worth more scrutiny than the agreeing case, not less: the extension's own guard
      would refuse a bad one, but refusing it silently leaves the fix undelivered and
      nobody looking.
    */
    const reason = invalid(published) ?? outsideManifest(published);
    if (reason) {
      console.error(`FAIL: the published registry is ahead (v${published.version} over v${bundled.version})`);
      console.error(`      and would be REFUSED by every installation — "${reason}"`);
      console.error('      The fix in it is not being delivered, and nothing says so on a machine.');
      process.exitCode = 1;
    } else {
      console.log(`OK — a fix is in flight: published v${published.version} over bundled v${bundled.version}`);
      for (const line of diff) console.log(`     ${line}`);
      console.log('     It validates and names no host outside the manifest.');
    }
  } else if (published.version === bundled.version) {
    console.error(`FAIL: both files call themselves version ${bundled.version} and are not the same document.`);
    console.error('      Every installation ignores the published one — equal versions are a no-op —');
    console.error('      so no user is affected today. The damage is to the next edit: a bump made on');
    console.error('      top of the published copy ships these differences to everyone.');
    for (const line of diff) console.error(`      ${line}`);
    console.error('      Fix: copy extension/src/registry/providers.json over site/providers.json,');
    console.error('      or bump the version in site/providers.json if the fix belongs there first.');
    process.exitCode = 1;
  } else {
    console.error(`FAIL: the published registry is a DOWNGRADE — v${published.version} against bundled v${bundled.version}.`);
    console.error('      Installations refuse it and write registry-update-failed to the event buffer.');
    for (const line of diff) console.error(`      ${line}`);
    process.exitCode = 1;
  }
}
