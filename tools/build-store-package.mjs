#!/usr/bin/env node
/**
 * Viblyy — stages the folder that gets zipped and uploaded to the Chrome Web Store.
 *
 * This is not the same artefact as the one the extension workflow already builds. That
 * one is for `Load unpacked` on a machine where you cannot clone, and it is deliberately
 * a verbatim copy. A store upload differs in two ways that both cause a rejection rather
 * than a warning:
 *
 *   1. `key` must not be there. The dashboard refuses a manifest carrying one — the
 *      Store issues the extension's identity itself and will not accept a submission
 *      that claims its own. The field stays in the repo because it is what pins the
 *      unpacked ID during development; it is removed here, at the last possible moment.
 *
 *   2. `manifest.json` must sit at the root of the archive. The workflow's artifact
 *      nests everything under a folder, which is right for Load unpacked and wrong here.
 *      This stages a directory whose contents are zipped from the inside.
 *
 * `SOURCE.txt` is not written either. It exists so someone holding an unpacked folder
 * can tell which commit it came from; the Store records the version itself, and an
 * unexplained extra file in a submission is a question nobody needs to be asked.
 *
 * Nothing else is filtered. `tools/`, `docs/` and `desktop/` are outside `extension/`
 * and were never in scope — there is no exclusion list to keep in step, which is the
 * point of copying a directory rather than assembling one.
 *
 * Run:  node tools/build-store-package.mjs [outDir]
 */

import { cpSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = dirname(dirname(fileURLToPath(import.meta.url)));
const SRC = join(ROOT, 'extension');

export function buildStorePackage(outDir) {
  rmSync(outDir, { recursive: true, force: true });
  mkdirSync(outDir, { recursive: true });

  cpSync(SRC, outDir, { recursive: true });

  const manifestPath = join(outDir, 'manifest.json');
  const source = readFileSync(manifestPath, 'utf8');

  // The key is dropped as TEXT, not by parse-and-restringify. Reserialising reflows the
  // whole file — the grouped blank lines go, the one-line arrays fan out — and then the
  // diff between what sits in the repo and what was uploaded is a hundred lines instead
  // of one. When the question is "does the submitted manifest differ from the reviewed
  // source", that diff has to be readable.
  const eol = source.includes('\r\n') ? '\r\n' : '\n';
  const kept = source.split(eol).filter(line => !line.trimStart().startsWith('"key":'));

  // Removing the line leaves the blank lines above and below it stacked. Collapse runs
  // of two or more into one, so the result looks like a file someone wrote.
  const staged = kept.filter((line, i) => line.trim() !== '' || kept[i - 1]?.trim() !== '').join(eol);

  const manifest = JSON.parse(staged);
  if (manifest.key !== undefined) throw new Error('the key survived removal');
  writeFileSync(manifestPath, staged);

  return { outDir, version: manifest.version };
}

// Only when run directly, so the verifier can import the function without building twice.
if (process.argv[1] && resolve(process.argv[1]) === resolve(fileURLToPath(import.meta.url))) {
  const out = process.argv[2] ? resolve(process.argv[2]) : join(ROOT, 'dist', 'vibly-store');
  const { version } = buildStorePackage(out);
  console.log(`staged Viblyy ${version} for the store: ${out}`);
  console.log('zip it from the INSIDE, so manifest.json is at the archive root:');
  console.log(`  cd "${out}" && zip -r ../vibly-store-${version}.zip .`);
}
