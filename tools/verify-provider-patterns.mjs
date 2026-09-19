/**
 * Viblyy — tests the providers' network and abort patterns against real URLs
 *
 * A pattern that is too broad ducks the music when nothing is being generated, and one
 * that is too narrow never releases. Both failures look like "the extension is broken"
 * and neither is visible in the code — they are only visible against the URLs the site
 * actually sends. Hence the URLs are here, unchanged from the inspection reports.
 *
 * `patternToRegex` is extracted from registry.js rather than copied here, and the
 * patterns are read from the bundled providers.json. A copy of either would only have
 * proved that the copy agrees with itself.
 *
 * The outcome is computed against the WHOLE registry, not one provider at a time. That
 * is what `ai-detector.js` does, and the difference isn't cosmetic: an entry whose
 * pattern swallowed another provider's traffic would have looked green in a test that
 * only asked "does gemini match this?" — the failure arises at the neighbour's. Abort
 * is tested before network for the same reason as in `onRequestStart`.
 *
 * Run:  node tools/verify-provider-patterns.mjs
 */

import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';

const here = dirname(fileURLToPath(import.meta.url));

const src = readFileSync(join(here, '../extension/src/background/registry.js'), 'utf8');
const fnSrc = src.match(/function patternToRegex\(pattern\) \{[\s\S]*?\n\}/);
if (!fnSrc) { console.error('could not find patternToRegex in registry.js'); process.exit(1); }
const patternToRegex = eval(`(${fnSrc[0].replace('function patternToRegex', 'function')})`);
const matches = (url, pats) => (pats ?? []).some(p => patternToRegex(p).test(url));

const registry = JSON.parse(readFileSync(join(here, '../extension/src/registry/providers.json'), 'utf8'));
const ai = registry.ai ?? [];
const providerFor = id => {
  const p = ai.find(x => x.id === id);
  if (!p) { console.error(`no ${id} entry in the registry`); process.exit(1); }
  return p;
};

// ---------------------------------------------------------------- the registry's logic
// Mirrors ai-detector.js. If that changes, this has to change too, and that is
// deliberately cheaper than letting the test believe something other than production.

/** `providerFor(url)` in ai-detector.js: the first network hit that isn't excluded. */
function networkOwner(url) {
  for (const p of ai) {
    if (!matches(url, p.network)) continue;
    if (matches(url, p.networkExclude)) return null;
    return p.id;
  }
  return null;
}

/** `onRequestStart`: abort is tested across all providers, before completion. */
function abortOwner(url) {
  for (const p of ai) if (p.abort?.length && matches(url, p.abort)) return p.id;
  return null;
}

/** `providerForTabUrl`: the first match hit wins — the order carries meaning. */
function tabOwner(url) {
  return ai.find(p => matches(url, p.match))?.id ?? null;
}

// ---------------------------------------------------------------- cases
// net/abort: expected outcome, `true` = the suite's own provider. Everything else must
// fall outside both patterns, at every provider in the registry.

const A = 'https://claude.ai/api/organizations/11111111-2222-3333-4444-555555555555';
const CONV = `${A}/chat_conversations/66666666-7777-8888-9999-000000000000`;
const O = 'https://chatgpt.com/backend-api';
const G = 'https://gemini.google.com/_/BardChatUi/data';
const gq = 'source-path=%2Fapp%2F9bb04422b19cebb4&bl=boq_assistant-bard-web-server_20260802.16_p0&f.sid=-7580703027364369474&hl=sv&_reqid=3355834&rt=c';
const P = 'https://www.perplexity.ai';
const C = 'https://copilot.microsoft.com';

const suites = [
  {
    id: 'claude',
    tabUrl: 'https://claude.ai/chat/66666666-7777-8888-9999-000000000000',
    // No network and no abort since 2026-09-19: the chat left chat_conversations for an
    // RPC stream that stays open for the whole conversation, and the stop button is the
    // completion signal, as on cowork. Its old endpoints stay here as cases that must
    // match nobody, and its new ones join them — a pattern on the open stream would read
    // as a turn that never ends.
    cases: [
      ['old stream (completion)',        `${CONV}/completion`,                                        {}],
      ['old abort (stop_response)',      `${CONV}/stop_response`,                                     {}],
      ['RPC send (PerformAction)',       'https://claude.ai/claudeai-rpc/anthropic.bard.api.v1alpha.ConversationService/PerformAction', {}],
      ['RPC stream (StreamTimeline)',    'https://claude.ai/claudeai-rpc/anthropic.bard.api.v1alpha.ConversationService/StreamTimeline', {}],
      ['title generation',               `${CONV}/title`,                                             {}],
      ['refetching the thread',          `${CONV}?tree=True&rendering_mode=messages`,                 {}],
      ['bootstrap the organisation',      A,                                                           {}],
      ['bootstrap memory',               `${A}/memory/settings`,                                      {}],
      ['bootstrap notifications',        `${A}/notification/preferences`,                             {}],
      ['bootstrap skills',               `${A}/skills/list-skills`,                                   {}],
      ['artifacts',                      `${A}/artifacts/12345678-90ab-cdef-1234-567890abcdef/versions`, {}],
      ['telemetry event_logging',        'https://claude.ai/api/event_logging/v2/batch',               {}],
      ['telemetry datadog',              'https://browser-intake-datadoghq.com/api/v2/rum?ddsource=browser', {}],
      ['telemetry a-api',                'https://a-api.anthropic.com/v1/m',                          {}],
    ],
  },
  {
    // Claude Code has neither network nor abort: the answer goes over WebSocket, which
    // webRequest never sees, and the stop button is the completion signal. The suite is
    // a guard against anyone "fixing" the missing signal with a pattern on claude.ai —
    // such a pattern would have swallowed all of claude's traffic into the bargain.
    id: 'claude-code',
    tabUrl: 'https://claude.ai/code/66666666-7777-8888-9999-000000000000',
    cases: [
      ['stream (not visible to webRequest)', 'wss://claude.ai/v1/sessions/ws/66666666/subscribe',      {}],
      // Claude's old completion endpoint belongs to nobody now. If it lands here, someone
      // has given claude-code a network pattern, and tier 2 stops applying.
      ["claude's old completion",         `${CONV}/completion`,                                        {}],
    ],
  },
  {
    id: 'chatgpt',
    tabUrl: 'https://chatgpt.com/c/66666666-7777-8888-9999-000000000000',
    cases: [
      ['stream (/f/conversation)',       `${O}/f/conversation`,                                       { net: true }],
      ['ABORT (stop_conversation)',    `${O}/stop_conversation`,                                    { abort: true }],
      // The dangerous one: fires within a second of the stream closing. Without the
      // exclusion on one further slash it reads as a new generation.
      ['TRAP /f/conversation/prepare',   `${O}/f/conversation/prepare`,                               {}],
      ['stream_status',                  `${O}/conversation/66666666/stream_status`,                  {}],
      ['textdocs',                       `${O}/conversation/66666666/textdocs`,                       {}],
      ['bot check sentinel',             `${O}/sentinel/ping`,                                        {}],
      ['bot check chat-requirements',    `${O}/chat-requirements/prepare`,                            {}],
      ['bootstrap sources_dropdown',     `${O}/apps/sources_dropdown`,                                {}],
      ['telemetry ces',                  'https://chatgpt.com/ces/v1/t',                              {}],
      ['telemetry ces flush',            'https://chatgpt.com/ces/statsc/flush',                      {}],
    ],
  },
  {
    id: 'gemini',
    tabUrl: 'https://gemini.google.com/app/9bb04422b19cebb4',
    cases: [
      ['stream (StreamGenerate, hl=sv)', `${G}/assistant.lamda.BardFrontendService/StreamGenerate?bl=x&f.sid=-758&hl=sv&_reqid=3255834&rt=c`, { net: true }],
      ['stream (English interface)',     `${G}/assistant.lamda.BardFrontendService/StreamGenerate?bl=x&hl=en-US&_reqid=1&rt=c`,                  { net: true }],
      ['ABORT rpcids=NkpXw',           `${G}/batchexecute?rpcids=NkpXw&${gq}`,                                                                  { abort: true }],
      ['abort, reversed order',          `${G}/batchexecute?source-path=%2Fapp%2Fx&rpcids=NkpXw&rt=c`,                                            { abort: true }],
      ['abort, batched with others',     `${G}/batchexecute?rpcids=NkpXw,aPya6c&${gq}`,                                                           { abort: true }],
      ['noise rpcids=ESY5D',              `${G}/batchexecute?rpcids=ESY5D&${gq}`,                                                                  {}],
      ['noise rpcids=aPya6c',             `${G}/batchexecute?rpcids=aPya6c&${gq}`,                                                                 {}],
      ['noise rpcids=VxUbXb',             `${G}/batchexecute?rpcids=VxUbXb&${gq}`,                                                                 {}],
      ['bundle (other host)',            'https://gemini.gstatic.com/_/boq-bard-web/_/r/XytT4kFAhW4.json',                                        {}],
      ['telemetry play.google.com',      'https://play.google.com/log?format=json&hasfast=true&authuser=0',                                       {}],
    ],
  },
  {
    id: 'perplexity',
    tabUrl: 'https://www.perplexity.ai/search/nagot-d100-4e57-962b-nagot',
    cases: [
      ['stream (perplexity_ask)',        `${P}/rest/sse/perplexity_ask`,                                            { net: true }],
      ['stream with query',              `${P}/rest/sse/perplexity_ask?version=2.18&source=default`,                 { net: true }],
      ['ABORT (perplexity_terminate)', `${P}/rest/sse/perplexity_terminate?version=2.18&source=default`,           { abort: true }],
      // The trap: the same /rest/sse/ prefix, but a long-lived stream spanning several
      // turns. If it matches network, the music is held down continuously.
      ['TRAP recent_thread_updates',     `${P}/rest/sse/recent_thread_updates`,                                      {}],
      ['noise ask-complete',             `${P}/rest/visitor/ask-complete`,                                           {}],
      ['noise rate-limit/status',        `${P}/rest/rate-limit/status?version=2.18&source=default`,                  {}],
      ['noise thread/list_recent',       `${P}/rest/thread/list_recent?exclude_asi=false&version=2.18`,              {}],
      ['noise auth/session',             `${P}/api/auth/session?version=2.18&source=default`,                        {}],
      ['telemetry datadog',              'https://browser-intake-datadoghq.com/api/v2/rum?ddsource=browser',         {}],
      ['telemetry singular',             'https://sdk-api-v1.singular.net/api/v1/event?custom_user_id=x',            {}],
      ['suggest websocket (other host)', 'wss://suggest.perplexity.ai/suggest/ws',                                   {}],
    ],
  },
  {
    // Copilot has neither network nor abort, and that is the whole point: the answer goes
    // over WebSocket, which webRequest doesn't see. Every case below must therefore fall
    // outside both patterns — the suite is a guard against anyone "fixing" the missing
    // network signal by adding a pattern on the origin.
    id: 'copilot',
    tabUrl: 'https://copilot.microsoft.com/chats/wFSZGT5iasB3KcWPPfxtV',
    cases: [
      ['TRAP telemetry /cl/collect', `${C}/cl/eus-b/collect`,                                                    {}],
      ['TRAP autosuggest while typing', `${C}/c/api/conversations/<id>/autosuggest?query=hello&features=x`,        {}],
      ['chat socket (not visible to webRequest)', `wss://copilot.microsoft.com/c/api/chat?api-version=2&clientSessionId=x`, {}],
      ['telemetry OneCollector',      'https://browser.events.data.microsoft.com/OneCollector/1.0/?cors=true',     {}],
    ],
  },
];

/**
 * Provider selection per tab URL. The first match hit wins, so the order in the registry
 * carries meaning: `claude-code` must come before `claude`, because claude's
 * `*://claude.ai/*` matches `/code/` too. If they swap, the Code tab gets claude's
 * network signal — which never fires, because the answer goes over WebSocket — and tier 2
 * stops applying without anything looking broken.
 */
const tabCases = [
  ['claude.ai/code (no session)',     'https://claude.ai/code',                              'claude-code'],
  ['claude.ai/code?query',            'https://claude.ai/code?onboarding=1',                 'claude-code'],
  ['claude.ai/code/<session>',        'https://claude.ai/code/66666666-7777-8888-9999-0000', 'claude-code'],
  // Cowork has the same trap as Code: claude's `*://claude.ai/*` swallows /cowork/, and
  // if Cowork inherits claude's network pattern it never fires — Cowork doesn't go
  // through chat_conversations. The consequence is not silence but the undo in
  // noteUserSent firing mid-answer and ducking while the stop button is still up.
  ['claude.ai/cowork (no session)',   'https://claude.ai/cowork',                            'cowork'],
  ['claude.ai/cowork?query',          'https://claude.ai/cowork?new=1',                      'cowork'],
  ['claude.ai/cowork/<session>',      'https://claude.ai/cowork/cse_01KksfzsJ9RaamniePCLinc5', 'cowork'],
  ['claude.ai/chat/<id>',             'https://claude.ai/chat/66666666-7777-8888-9999-0000', 'claude'],
  ['claude.ai/ (rot)',                'https://claude.ai/',                                  'claude'],
  ['claude.ai/new',                   'https://claude.ai/new',                               'claude'],
  ['claude.ai/projects/<id>',         'https://claude.ai/project/66666666-7777',             'claude'],
  ['chatgpt.com/c/<id>',              'https://chatgpt.com/c/66666666-7777',                 'chatgpt'],
  ['gemini.google.com/app/<id>',      'https://gemini.google.com/app/9bb04422b19cebb4',      'gemini'],
  ['perplexity.ai/search/<slug>',     'https://www.perplexity.ai/search/nagot-d100',         'perplexity'],
  ['copilot.microsoft.com/chats/<id>', 'https://copilot.microsoft.com/chats/wFSZGT5iasB3',   'copilot'],
  ['unknown site',                    'https://example.com/chat',                            null],
  // Music tabs must never be read as AI services: a music tab that happened to match
  // would become the controlling AI tab under rule 5 and could duck itself.
  ['music tab open.spotify.com',     'https://open.spotify.com/track/abc',                  null],
  ['music tab music.youtube.com',    'https://music.youtube.com/watch?v=abc',               null],
];

// ---------------------------------------------------------------- run

let fail = 0;

for (const suite of suites) {
  const p = providerFor(suite.id);
  const head = `${p.label}  —  network: ${p.network?.join(', ') ?? '(none)'}`;
  console.log(`\n${'='.repeat(78)}\n${head}\n${' '.repeat(p.label.length)}     abort:   ${p.abort?.join(', ') ?? '(none)'}`);
  if (p.networkExclude?.length) console.log(`${' '.repeat(p.label.length)}     utesluter: ${p.networkExclude.join(', ')}`);
  console.log('='.repeat(78));

  for (const [name, url, exp] of suite.cases) {
    const want = {
      net: exp.net === true ? suite.id : (exp.net ?? null),
      abort: exp.abort === true ? suite.id : (exp.abort ?? null),
    };
    const got = { abort: abortOwner(url), net: null };
    // Abort wins, exactly as in onRequestStart — it is tested before completion.
    if (!got.abort) got.net = networkOwner(url);

    const ok = got.net === want.net && got.abort === want.abort;
    if (!ok) fail++;
    const show = o => o.abort ? `abort:${o.abort}` : o.net ? `network:${o.net}` : 'none';
    console.log(`  ${ok ? '✓' : '✗ FAIL'}  ${name.padEnd(36)} want: ${show(want).padEnd(18)} got: ${show(got)}`);
  }

  // The tab URL must hit the match pattern, otherwise the provider is never found.
  const tabOk = matches(suite.tabUrl, p.match);
  if (!tabOk) fail++;
  console.log(`  ${tabOk ? '✓' : '✗ FAIL'}  the tab URL hits the match pattern`);

  // onRequestStart tests abort before completion, but an overlap would still be a bug.
  const overlap = (p.abort ?? []).some(a => matches(a.replace(/\*/g, 'x'), p.network));
  if (overlap) { fail++; console.log('  ✗ FAIL  abort overlaps network'); }
  else console.log('  ✓  abort does not overlap network');
}

console.log(`\n${'='.repeat(78)}\nProvider selection per tab URL  —  the first match hit wins\n${'='.repeat(78)}`);

for (const [name, url, want] of tabCases) {
  const got = tabOwner(url);
  const ok = got === want;
  if (!ok) fail++;
  console.log(`  ${ok ? '✓' : '✗ FAIL'}  ${name.padEnd(36)} want: ${String(want).padEnd(14)} got: ${String(got)}`);
}

// Every AI provider must have a signal that can end a turn. Without network and without
// stopButton there is none — the music is never ducked, and the entry still looks whole.
console.log(`\n${'='.repeat(78)}\nEvery provider has a completion signal\n${'='.repeat(78)}`);

for (const p of ai) {
  const viaNetwork = (p.network?.length ?? 0) > 0 && p.completion !== 'dom';
  const viaDom = p.completion === 'dom' && !!p.dom?.stopButton;
  const ok = viaNetwork || viaDom;
  if (!ok) fail++;
  const how = viaNetwork ? 'network' : viaDom ? 'dom (stop button)' : 'NONE';
  console.log(`  ${ok ? '✓' : '✗ FAIL'}  ${p.id.padEnd(14)} completion: ${how}`);

  // completion "dom" without confirmWithinMs: 0 means the undo in noteUserSent waits
  // for a request that never comes, and ducks in the middle of the answer.
  if (p.completion === 'dom' && p.send?.confirmWithinMs !== 0) {
    fail++;
    console.log(`  ✗ FAIL  ${p.id}: completion "dom" requires confirmWithinMs: 0`);
  }
}

/*
  A URL THAT ONLY CONTAINS A PROVIDER'S ADDRESS IS NOT THAT PROVIDER.

  `patternToRegex` turns `*` into `.*`, and the leading `*` of a match pattern is the
  SCHEME — one word, not "anything at all". Left as `.*` it also matches everything
  before a scheme that appears later in the string, so `*://claude.ai/*` matched
  `https://evil.example/r?next=https://claude.ai/chat`: the wildcard ate the real host
  and the pattern found its own text in the query.

  What that is worth to someone depends on permissions, which is why it sat here
  unnoticed: injection needs host permission for the page, and nobody grants that to a
  redirector. What it decides regardless is IDENTITY — which provider a tab is held to
  be, and therefore which domain a duck is recorded against in the support log. A tab
  that is not claude.ai must not be able to describe itself as claude.ai.

  Chrome's own grammar is the measure: `*` in the scheme means http or https and
  nothing else, so the scheme is matched as a scheme and the wildcards that remain are
  the ones in the host and the path.
*/
console.log(`\n${'='.repeat(78)}\nA provider's address inside another URL is not that provider\n${'='.repeat(78)}`);

const impostors = [
  ['in the query', '*://claude.ai/*', 'https://evil.example/r?next=https://claude.ai/chat'],
  ['in the fragment', '*://claude.ai/*', 'https://evil.example/page#x://claude.ai/y'],
  ['in the path', '*://open.spotify.com/*', 'https://evil.example/t/://open.spotify.com/album'],
  ['as a subdomain suffix', '*://claude.ai/*', 'https://claude.ai.evil.example/chat'],
  ['with a scheme of its own', '*://chatgpt.com/*', 'javascript://chatgpt.com/x'],
];

for (const [what, pattern, url] of impostors) {
  const hit = matches(url, [pattern]);
  if (hit) fail++;
  console.log(`  ${hit ? '✗ FAIL' : '✓'}  ${what.padEnd(24)} ${pattern} must not match ${url}`);
}

// The other half: the real ones still match, on both schemes and with the paths the
// registry actually carries. A matcher that refuses everything would pass the block
// above and break every provider.
const genuine = [
  ['https', '*://claude.ai/*', 'https://claude.ai/chat'],
  ['http', '*://claude.ai/*', 'http://claude.ai/chat'],
  ['a path with a query', '*://claude.ai/code?*', 'https://claude.ai/code?session=1'],
  ['a fixed scheme', 'https://music.example.com/*', 'https://music.example.com/track/1'],
  ['a host wildcard', '*://*.example.com/*', 'https://music.example.com/track'],
];

for (const [what, pattern, url] of genuine) {
  const hit = matches(url, [pattern]);
  if (!hit) fail++;
  console.log(`  ${hit ? '✓' : '✗ FAIL'}  ${what.padEnd(24)} ${pattern} must match ${url}`);
}

console.log(fail ? `\n${fail} FAILED` : `\nAll cases green (registry version ${registry.version}).`);
process.exit(fail ? 1 : 0);
