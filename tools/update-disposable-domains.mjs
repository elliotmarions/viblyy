/**
 * Rewrites the list of throwaway mail domains in worker/disposable-domains.js from the one
 * the community keeps, and keeps every domain the file already had.
 *
 * Ten-minute mail services add domains every week; a list written once is out of date in a
 * month. The source is github.com/disposable-email-domains/disposable-email-domains
 * (CC0), one domain per line. Nothing is taken from it on trust: a line that is not a plain
 * domain is dropped, and a list that is suspiciously short, or that names a mail provider
 * people really have, is not written at all — one such line would lock every one of them out
 * of making an account.
 *
 *   node tools/update-disposable-domains.mjs
 *   node tools/verify-account-registration.mjs
 *
 * Then read the diff and commit it. The Worker carries the list, so it takes effect with the
 * next deploy.
 */

import { readFile, writeFile } from 'node:fs/promises';
import { DISPOSABLE } from '../worker/disposable-domains.js';

const SOURCE = 'https://raw.githubusercontent.com/disposable-email-domains/disposable-email-domains/main/disposable_email_blocklist.conf';
const FILE = new URL('../worker/disposable-domains.js', import.meta.url);

/** Never refused, whatever a list says: mail people keep, and the alias services the file's comment names. */
const KEPT = ['gmail.com', 'googlemail.com', 'outlook.com', 'hotmail.com', 'live.com', 'msn.com', 'icloud.com', 'me.com',
  'mac.com', 'yahoo.com', 'proton.me', 'protonmail.com', 'pm.me', 'fastmail.com', 'gmx.com', 'gmx.de', 'gmx.net', 'web.de',
  'aol.com', 'mail.com', 'zoho.com', 'hey.com', 'tutanota.com', 'tuta.com', 'telia.com', 'duck.com', 'simplelogin.com',
  'simplelogin.co', 'addy.io', 'anonaddy.com', 'anonaddy.me', 'mozmail.com', 'privaterelay.appleid.com'];

const res = await fetch(SOURCE);
if (!res.ok) {
  console.error(`FAIL: the source answered ${res.status}`);
  process.exit(1);
}
const lines = (await res.text()).split(/\r?\n/).map(l => l.trim().toLowerCase()).filter(l => l && !l.startsWith('#'));
const fetched = lines.filter(l => /^[a-z0-9-]+(\.[a-z0-9-]+)+$/.test(l) && l.length <= 253);

if (fetched.length < 1000) {
  console.error(`FAIL: ${fetched.length} domains from the source — too few to be the list. Nothing written.`);
  process.exit(1);
}
const kept = new Set(KEPT);
const named = fetched.filter(d => kept.has(d));
if (named.length) {
  console.error(`FAIL: the source names ${named.join(', ')}. Nothing written.`);
  process.exit(1);
}

const all = [...new Set([...DISPOSABLE, ...fetched])].sort();
const text = await readFile(FILE, 'utf8');
const open = 'export const DISPOSABLE = new Set(`';
const close = '`.trim().split(/\\s+/));';
const from = text.indexOf(open);
const to = text.indexOf(close);
if (from < 0 || to < from) {
  console.error('FAIL: worker/disposable-domains.js no longer has the list where this expects it. Nothing written.');
  process.exit(1);
}
await writeFile(FILE, `${text.slice(0, from + open.length)}\n${all.join('\n')}\n${text.slice(to)}`);

console.log(`OK — ${all.length} domains (${all.length - DISPOSABLE.size} new, ${lines.length - fetched.length} lines dropped). Run tools/verify-account-registration.mjs, then read the diff.`);
