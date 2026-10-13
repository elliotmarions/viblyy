/**
 * The Worker's POST /api/account/delete deletes the account the access token belongs to,
 * and no other.
 *
 * The id it deletes is the `sub` of a token WorkOS signed for this client — never a value
 * the caller sends. A route that took an id from the body, or trusted a token without its
 * signature, would let anyone delete anyone. This file runs the real worker/index.js against
 * a WorkOS it answers for, with a key pair made here, and checks that the delete goes to the
 * signed token's user with the API key, and that every other way in deletes nothing.
 *
 * It also holds the Worker to fetching WorkOS's keys once and keeping them (found in the
 * security review of 2026-10-06: every request fetched them, so a stream of made-up tokens
 * was a stream of requests to WorkOS in Viblyy's name), and to asking who issued the token.
 *
 *   node tools/verify-account-delete.mjs
 */

import worker from '../worker/index.js';

const API = 'https://api.workos.com';
const CLIENT = 'client_01TEST';
const KEY = 'sk_test_secret';
const problems = [];

// ---- a key pair standing in for WorkOS's, and one standing in for anyone else's
const algorithm = { name: 'RSASSA-PKCS1-v1_5', modulusLength: 2048, publicExponent: new Uint8Array([1, 0, 1]), hash: 'SHA-256' };
const workos = await crypto.subtle.generateKey(algorithm, true, ['sign', 'verify']);
const stranger = await crypto.subtle.generateKey(algorithm, true, ['sign', 'verify']);
const jwk = { ...(await crypto.subtle.exportKey('jwk', workos.publicKey)), kid: 'sso_oidc_key_pair_01' };

const b64 = bytes => Buffer.from(bytes).toString('base64url');
async function token(claims, { key = workos.privateKey, kid = jwk.kid } = {}) {
  const head = b64(JSON.stringify({ alg: 'RS256', kid }));
  const body = b64(JSON.stringify(claims));
  const sig = await crypto.subtle.sign('RSASSA-PKCS1-v1_5', key, new TextEncoder().encode(`${head}.${body}`));
  return `${head}.${body}.${b64(sig)}`;
}
// As a real token names it (read 2026-10-07 with tools/probe-account-delete.mjs).
const ISS = `https://api.workos.com/user_management/${CLIENT}`;
const inAnHour = Math.floor(Date.now() / 1000) + 3600;
const good = await token({ iss: ISS, sub: 'user_01', sid: 'session_01', exp: inAnHour });

// ---- a clock that can be moved, for what the Worker keeps and for how long
const now = Date.now;
let ahead = 0;
Date.now = () => now() + ahead;
const MINUTE = 60_000;
/** A valid token at the clock's present time. */
const fresh = (claims = {}, how) => token({ iss: ISS, sub: 'user_01', exp: Math.floor(Date.now() / 1000) + 3600, ...claims }, how);

/** WorkOS, as far as the route needs it: the client's keys and the user delete. Every call is recorded. */
function serve({ down = false, keys = [jwk] } = {}) {
  const calls = [];
  globalThis.fetch = async (url, init = {}) => {
    const headers = new Headers(init.headers);
    calls.push({ url: String(url), method: init.method || 'GET', auth: headers.get('Authorization') });
    if (down) throw new TypeError('fetch failed');
    if (String(url) === `${API}/sso/jwks/${CLIENT}`) return Response.json({ keys });
    if (String(url).startsWith(`${API}/user_management/users/`)) return new Response(null, { status: 202 });
    return new Response('not found', { status: 404 });
  };
  return calls;
}

const env = { WORKOS_CLIENT_ID: CLIENT, WORKOS_API_KEY: KEY, ASSETS: { fetch: () => new Response('asset') } };
const call = (init = {}, e = env) =>
  worker.fetch(new Request('https://viblyy.com/api/account/delete', { method: 'POST', ...init }), e);
const bearer = t => ({ headers: { Authorization: `Bearer ${t}` } });
const expect = (ok, what) => { if (!ok) problems.push(what); };

// ---- the one way through
{
  const calls = serve();
  const res = await call({ ...bearer(good), body: JSON.stringify({ id: 'user_02' }) });
  expect(res.status === 200, `a valid token answered ${res.status}, not 200`);
  const deletes = calls.filter(c => c.method === 'DELETE');
  expect(deletes.length === 1, `${deletes.length} deletes for one request`);
  expect(deletes[0]?.url === `${API}/user_management/users/user_01`,
    `deleted ${deletes[0]?.url} — it has to be the token's user, whatever the body says`);
  expect(deletes[0]?.auth === `Bearer ${KEY}`, 'the delete was not sent with the API key');
}

// ---- every way in without a token WorkOS signed for this client, still valid, deletes nothing
for (const [what, init, want] of [
  ['no token', {}, 401],
  ['not a token', bearer('forged'), 401],
  ['a token signed by another key', bearer(await token({ iss: ISS, sub: 'user_01', exp: inAnHour }, { key: stranger.privateKey })), 401],
  ['a token whose key is not WorkOS\'s', bearer(await token({ iss: ISS, sub: 'user_01', exp: inAnHour }, { kid: 'someone_else' })), 401],
  ['an expired token', bearer(await token({ iss: ISS, sub: 'user_01', exp: Math.floor(Date.now() / 1000) - 60 })), 401],
  ['a token with its claims changed', bearer(good.replace(/^([^.]+)\.[^.]+/, (_, h) => `${h}.${b64(JSON.stringify({ iss: ISS, sub: 'user_02', exp: inAnHour }))}`)), 401],
  ['a token that names no issuer', bearer(await token({ sub: 'user_01', exp: inAnHour })), 401],
  ['a token from another issuer', bearer(await token({ iss: `https://auth.example.com/user_management/${CLIENT}`, sub: 'user_01', exp: inAnHour })), 401],
  ['a token from an issuer that only begins like WorkOS', bearer(await token({ iss: `https://api.workos.com.example.com/user_management/${CLIENT}`, sub: 'user_01', exp: inAnHour })), 401],
  ['a token WorkOS issued for another client', bearer(await token({ iss: 'https://api.workos.com/user_management/client_01OTHER', sub: 'user_01', exp: inAnHour })), 401],
  ['a token whose issuer is WorkOS and names no client', bearer(await token({ iss: 'https://api.workos.com/', sub: 'user_01', exp: inAnHour })), 401],
  ['a token whose issuer goes on after the client', bearer(await token({ iss: `https://api.workos.com/user_management/${CLIENT}/x`, sub: 'user_01', exp: inAnHour })), 401],
  ['a GET', { method: 'GET', ...bearer(good) }, 405],
]) {
  const calls = serve();
  const res = await call(init);
  expect(res.status === want, `${what}: answered ${res.status}, expected ${want}`);
  expect(!calls.some(c => c.method === 'DELETE'), `${what}: something was deleted`);
}

// ---- not set up yet, or WorkOS unreachable: a clear answer, and nothing deleted
{
  const calls = serve();
  const res = await call(bearer(good), { ...env, WORKOS_API_KEY: undefined });
  expect(res.status === 503, `without the secret it answered ${res.status}, not 503`);
  expect(calls.length === 0, 'without the secret it still called WorkOS');
}
{
  const calls = serve();
  const res = await call(bearer(good), { ...env, WORKOS_CLIENT_ID: 'client_REPLACE_WITH_WORKOS_CLIENT_ID' });
  expect(res.status === 503, `with the placeholder client id it answered ${res.status}, not 503`);
  expect(calls.length === 0, 'with the placeholder client id it still called WorkOS');
}
{
  serve({ down: true });
  const res = await call(bearer(good));
  expect(res.status === 502, `with WorkOS down it answered ${res.status}, not 502`);
}

// ---- a custom authentication domain: its tokens pass once the Worker is told, and WorkOS's own no longer do
{
  const custom = { ...env, WORKOS_ISSUER: 'https://auth.viblyy.com' };
  let calls = serve();
  let res = await call(bearer(await fresh({ iss: `https://auth.viblyy.com/user_management/${CLIENT}` })), custom);
  expect(res.status === 200 && calls.some(c => c.method === 'DELETE'), `the custom domain's token answered ${res.status}, not 200`);
  calls = serve();
  res = await call(bearer(await fresh({ iss: `https://auth.viblyy.com.example.com/user_management/${CLIENT}` })), custom);
  expect(res.status === 401 && !calls.some(c => c.method === 'DELETE'), 'a token from a domain that only begins like the custom one got through');
  calls = serve();
  res = await call(bearer(good), custom);
  expect(res.status === 401 && !calls.some(c => c.method === 'DELETE'), 'with a custom domain set, a token from api.workos.com still got through');
}

// ---- WorkOS's keys are fetched once and kept: made-up tokens are answered here, not passed on
{
  const jwks = calls => calls.filter(c => c.url.includes('/sso/jwks/')).length;

  // Over an hour on, whatever was kept is old: the first request fetches, the ones after it do not.
  ahead += 61 * MINUTE;
  let calls = serve();
  for (let i = 0; i < 5; i++) expect((await call(bearer(await fresh()))).status === 200, 'a valid token was refused with the keys kept');
  expect(jwks(calls) === 1, `five requests fetched the keys ${jwks(calls)} times, not once`);

  // A hundred tokens naming keys that do not exist: no fetch at all.
  calls = serve();
  for (let i = 0; i < 100; i++) {
    const res = await call(bearer(await fresh({}, { kid: `made_up_${i}`, key: stranger.privateKey })));
    expect(res.status === 401, `a made-up token answered ${res.status}`);
  }
  expect(calls.length === 0, `a hundred made-up tokens made ${calls.length} requests to WorkOS`);

  // WorkOS makes a new key. Within the minute its tokens wait; after it, the keys are fetched again.
  const next = await crypto.subtle.generateKey(algorithm, true, ['sign', 'verify']);
  const nextJwk = { ...(await crypto.subtle.exportKey('jwk', next.publicKey)), kid: 'sso_oidc_key_pair_02' };
  const signedByNext = () => fresh({}, { key: next.privateKey, kid: nextJwk.kid });
  calls = serve({ keys: [jwk, nextJwk] });
  expect((await call(bearer(await signedByNext()))).status === 401, 'a new key was fetched within the minute');
  ahead += 2 * MINUTE;
  expect((await call(bearer(await signedByNext()))).status === 200, 'a new key was not picked up after the minute');
  expect(jwks(calls) === 1, `picking up a new key fetched ${jwks(calls)} times`);

  // An hour on the keys are fetched again, and a key WorkOS has taken away is gone here too.
  ahead += 61 * MINUTE;
  calls = serve({ keys: [nextJwk] });
  const res = await call(bearer(await fresh()));
  expect(res.status === 401 && !calls.some(c => c.method === 'DELETE'), 'a key WorkOS took away still deletes after an hour');
  expect(jwks(calls) === 1, 'the keys were not fetched again after an hour');

  // And when they cannot be fetched, that is WorkOS's trouble and is said so.
  ahead += 61 * MINUTE;
  calls = serve({ down: true });
  expect((await call(bearer(await signedByNext()))).status === 502, 'with the keys unreachable it did not answer 502');
  expect(!calls.some(c => c.method === 'DELETE'), 'with the keys unreachable something was deleted');
}

// ---- one address asks ten times a minute: past that it is 429, before WorkOS or the token is looked at
{
  const asked = [];
  let left = 2;
  const limited = { ...env, DELETE_LIMIT: { limit: async ({ key }) => { asked.push(key); return { success: left-- > 0 }; } } };
  const from = t => ({ headers: { Authorization: `Bearer ${t}`, 'CF-Connecting-IP': '203.0.113.7' } });

  ahead += 61 * MINUTE;
  const calls = serve();
  expect((await call(from(await fresh()), limited)).status === 200, 'within the limit, a valid token was refused');
  expect((await call(from('forged'), limited)).status === 401, 'within the limit, a made-up token did not answer 401');
  const before = calls.length;
  const res = await call(from(await fresh()), limited);
  expect(res.status === 429, `past the limit it answered ${res.status}, not 429`);
  expect(res.headers.get('Retry-After') === '60', 'the 429 does not say when to come back');
  expect(calls.length === before, 'past the limit it still called WorkOS');
  expect(asked.length === 3 && asked.every(k => k === '203.0.113.7'), `the limit was asked for ${JSON.stringify(asked)}, not the caller's address each time`);

  // A GET is no request to delete, and does not count against anyone.
  await call({ method: 'GET', ...from(await fresh()) }, limited);
  expect(asked.length === 3, 'a GET was counted against the limit');
}

// ---- the rest of the site is untouched
{
  serve();
  const res = await worker.fetch(new Request('https://viblyy.com/support'), env);
  expect(await res.text() === 'asset', 'a page no longer comes from the assets');
}

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}
console.log('OK — /api/account/delete deletes the signed token\'s own user with the API key, nothing for any other token, keeps WorkOS\'s keys, and answers one address only so often');
