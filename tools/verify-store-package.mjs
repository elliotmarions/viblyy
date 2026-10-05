#!/usr/bin/env node
/**
 * Viblyy — measures the folder that gets uploaded to the Chrome Web Store.
 *
 * Every rule here is one that costs a rejection rather than a warning, and every one of
 * them was, at some point, something somebody was supposed to remember. The dashboard
 * refuses a manifest carrying `key` outright; a nested archive is loaded as an extension
 * with no manifest; a listing that claims sites the manifest does not hold is a metadata
 * violation. None of those are visible by reading the source, because the source is
 * correct — it is the packaging step that can be wrong.
 *
 * It builds through `buildStorePackage` rather than checking a folder somebody else
 * produced. Testing the output of the real function is the difference between measuring
 * the packaging and measuring a copy of the reasoning behind it.
 *
 * Run:  node tools/verify-store-package.mjs
 */

import { existsSync, mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { buildStorePackage } from './build-store-package.mjs';

const problems = [];
const out = mkdtempSync(join(tmpdir(), 'vibly-store-'));

try {
  buildStorePackage(out);

  // ============================================ the archive's shape

  const manifestPath = join(out, 'manifest.json');
  if (!existsSync(manifestPath)) {
    problems.push('no manifest.json at the root of the package — Chrome would not see an extension at all');
  }

  const manifest = existsSync(manifestPath) ? JSON.parse(readFileSync(manifestPath, 'utf8')) : {};

  if (existsSync(join(out, 'SOURCE.txt'))) {
    problems.push('SOURCE.txt is in the store package — it belongs to the Load-unpacked artifact only');
  }

  // ============================================ what the dashboard refuses

  if (manifest.key !== undefined) {
    problems.push('the manifest still carries `key` — the dashboard rejects the upload with "key field not allowed in manifest"');
  }

  // ============================================ the permission surface

  /*
    Back on purpose in 1.1.0 (2026-09-28), as this line asked: the popup's "Allow on <site>"
    requests one site at a time, and docs/store-listing.md carries the justification for
    the review form. A wildcard optional host permission is the widest thing a manifest can
    say and Google states plainly that it lengthens review, so it is held to exactly the
    one pattern the popup needs. Anything else here is a change to argue for, not to drift
    into.
  */
  const optional = manifest.optional_host_permissions;
  if (optional !== undefined && JSON.stringify(optional) !== '["*://*/*"]') {
    problems.push(
      `optional_host_permissions is ${JSON.stringify(optional)} — ` +
      'the popup requests one site at a time under ["*://*/*"] and nothing else; if this is intended, the review form needs a justification with it');
  }

  const hosts = manifest.host_permissions ?? [];
  for (const host of hosts) {
    if (host.includes('<all_urls>') || /^\*:\/\/\*\//.test(host)) {
      problems.push(`host_permissions asks for everything (${host}) — the extension holds named sites and nothing wider`);
    }
  }
  if (!hosts.length) problems.push('host_permissions is empty — the extension cannot reach anything');

  // ============================================ the version

  /*
    0.1.0 stood for the whole of development because nothing read it. The Store does:
    it is the only identity an update has, it must increase on every submission, and a
    reviewer reads it as a statement about whether the thing is finished.
  */
  if (manifest.version === '0.1.0') {
    problems.push('the version is still 0.1.0 — it never moved during development, and the Store reads it as a release identity');
  }
  if (!/^\d+(\.\d+){0,3}$/.test(manifest.version ?? '')) {
    problems.push(`the version "${manifest.version}" is not one to four dot-separated integers, which is all Chrome accepts`);
  }

  // ============================================ everything the manifest promises exists

  /*
    A file named in the manifest but missing from the package is an extension that
    installs and then fails at the first use. `cpSync` copies the whole directory so this
    should never fire — which is exactly why it is cheap to keep: it fires the day
    somebody adds an exclusion list.
  */
  const referenced = [
    manifest.background?.service_worker,
    manifest.action?.default_popup,
    manifest.options_ui?.page,
    ...Object.values(manifest.icons ?? {}),
    ...Object.values(manifest.action?.default_icon ?? {}),
  ].filter(Boolean);

  for (const file of new Set(referenced)) {
    if (!existsSync(join(out, file))) problems.push(`the manifest names ${file}, which is not in the package`);
  }

  if (!manifest.icons?.['128']) {
    problems.push('no 128px icon in the manifest — the Store will not take a submission without one');
  }

  /*
    The content scripts are registered from the worker rather than declared, so nothing in
    the manifest names them and the check above cannot see them. They still have to ship,
    and an extension missing them installs cleanly and does nothing at all.
  */
  for (const file of ['src/content/media-tap.js', 'src/content/music-agent.js', 'src/content/ai-sensor.js']) {
    if (!existsSync(join(out, file))) problems.push(`${file} is registered at runtime but is not in the package`);
  }

  // ============================================ outcome

  if (problems.length) {
    for (const p of problems) console.error(`FAIL: ${p}`);
    process.exit(1);
  }

  console.log(
    `OK — Viblyy ${manifest.version} packages for the store: manifest at the root, no key, ` +
    `${hosts.length} named hosts and nothing wider, and every file it names is in the folder`);
} finally {
  rmSync(out, { recursive: true, force: true });
}
