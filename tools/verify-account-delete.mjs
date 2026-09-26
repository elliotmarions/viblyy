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
const inAnHour = Math.floor(Date.now() / 1000) + 3600;
const good = await token({ sub: 'user_01', sid: 'session_01', exp: inAnHour });

/** WorkOS, as far as the route needs it: the client's keys and the user delete. Every call is recorded. */
function serve({ down = false } = {}) {
  const calls = [];
  globalThis.fetch = async (url, init = {}) => {
    const headers = new Headers(init.headers);
    calls.push({ url: String(url), method: init.method || 'GET', auth: headers.get('Authorization') });
    if (down) throw new TypeError('fetch failed');
    if (String(url) === `${API}/sso/jwks/${CLIENT}`) return Response.json({ keys: [jwk] });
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
  ['a token signed by another key', bearer(await token({ sub: 'user_01', exp: inAnHour }, { key: stranger.privateKey })), 401],
  ['a token whose key is not WorkOS\'s', bearer(await token({ sub: 'user_01', exp: inAnHour }, { kid: 'someone_else' })), 401],
  ['an expired token', bearer(await token({ sub: 'user_01', exp: Math.floor(Date.now() / 1000) - 60 })), 401],
  ['a token with its claims changed', bearer(good.replace(/^([^.]+)\.[^.]+/, (_, h) => `${h}.${b64(JSON.stringify({ sub: 'user_02', exp: inAnHour }))}`)), 401],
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
console.log('OK — /api/account/delete deletes the signed token\'s own user with the API key, and nothing for any other token');
