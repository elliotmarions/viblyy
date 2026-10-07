/**
 * The Worker's POST /api/account/registration refuses an account on a throwaway mail
 * address, lets every other address through, and answers nobody but WorkOS.
 *
 * WorkOS asks this route before it makes an account, and by default it refuses the sign-up
 * when the answer is missing or wrongly signed. So there are two ways to get this wrong, and
 * both are quiet: an answer that lets a ten-minute address in, and an answer WorkOS cannot
 * read, which keeps everyone out. This file runs the real worker/index.js with the question
 * signed as WorkOS signs it, and checks the verdict, the answer's own signature, and that an
 * ordinary mail provider is never on the list.
 *
 *   node tools/verify-account-registration.mjs
 */

import { createHmac } from 'node:crypto';
import worker from '../worker/index.js';
import { DISPOSABLE } from '../worker/disposable-domains.js';

const SECRET = 'actions_test_secret';
const problems = [];
const expect = (ok, what) => { if (!ok) problems.push(what); };

const hmac = (secret, text) => createHmac('sha256', secret).update(text).digest('hex');
const question = email => JSON.stringify({
  id: 'user_registration_action_context_01',
  object: 'user_registration_action_context',
  user_data: { object: 'user_data', email, name: null, first_name: 'A', last_name: 'B' },
  ip_address: '203.0.113.7',
  user_agent: 'Mozilla/5.0',
});

const env = { WORKOS_ACTIONS_SECRET: SECRET, ASSETS: { fetch: () => new Response('asset') } };
function ask(body, { secret = SECRET, at = Date.now(), header, method = 'POST', e = env } = {}) {
  const signature = header ?? `t=${at},v1=${hmac(secret, `${at}.${body}`)}`;
  return worker.fetch(new Request('https://viblyy.com/api/account/registration', {
    method, headers: { 'WorkOS-Signature': signature }, body: method === 'POST' ? body : undefined,
  }), e);
}

/** The verdict, once the answer has passed the checks WorkOS makes on it. */
async function verdict(email) {
  const res = await ask(question(email));
  expect(res.status === 200, `${email}: answered ${res.status}, not 200`);
  const answer = await res.json();
  expect(answer.object === 'user_registration_action_response', `${email}: the answer is a ${answer.object}`);
  expect(answer.signature === hmac(SECRET, `${answer.payload?.timestamp}.${JSON.stringify(answer.payload)}`),
    `${email}: the answer is not signed with the actions secret over its own payload`);
  expect(Math.abs(Date.now() - answer.payload?.timestamp) < 5000, `${email}: the answer's time is not now, in milliseconds`);
  return answer.payload;
}

// ---- a throwaway address is refused, with words for the person; under a listed domain and in capitals too
for (const email of ['someone@mailinator.com', 'someone@10minutemail.com', 'Someone@YOPmail.com', 'someone@inbox.guerrillamail.com']) {
  const payload = await verdict(email);
  expect(payload.verdict === 'Deny', `${email}: ${payload.verdict}, expected Deny`);
  expect(typeof payload.error_message === 'string' && payload.error_message.length > 0 && payload.error_message.length <= 500,
    `${email}: a refusal needs a message of at most 500 characters`);
}

// ---- an address a person keeps is let through, and the answer says nothing more than that
for (const email of ['someone@gmail.com', 'someone@outlook.com', 'someone@company.se', 'someone@notmailinator.com.example.org',
  'someone@mymailinator.com', '"odd@mailinator.com"@gmail.com']) {
  const payload = await verdict(email);
  expect(payload.verdict === 'Allow', `${email}: ${payload.verdict}, expected Allow`);
  expect(!('error_message' in payload), `${email}: an Allow carried a message`);
}

// ---- the list never names a provider people really have: one line would lock them all out
for (const domain of ['gmail.com', 'googlemail.com', 'outlook.com', 'hotmail.com', 'live.com', 'live.se', 'msn.com',
  'icloud.com', 'me.com', 'yahoo.com', 'proton.me', 'protonmail.com', 'fastmail.com', 'gmx.com', 'gmx.de', 'web.de',
  'aol.com', 'mail.com', 'zoho.com', 'hey.com', 'telia.com', 'duck.com', 'simplelogin.com', 'addy.io', 'mozmail.com',
  'privaterelay.appleid.com', 'com', 'se', 'co.uk']) {
  expect(!DISPOSABLE.has(domain), `the list refuses ${domain}`);
}
for (const domain of DISPOSABLE) {
  expect(/^[a-z0-9-]+(\.[a-z0-9-]+)+$/.test(domain), `the list holds "${domain}", which is not a lower-case domain`);
}

// ---- nothing is answered to a question WorkOS did not sign, now
const body = question('someone@gmail.com');
for (const [what, options, want] of [
  ['no signature', { header: '' }, 401],
  ['a signature made with another secret', { secret: 'someone_elses' }, 401],
  ['a signature for another body', { header: `t=${Date.now()},v1=${hmac(SECRET, `${Date.now()}.${question('x@gmail.com')}`)}` }, 401],
  ['a question from five minutes ago', { at: Date.now() - 5 * 60_000 }, 401],
  ['a question from five minutes ahead', { at: Date.now() + 5 * 60_000 }, 401],
  ['a GET', { method: 'GET' }, 405],
  ['no secret set', { e: { ...env, WORKOS_ACTIONS_SECRET: undefined } }, 503],
]) {
  const res = await ask(body, options);
  expect(res.status === want, `${what}: answered ${res.status}, expected ${want}`);
  expect(!(await res.text()).includes('verdict'), `${what}: a verdict was given`);
}

// ---- signed, but not the question: no verdict either
for (const [what, text] of [
  ['a body that is not JSON', 'hello'],
  ['another action', JSON.stringify({ object: 'authentication_action_context', user: { email: 'a@gmail.com' } })],
  ['a registration without an address', JSON.stringify({ object: 'user_registration_action_context', user_data: {} })],
]) {
  const res = await ask(text);
  expect(res.status === 400, `${what}: answered ${res.status}, expected 400`);
}

// ---- the rest of the site is untouched
{
  const res = await worker.fetch(new Request('https://viblyy.com/support'), env);
  expect(await res.text() === 'asset', 'a page no longer comes from the assets');
}

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}
console.log(`OK — /api/account/registration refuses the ${DISPOSABLE.size} throwaway domains, allows the rest, and answers only WorkOS`);
