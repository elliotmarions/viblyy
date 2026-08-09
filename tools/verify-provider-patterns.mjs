/**
 * Flow — prövar providrarnas network- och abort-mönster mot riktiga URL:er
 *
 * Ett mönster som är för brett dämpar musiken när ingenting genereras, och ett
 * som är för smalt släpper aldrig. Båda felen ser ut som "tillägget är trasigt"
 * och ingetdera syns i koden — de syns bara mot de URL:er sajten faktiskt
 * skickar. Därför står URL:erna här, oförändrade ur inspektionsrapporterna.
 *
 * `patternToRegex` extraheras ur registry.js i stället för att kopieras hit, och
 * mönstren läses ur den bundlade providers.json. En kopia av något av dem hade
 * bara bevisat att kopian stämmer med sig själv.
 *
 * Kör:  node tools/verify-provider-patterns.mjs
 */

import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';

const here = dirname(fileURLToPath(import.meta.url));

const src = readFileSync(join(here, '../extension/src/background/registry.js'), 'utf8');
const fnSrc = src.match(/function patternToRegex\(pattern\) \{[\s\S]*?\n\}/);
if (!fnSrc) { console.error('hittade inte patternToRegex i registry.js'); process.exit(1); }
const patternToRegex = eval(`(${fnSrc[0].replace('function patternToRegex', 'function')})`);
const matches = (url, pats) => (pats ?? []).some(p => patternToRegex(p).test(url));

const registry = JSON.parse(readFileSync(join(here, '../extension/src/registry/providers.json'), 'utf8'));
const providerFor = id => {
  const p = (registry.ai ?? []).find(x => x.id === id);
  if (!p) { console.error(`ingen ${id}-post i registret`); process.exit(1); }
  return p;
};

// ---------------------------------------------------------------- fall
// net/abort: förväntat utfall. Allt annat ska falla utanför båda mönstren.

const G = 'https://gemini.google.com/_/BardChatUi/data';
const gq = 'source-path=%2Fapp%2F9bb04422b19cebb4&bl=boq_assistant-bard-web-server_20260802.16_p0&f.sid=-7580703027364369474&hl=sv&_reqid=3355834&rt=c';
const P = 'https://www.perplexity.ai';
const C = 'https://copilot.microsoft.com';

const suites = [
  {
    id: 'gemini',
    tabUrl: 'https://gemini.google.com/app/9bb04422b19cebb4',
    cases: [
      ['ström (StreamGenerate, hl=sv)',  `${G}/assistant.lamda.BardFrontendService/StreamGenerate?bl=x&f.sid=-758&hl=sv&_reqid=3255834&rt=c`, { net: true }],
      ['ström (engelskt gränssnitt)',    `${G}/assistant.lamda.BardFrontendService/StreamGenerate?bl=x&hl=en-US&_reqid=1&rt=c`,                  { net: true }],
      ['AVBROTT rpcids=NkpXw',           `${G}/batchexecute?rpcids=NkpXw&${gq}`,                                                                  { abort: true }],
      ['avbrott, omkastad ordning',      `${G}/batchexecute?source-path=%2Fapp%2Fx&rpcids=NkpXw&rt=c`,                                            { abort: true }],
      ['avbrott, batchat med andra',     `${G}/batchexecute?rpcids=NkpXw,aPya6c&${gq}`,                                                           { abort: true }],
      ['brus rpcids=ESY5D',              `${G}/batchexecute?rpcids=ESY5D&${gq}`,                                                                  {}],
      ['brus rpcids=aPya6c',             `${G}/batchexecute?rpcids=aPya6c&${gq}`,                                                                 {}],
      ['brus rpcids=VxUbXb',             `${G}/batchexecute?rpcids=VxUbXb&${gq}`,                                                                 {}],
      ['bundle (annan värd)',            'https://gemini.gstatic.com/_/boq-bard-web/_/r/XytT4kFAhW4.json',                                        {}],
      ['telemetri play.google.com',      'https://play.google.com/log?format=json&hasfast=true&authuser=0',                                       {}],
    ],
  },
  {
    id: 'perplexity',
    tabUrl: 'https://www.perplexity.ai/search/nagot-d100-4e57-962b-nagot',
    cases: [
      ['ström (perplexity_ask)',         `${P}/rest/sse/perplexity_ask`,                                            { net: true }],
      ['ström med query',                `${P}/rest/sse/perplexity_ask?version=2.18&source=default`,                 { net: true }],
      ['AVBROTT (perplexity_terminate)', `${P}/rest/sse/perplexity_terminate?version=2.18&source=default`,           { abort: true }],
      // Fällan: samma /rest/sse/-prefix, men en långlivad ström som spänner över
      // flera turer. Matchar den network hålls musiken dämpad kontinuerligt.
      ['FÄLLA recent_thread_updates',    `${P}/rest/sse/recent_thread_updates`,                                      {}],
      ['brus ask-complete',              `${P}/rest/visitor/ask-complete`,                                           {}],
      ['brus rate-limit/status',         `${P}/rest/rate-limit/status?version=2.18&source=default`,                  {}],
      ['brus thread/list_recent',        `${P}/rest/thread/list_recent?exclude_asi=false&version=2.18`,              {}],
      ['brus auth/session',              `${P}/api/auth/session?version=2.18&source=default`,                        {}],
      ['telemetri datadog',              'https://browser-intake-datadoghq.com/api/v2/rum?ddsource=browser',         {}],
      ['telemetri singular',             'https://sdk-api-v1.singular.net/api/v1/event?custom_user_id=x',            {}],
      ['suggest-websocket (annan värd)', 'wss://suggest.perplexity.ai/suggest/ws',                                   {}],
    ],
  },
  {
    // Copilot har varken network eller abort, och det är hela poängen: svaret går
    // över WebSocket som webRequest inte ser. Varje fall nedan ska därför falla
    // utanför båda mönstren — sviten är en spärr mot att någon "fixar" den
    // saknade nätverkssignalen genom att lägga till ett mönster på origin.
    id: 'copilot',
    tabUrl: 'https://copilot.microsoft.com/chats/wFSZGT5iasB3KcWPPfxtV',
    cases: [
      ['FÄLLA telemetri /cl/collect', `${C}/cl/eus-b/collect`,                                                    {}],
      ['FÄLLA autosuggest vid skrift', `${C}/c/api/conversations/<id>/autosuggest?query=hej&features=x`,           {}],
      ['chat-socket (ej synlig för webRequest)', `wss://copilot.microsoft.com/c/api/chat?api-version=2&clientSessionId=x`, {}],
      ['telemetri OneCollector',      'https://browser.events.data.microsoft.com/OneCollector/1.0/?cors=true',     {}],
    ],
  },
];

// ---------------------------------------------------------------- körning

let fail = 0;

for (const suite of suites) {
  const p = providerFor(suite.id);
  console.log(`\n${'='.repeat(74)}\n${p.label}  —  network: ${p.network?.join(', ') ?? '(ingen)'}\n${' '.repeat(p.label.length)}     abort:   ${p.abort?.join(', ') ?? '(ingen)'}\n${'='.repeat(74)}`);

  for (const [name, url, exp] of suite.cases) {
    const got = { net: matches(url, p.network), abort: matches(url, p.abort) };
    const want = { net: !!exp.net, abort: !!exp.abort };
    const ok = got.net === want.net && got.abort === want.abort;
    if (!ok) fail++;
    const label = want.net ? 'network' : want.abort ? 'abort' : 'ingen';
    const utfall = got.net ? 'network' : got.abort ? 'abort' : 'ingen';
    console.log(`  ${ok ? '✓' : '✗ FEL'}  ${name.padEnd(34)} vill: ${label.padEnd(8)} fick: ${utfall}`);
  }

  // Flikens URL måste träffa match-mönstret, annars hittas providern aldrig.
  const tabOk = matches(suite.tabUrl, p.match);
  if (!tabOk) fail++;
  console.log(`  ${tabOk ? '✓' : '✗ FEL'}  flik-URL träffar match-mönstret`);

  // onRequestStart testar abort före completion, men överlapp vore ändå ett fel.
  const overlap = (p.abort ?? []).some(a => matches(a.replace(/\*/g, 'x'), p.network));
  if (overlap) { fail++; console.log('  ✗ FEL  abort överlappar network'); }
  else console.log('  ✓  abort överlappar inte network');
}

console.log(fail ? `\n${fail} FEL` : `\nAlla fall gröna (register version ${registry.version}).`);
process.exit(fail ? 1 : 0);
