/**
 * The Worker's POST /api/account/delete deletes the account the access token belongs to,
 * and no other.
 *
 * The id it deletes is Supabase's answer about the token, never a value the caller sends —
 * a route that took an id from the body would let anyone with any valid token delete
 * anyone. This file runs the real worker/index.js against a Supabase it answers for, and
 * checks that the delete goes to the id Supabase named, with the service-role key, and that
 * every way in without a valid token is turned away before anything is deleted.
 *
 *   node tools/verify-account-delete.mjs
 */

import worker from '../worker/index.js';

const BASE = 'https://project.supabase.co';
const KEY = 'service-role-secret';
const problems = [];

/** A Supabase that knows one token, for user-1, and records every call. */
function supabase({ down = false } = {}) {
  const calls = [];
  globalThis.fetch = async (url, init = {}) => {
    const headers = new Headers(init.headers);
    calls.push({ url: String(url), method: init.method || 'GET', auth: headers.get('Authorization'), apikey: headers.get('apikey') });
    if (down) throw new TypeError('fetch failed');
    if (String(url) === `${BASE}/auth/v1/user`) {
      return headers.get('Authorization') === 'Bearer good-token'
        ? Response.json({ id: 'user-1', email: 'elliot@example.com' })
        : Response.json({ msg: 'invalid JWT' }, { status: 401 });
    }
    if (String(url).startsWith(`${BASE}/auth/v1/admin/users/`)) return Response.json({});
    return new Response('not found', { status: 404 });
  };
  return calls;
}

const env = { SUPABASE_URL: BASE, SUPABASE_SERVICE_ROLE_KEY: KEY, ASSETS: { fetch: () => new Response('asset') } };

const call = (init = {}, e = env) =>
  worker.fetch(new Request('https://viblyy.com/api/account/delete', { method: 'POST', ...init }), e);

const expect = (ok, what) => { if (!ok) problems.push(what); };

// ---- the one way through
{
  const calls = supabase();
  const res = await call({ headers: { Authorization: 'Bearer good-token' }, body: JSON.stringify({ id: 'user-2' }) });
  expect(res.status === 200, `a valid token answered ${res.status}, not 200`);
  const deletes = calls.filter(c => c.method === 'DELETE');
  expect(deletes.length === 1, `${deletes.length} deletes for one request`);
  expect(deletes[0]?.url === `${BASE}/auth/v1/admin/users/user-1`,
    `deleted ${deletes[0]?.url} — it has to be the token's user, whatever the body says`);
  expect(deletes[0]?.auth === `Bearer ${KEY}` && deletes[0]?.apikey === KEY, 'the delete was not sent with the service-role key');
}

// ---- every way in without a valid token deletes nothing
for (const [what, init, want] of [
  ['no token', {}, 401],
  ['a token Supabase does not know', { headers: { Authorization: 'Bearer forged' } }, 401],
  ['a GET', { method: 'GET', headers: { Authorization: 'Bearer good-token' } }, 405],
]) {
  const calls = supabase();
  const res = await call(init);
  expect(res.status === want, `${what}: answered ${res.status}, expected ${want}`);
  expect(!calls.some(c => c.method === 'DELETE'), `${what}: something was deleted`);
}

// ---- not set up yet, or Supabase unreachable: a clear answer, and nothing deleted
{
  const calls = supabase();
  const res = await call({ headers: { Authorization: 'Bearer good-token' } }, { ...env, SUPABASE_SERVICE_ROLE_KEY: undefined });
  expect(res.status === 503, `without the secret it answered ${res.status}, not 503`);
  expect(calls.length === 0, 'without the secret it still called Supabase');
}
{
  supabase({ down: true });
  const res = await call({ headers: { Authorization: 'Bearer good-token' } });
  expect(res.status === 502, `with Supabase down it answered ${res.status}, not 502`);
}

// ---- the rest of the site is untouched
{
  supabase();
  const res = await worker.fetch(new Request('https://viblyy.com/support'), env);
  expect(await res.text() === 'asset', 'a page no longer comes from the assets');
}

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}
console.log('OK — /api/account/delete deletes the token\'s own user with the service-role key, and nothing without a valid token');
