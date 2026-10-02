/**
 * Holds the half of tools/canary-providers.mjs that needs no browser: what an
 * observation is taken to mean.
 *
 * The canary runs unattended and its whole value is in being believed, so the two ways
 * it can lie are the thing to hold. Calling a rebuilt page fine is the obvious one. The
 * other is calling a signed-out session a rebuilt page — that turns every expired cookie
 * into a false alarm, and the run after the third false alarm is not read.
 *
 * The observations here are the shapes `observe` produces, written out by hand. The
 * driver itself is measured against a real Chrome by `canary-providers.mjs --self-test`,
 * which stays out of this suite for the reason the probe-* files do.
 *
 *   node tools/verify-canary-verdict.mjs
 */

import { readFileSync } from 'node:fs';
import { PLAN, isCompletion, judge, patternToRegExp, providerFor, scrub, worthTelling } from './canary-providers.mjs';

const problems = [];
const expect = (what, got, want) => {
  if (JSON.stringify(got) !== JSON.stringify(want)) {
    problems.push(`${what}: got ${JSON.stringify(got)}, expected ${JSON.stringify(want)}`);
  }
};

const registry = JSON.parse(readFileSync(new URL('../extension/src/registry/providers.json', import.meta.url), 'utf8'));
const byId = id => registry.ai.find(p => p.id === id);

// ------------------------------------------------------------ the plan covers the registry

/*
  A provider with no entry in PLAN is reported `unknown` on every run, which is loud and
  correct — but it is cheaper to hear it here, on the commit that adds the provider.
*/
for (const p of registry.ai) {
  if (!PLAN[p.id]) problems.push(`${p.id} is in the registry and has no entry in PLAN — the canary cannot open it`);
}
for (const [id, plan] of Object.entries(PLAN)) {
  if (!byId(id)) { problems.push(`PLAN names ${id}, which is not in the registry`); continue; }
  if (plan.skip) continue;
  // The start address has to belong to the provider it is filed under, by the rule the
  // extension applies: first match wins, which is why claude-code sits before claude.
  expect(`${id}: the provider its start address resolves to`, providerFor(registry, plan.url), id);
}

// ------------------------------------------------------------ patterns

expect('scheme wildcard', patternToRegExp('*://claude.ai/*').test('https://claude.ai/chat/abc'), true);
expect('another host', patternToRegExp('*://claude.ai/*').test('https://evil.example/claude.ai/'), false);
expect('exact path', patternToRegExp('*://claude.ai/code').test('https://claude.ai/code/x'), false);
expect('a port is ignored', patternToRegExp('*://127.0.0.1/ok*').test('http://127.0.0.1:5123/ok'), true);
expect('a dot is a dot', patternToRegExp('*://chatgpt.com/*').test('https://chatgptxcom/'), false);

const chatgpt = byId('chatgpt');
expect('chatgpt: the completion request', isCompletion(chatgpt, 'https://chatgpt.com/backend-api/f/conversation'), true);
expect('chatgpt: networkExclude is honoured', isCompletion(chatgpt, 'https://chatgpt.com/backend-api/f/conversation/prepare'), false);

expect('ids leave the url',
  scrub('https://claude.ai/api/organizations/1b2c3d4e-aaaa-bbbb-cccc-1234567890ab/chat_conversations/9f8e7d6c5b4a3210/completion?x=secret'),
  'https://claude.ai/api/organizations/<id>/chat_conversations/<id>/completion?…');

// ------------------------------------------------------------ verdicts

const claude = byId('claude');
const plan = PLAN.claude;
const status = obs => judge(claude, plan, obs).status;
const changedFields = obs => judge(claude, plan, obs).checks.filter(c => c.status === 'changed').map(c => c.field);

const healthy = () => ({
  landedAs: 'claude', landedUrl: 'https://claude.ai/new', challenge: false, loginWall: false,
  composer: { found: true },
  turn: {
    typed: true, active: true, sentAt: 1000, networkAt: null,
    stop: { error: null, before: false, firstAt: 1300, goneAt: 6000, stuck: false },
    answer: { error: null, firstAt: 2000, chars: 240 },
    candidates: { stop: ['button[aria-label="Stop"]'], growth: ['div.x > p'], requests: [] },
  },
});

expect('a healthy turn', status(healthy()), 'ok');

// The user's own example: the stop button is rebuilt and the selector matches nothing.
{
  const obs = healthy();
  obs.turn.stop.firstAt = null;
  expect('a relabelled stop button', changedFields(obs), ['dom.stopButton']);
  const check = judge(claude, plan, obs).checks.find(c => c.field === 'dom.stopButton');
  expect('…and the report carries what the page offered', check.seen, ['button[aria-label="Stop"]']);
}
{
  const obs = healthy();
  obs.turn.answer.chars = 0;
  expect('a renamed answer container', changedFields(obs), ['dom.answerText']);
}
{
  const obs = healthy();
  obs.turn.stop.before = true;
  expect('a stop selector that matches an idle page', changedFields(obs), ['dom.stopButton']);
}
{
  const obs = healthy();
  obs.turn.stop.stuck = true;
  expect('a stop selector that never lets go', changedFields(obs), ['dom.stopButton']);
}
{
  const obs = healthy();
  obs.composer = { found: false };
  delete obs.turn;
  expect('a composer that is gone from a signed-in page', changedFields(obs), ['dom.input']);
}

// A network provider: the request moving is a change, and only for a provider that has one.
{
  const obs = healthy();
  obs.landedAs = 'chatgpt';
  const got = judge(chatgpt, PLAN.chatgpt, obs).checks.filter(c => c.status === 'changed').map(c => c.field);
  expect('chatgpt with no matching request', got, ['network']);
  obs.turn.networkAt = 1010;
  expect('chatgpt with one', judge(chatgpt, PLAN.chatgpt, obs).status, 'ok');
}

// ------------------------------------------------------------ and what is NOT a change

expect('signed out', status({ landedAs: null, landedUrl: 'https://claude.ai/login', loginWall: true, composer: { found: false } }), 'unknown');
expect('a bot check', status({ landedAs: 'claude', challenge: true, composer: { found: false } }), 'unknown');
expect('redirected somewhere else', status({ landedAs: null, landedUrl: 'https://example.com/', composer: { found: false } }), 'unknown');
expect('the driver throwing', status({ error: 'the browser closed' }), 'unknown');
{
  const obs = healthy();
  obs.turn = { typed: false, active: false };
  expect('nothing could be typed', status(obs), 'unknown');
}
{
  // Typed, sent, and the page did nothing: a rate limit or a dialog in the way. Every
  // selector would "match nothing" here, and none of them has been shown wrong.
  const obs = healthy();
  obs.turn = { typed: true, active: false, sentAt: 1000 };
  expect('a message that never went out', status(obs), 'unknown');
}
{
  // chatgpt.com, 2026-10-02: the stop button came up and stayed, and the prompt never left
  // the composer. The page moved, so the turn counts as active — and nothing was sent.
  const obs = healthy();
  obs.landedAs = 'chatgpt';
  obs.turn.unsent = true;
  obs.turn.stop = { error: null, before: false, firstAt: 1300, goneAt: null, stuck: true };
  obs.turn.answer = { error: null, firstAt: null, chars: 0 };
  expect('a message still in the composer', judge(chatgpt, PLAN.chatgpt, obs).status, 'unknown');

  // Text in the composer beside a turn that ran is not that: the fields were tested.
  obs.turn.networkAt = 1010;
  expect('…and not when the request went out',
    judge(chatgpt, PLAN.chatgpt, obs).checks.filter(c => c.status === 'changed').map(c => c.field),
    ['dom.stopButton', 'dom.answerText']);
}

expect('a skipped provider', judge(byId('cowork'), PLAN.cowork, {}).status, 'skipped');
expect('a provider nobody planned for', judge({ id: 'new-ai', match: ['*://new.example/*'] }, undefined, {}).status, 'unknown');
{
  // Code runs no turn, so its stop button is neither confirmed nor refuted — and the
  // result must not read as if it had been.
  const r = judge(byId('claude-code'), PLAN['claude-code'], { landedAs: 'claude-code', composer: { found: true } });
  expect('claude-code: composer only', r.status, 'ok');
  expect('claude-code: says the turn was not run', r.checks.some(c => c.field === 'turn' && c.status === 'not-run'), true);
  expect('claude-code: claims nothing about the stop button', r.checks.some(c => c.field === 'dom.stopButton'), false);
}

// ------------------------------------------------------------ what a scheduled run opens

{
  const run = (...pairs) => pairs.map(([id, s]) => ({ id, status: s }));
  expect('a change is told', worthTelling(run(['claude', 'changed']), run(['claude', 'changed'])), true);
  expect('a green run is not', worthTelling(run(['claude', 'ok'], ['cowork', 'skipped']), null), false);
  expect('a first unknown is told', worthTelling(run(['chatgpt', 'unknown']), null), true);
  expect('a session that expired overnight is told', worthTelling(run(['claude', 'unknown']), run(['claude', 'ok'])), true);
  expect('the same unknown as yesterday is not',
    worthTelling(run(['claude', 'ok'], ['chatgpt', 'unknown']), run(['claude', 'ok'], ['chatgpt', 'unknown'])), false);
}

if (problems.length) {
  console.error('verify-canary-verdict: FAIL');
  for (const p of problems) console.error(`  - ${p}`);
  process.exit(1);
}
console.log('verify-canary-verdict: ok');
