#!/usr/bin/env node
/**
 * Viblyy — no key is anywhere a browser, a download or a reader of this repository can see it.
 *
 * Viblyy has three secrets: the WorkOS API key and the actions secret, held by the Worker
 * (`wrangler secret put`), and the signing material held by GitHub Actions. Everything a
 * person receives is public by construction — site/ is served as it is, extension/ is
 * unpacked on every machine that installs it, and the desktop app can be opened and read.
 * So the rule is not "hide the key well in the client". It is that the key is never in a
 * file at all, and never in an answer the Worker gives.
 *
 * Nothing was leaking when this file was written (2026-10-08: the tree, all 744 commits and
 * the live site were checked). It exists because the usual leak is one tired commit — a key
 * pasted into wrangler.jsonc "for now", a `.dev.vars` swept up by `git add -A`, an error
 * message that passes the upstream's answer along — and none of those turn a build red.
 *
 * Four things are held:
 *   1. No file git would commit looks like a key file, or carries something shaped like a key.
 *   2. wrangler.jsonc's `vars` are plain text in the repository and in the dashboard, so only
 *      names known to be public may be there.
 *   3. .gitignore still keeps the files that hold secrets on a development machine out.
 *   4. The real Worker, given canary secrets, never puts them in a response, and sends the
 *      API key to WorkOS and nowhere else.
 *
 * What it cannot see: a key in a commit that was later removed (it is still in the history —
 * revoke it, do not just delete it), and the settings in the Cloudflare, WorkOS and GitHub
 * dashboards.
 *
 *   node tools/verify-no-secrets.mjs
 */

import { execFileSync } from 'node:child_process';
import { createHmac } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

import worker from '../worker/index.js';

const ROOT = dirname(dirname(fileURLToPath(import.meta.url)));
const problems = [];
const git = (...args) => execFileSync('git', args, { cwd: ROOT, encoding: 'utf8', maxBuffer: 64 << 20 });

// ---- 1. the files git would commit

/** A file that is a secret by what it is, whatever is in it. */
const KEY_FILE = /\.(pem|p12|pfx|p8|key|keystore|jks|mobileprovision)$|(^|\/)\.(env|dev\.vars)(\.[^/]*)?$|(^|\/)\.npmrc$/i;

/** What a key looks like. Each is a shape its issuer documents, long enough that prose does not match. */
const KEY_SHAPES = [
  ['a WorkOS or Stripe secret key', /\bsk_(live|test)_[A-Za-z0-9]{20,}/],
  ['an Anthropic or OpenAI key', /\bsk-(ant-|proj-)?[A-Za-z0-9_-]{32,}/],
  ['an AWS access key id', /\bAKIA[0-9A-Z]{16}\b/],
  ['a Google API key', /\bAIza[0-9A-Za-z_-]{35}\b/],
  ['a GitHub token', /\b(gh[pousr]_[A-Za-z0-9]{36,}|github_pat_[A-Za-z0-9_]{40,})/],
  ['a Slack token', /\bxox[baprs]-[A-Za-z0-9-]{10,}/],
  ['a private key', /-----BEGIN [A-Z ]*PRIVATE KEY-----/],
  ['a signed token (JWT)', /\beyJ[A-Za-z0-9_-]{20,}\.eyJ[A-Za-z0-9_-]{20,}\.[A-Za-z0-9_-]{20,}/],
];

/** A long literal given to something named like a secret. Letters and digits both, so a sentence is not one. */
const NAMED = /(api[_-]?key|secret|token|password|passwd)\w*["']?\s*[:=]\s*["'`]([A-Za-z0-9+/_=-]{32,})["'`]/i;
const mixed = value => /[0-9]/.test(value) && /[A-Za-z]/.test(value);

/** The start of a find and no more: this is printed into a build log, which is one more place to leak into. */
const shown = text => `${text.slice(0, 6)}…`;

let files = [];
try {
  // Tracked, and untracked but not ignored: what `git add -A` would take.
  files = git('ls-files', '-z', '--cached', '--others', '--exclude-standard').split('\0').filter(Boolean);
} catch (e) {
  problems.push(`git could not list the files — ${e?.message ?? e}`);
}

for (const file of files) {
  if (KEY_FILE.test(file)) {
    problems.push(`${file} is a key file, and git would commit it. It belongs in .gitignore, and its key revoked if it was ever pushed.`);
    continue;
  }
  let bytes;
  try {
    bytes = readFileSync(join(ROOT, file));
  } catch {
    continue; // deleted in the working tree
  }
  if (bytes.subarray(0, 8000).includes(0)) continue; // an image, an icon
  const lines = bytes.toString('utf8').split('\n');
  for (let i = 0; i < lines.length; i++) {
    for (const [what, shape] of KEY_SHAPES) {
      const found = shape.exec(lines[i]);
      if (found) problems.push(`${file}:${i + 1} carries ${what} (${shown(found[0])})`);
    }
    const named = NAMED.exec(lines[i]);
    if (named && mixed(named[2])) {
      problems.push(`${file}:${i + 1} gives "${named[1]}" a long literal value (${shown(named[2])})`);
    }
  }
}

// ---- 2. the Worker's plain-text variables

/** Public by nature: the client id is in the app and in every sign-in address; the issuer is in every token. */
const PUBLIC_VARS = ['WORKOS_CLIENT_ID', 'WORKOS_ISSUER'];

try {
  const config = JSON.parse(readFileSync(join(ROOT, 'wrangler.jsonc'), 'utf8').replace(/^\s*\/\/.*$/gm, ''));
  for (const name of Object.keys(config.vars ?? {})) {
    if (!PUBLIC_VARS.includes(name)) {
      problems.push(
        `wrangler.jsonc has the variable ${name}, which this file does not know to be public.\n` +
        '        A secret is set with `npx wrangler secret put`, never under `vars`. If it is public, add it to PUBLIC_VARS here.');
    }
  }
} catch (e) {
  problems.push(`wrangler.jsonc could not be read — ${e?.message ?? e}`);
}

// ---- 3. what stays out of the repository

for (const path of ['vibly-key.pem', '.env', '.env.local', '.dev.vars', 'worker/.dev.vars', 'signing/developer-id.p12']) {
  try {
    git('check-ignore', '-q', path);
  } catch {
    problems.push(`.gitignore no longer keeps ${path} out — \`git add -A\` would commit it`);
  }
}

// ---- 4. the Worker, with canaries for secrets

const API = 'https://api.workos.com';
const CLIENT = 'client_01TEST';
const CANARIES = { WORKOS_API_KEY: 'canary-api-key-4c1d9e7a', WORKOS_ACTIONS_SECRET: 'canary-actions-secret-b82f06d3' };

const algorithm = { name: 'RSASSA-PKCS1-v1_5', modulusLength: 2048, publicExponent: new Uint8Array([1, 0, 1]), hash: 'SHA-256' };
const workos = await crypto.subtle.generateKey(algorithm, true, ['sign', 'verify']);
const jwk = { ...(await crypto.subtle.exportKey('jwk', workos.publicKey)), kid: 'sso_oidc_key_pair_01' };
const b64 = bytes => Buffer.from(bytes).toString('base64url');
async function token(sub) {
  const head = b64(JSON.stringify({ alg: 'RS256', kid: jwk.kid }));
  const body = b64(JSON.stringify({ iss: `${API}/user_management/${CLIENT}`, sub, exp: Math.floor(Date.now() / 1000) + 3600 }));
  const sig = await crypto.subtle.sign('RSASSA-PKCS1-v1_5', workos.privateKey, new TextEncoder().encode(`${head}.${body}`));
  return `${head}.${body}.${b64(sig)}`;
}

/**
 * WorkOS at its least helpful: the delete fails, and the failure repeats the request's own
 * Authorization header back. A route that passed an upstream error along would hand the key
 * to whoever asked.
 */
let deleteAnswers = 'ok';
const sentTo = [];
globalThis.fetch = async (url, init = {}) => {
  const auth = new Headers(init.headers).get('Authorization') ?? '';
  if (auth.includes(CANARIES.WORKOS_API_KEY)) sentTo.push(String(url));
  if (String(url) === `${API}/sso/jwks/${CLIENT}`) return Response.json({ keys: [jwk] });
  if (String(url).startsWith(`${API}/user_management/users/`)) {
    if (deleteAnswers === 'down') throw new TypeError(`fetch failed for ${auth}`);
    if (deleteAnswers === 'echo') return Response.json({ message: `bad request with ${auth}` }, { status: 500, headers: { 'X-Echo': auth } });
    return new Response(null, { status: 202 });
  }
  return new Response('not found', { status: 404 });
};

const env = { WORKOS_CLIENT_ID: CLIENT, ...CANARIES, ASSETS: { fetch: () => new Response('asset') } };
const signed = (body, at = Date.now()) => ({
  method: 'POST', body,
  headers: { 'WorkOS-Signature': `t=${at},v1=${createHmac('sha256', CANARIES.WORKOS_ACTIONS_SECRET).update(`${at}.${body}`).digest('hex')}` },
});
const question = email => JSON.stringify({ object: 'user_registration_action_context', user_data: { email } });
const withToken = async sub => ({ method: 'POST', headers: { Authorization: `Bearer ${await token(sub)}` } });

const asked = [
  ['delete, no token', '/api/account/delete', { method: 'POST' }],
  ['delete, a made-up token', '/api/account/delete', { method: 'POST', headers: { Authorization: 'Bearer made.up.token' } }],
  ['delete, a GET', '/api/account/delete', {}],
  ['delete, done', '/api/account/delete', await withToken('user_01'), 'ok'],
  ['delete, WorkOS refuses and repeats the key', '/api/account/delete', await withToken('user_02'), 'echo'],
  ['delete, WorkOS unreachable', '/api/account/delete', await withToken('user_03'), 'down'],
  ['registration, unsigned', '/api/account/registration', { method: 'POST', body: question('a@gmail.com') }],
  ['registration, allowed', '/api/account/registration', signed(question('a@gmail.com'))],
  ['registration, refused', '/api/account/registration', signed(question('a@mailinator.com'))],
  ['registration, not a question', '/api/account/registration', signed('not json')],
  ['the old notify form', '/api/notify', { method: 'POST' }],
  ['the registry', '/providers.json', {}],
  ['a page', '/', {}],
];

for (const [what, path, init, answers = 'ok'] of asked) {
  deleteAnswers = answers;
  let res;
  try {
    res = await worker.fetch(new Request(`https://viblyy.com${path}`, init), env);
  } catch (e) {
    problems.push(`the Worker threw on "${what}" — ${e?.message ?? e}. An uncaught error is answered by Cloudflare, with whatever the error says.`);
    continue;
  }
  const said = [await res.text(), ...[...res.headers].flat()].join('\n');
  for (const [name, canary] of Object.entries(CANARIES)) {
    if (said.includes(canary)) problems.push(`the Worker's answer to "${what}" carries ${name}`);
  }
}

if (!sentTo.length) {
  problems.push('the delete never reached WorkOS with the API key, so this file checked nothing about where the key goes');
}
for (const url of sentTo) {
  if (!url.startsWith(`${API}/`)) problems.push(`the Worker sent the API key to ${url} — it goes to ${API} and nowhere else`);
}

if (problems.length) {
  console.error('verify-no-secrets: a key is, or could end up, where someone else can read it\n');
  for (const p of problems) console.error(`  - ${p}`);
  process.exitCode = 1;
} else {
  console.log(`verify-no-secrets: ok — ${files.length} files carry no key, and the Worker keeps its two to itself`);
}
