/**
 * "Delete account", tried against the real WorkOS and the real Worker, without the app.
 *
 * `verify-account-delete.mjs` runs the Worker against a WorkOS it answers for itself, with
 * tokens it signs itself. What it cannot know is what a REAL access token looks like — and
 * the Worker refuses a token whose issuer (`iss`) is not the one it expects, a value taken
 * from WorkOS's documentation and not from a token. If the two differ, "Delete account"
 * answers 401 to everyone, and nothing in the repository would say so.
 *
 * This signs in the way the app does (PKCE, the same two calls as AccountClient.cs), reads
 * what the token says about itself, and with --delete sends it to the Worker's route. A
 * person does the signing in, in a browser; nothing here types an address or a password.
 *
 *   node tools/probe-account-delete.mjs start
 *       prints the address to open. Sign in with an account that may be deleted. The
 *       page you land on, viblyy.com/signin, shows a code: "Copy code".
 *   node tools/probe-account-delete.mjs finish <code>
 *       prints the token's issuer and whether the Worker would accept it. Deletes nothing.
 *   node tools/probe-account-delete.mjs finish <code> --delete
 *       the same, and then DELETES THAT ACCOUNT through viblyy.com/api/account/delete.
 *
 * A code works once, so --delete needs its own `start`. The client id is the Worker's own,
 * read from wrangler.jsonc: whichever WorkOS environment the Worker answers for is the one
 * this asks. The tokens are never printed and never written anywhere; the PKCE verifier
 * waits in the temp folder between the two steps and is removed by the second.
 */

import { createHash, randomBytes } from 'node:crypto';
import { readFileSync, writeFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const API = 'https://api.workos.com';
const REDIRECT = 'https://viblyy.com/signin';
const DELETE = 'https://viblyy.com/api/account/delete';
/** Where worker/index.js expects a token's `iss` to begin (WORKOS_ISSUER there); the rest is the client. */
const EXPECTED_ISSUER = 'https://api.workos.com/';
const KEPT = join(tmpdir(), 'viblyy-probe-account-delete.verifier');

const config = readFileSync(new URL('../wrangler.jsonc', import.meta.url), 'utf8');
const clientId = /"WORKOS_CLIENT_ID"\s*:\s*"(client_[A-Za-z0-9]+)"/.exec(config)?.[1];
if (!clientId) stop('wrangler.jsonc has no WORKOS_CLIENT_ID to ask for.');

const [step, code, ...rest] = process.argv.slice(2);
const b64url = bytes => Buffer.from(bytes).toString('base64url');

if (step === 'start') {
  const verifier = b64url(randomBytes(32));
  writeFileSync(KEPT, verifier, { mode: 0o600 });
  const challenge = b64url(createHash('sha256').update(verifier).digest());
  console.log(`Client: ${clientId}\n\nOpen this, and sign in with an account that may be deleted:\n`);
  console.log(`${API}/user_management/authorize?client_id=${clientId}`
    + `&redirect_uri=${encodeURIComponent(REDIRECT)}&response_type=code&provider=authkit`
    + `&code_challenge=${challenge}&code_challenge_method=S256`);
  console.log('\nThen copy the code from the page you land on ("Copy code"), and within a few minutes run:\n'
    + '  node tools/probe-account-delete.mjs finish <code>');
} else if (step === 'finish') {
  if (!/^[A-Za-z0-9_-]{8,256}$/.test(code ?? '')) stop('finish needs the code from the sign-in page.');
  let verifier;
  try { verifier = readFileSync(KEPT, 'utf8'); } catch { stop('No sign-in was started here. Run `start` first.'); }
  rmSync(KEPT, { force: true });

  const res = await fetch(`${API}/user_management/authenticate`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ client_id: clientId, grant_type: 'authorization_code', code, code_verifier: verifier }),
  });
  const session = await res.json().catch(() => ({}));
  if (!res.ok || typeof session.access_token !== 'string') {
    stop(`WorkOS did not give a session for the code (${res.status}): ${session.error_description ?? session.message ?? session.error ?? 'no reason given'}`);
  }

  // The first two parts are JSON. The third is the signature, which is not text.
  const [head, body] = session.access_token.split('.').slice(0, 2)
    .map(part => JSON.parse(Buffer.from(part, 'base64url').toString('utf8')));
  const expected = `${EXPECTED_ISSUER}user_management/${clientId}`;
  const accepted = body.iss === expected;
  console.log(`Signed with:  ${head.alg}, key ${head.kid}`);
  console.log(`Issuer (iss): ${JSON.stringify(body.iss)}`);
  console.log(`Claims:       ${Object.keys(body).join(', ')}`);
  console.log(`User:         ${body.sub}`);
  console.log(`Valid for:    ${Math.round((body.exp * 1000 - Date.now()) / 60000)} minutes`);
  console.log(accepted
    ? '\nOK — the issuer is the one the Worker expects.'
    : `\nFAIL — the Worker expects the issuer ${expected}. "Delete account" answers 401 for this token.`);

  if (rest.includes('--delete')) {
    const gone = await fetch(DELETE, { method: 'POST', headers: { Authorization: `Bearer ${session.access_token}` } });
    const answer = await gone.text();
    console.log(`\n${DELETE} answered ${gone.status}: ${answer}`);
    if (gone.status !== 200) process.exit(1);
    console.log(`OK — ${body.sub} is deleted. It should be gone from Users in the WorkOS dashboard.`);
  } else {
    console.log('\nNothing was deleted. To try the route itself: `start` again, then `finish <code> --delete`.');
  }
  if (!accepted) process.exit(1);
} else {
  stop('Usage: node tools/probe-account-delete.mjs start | finish <code> [--delete]');
}

function stop(why) {
  console.error(why);
  process.exit(1);
}
