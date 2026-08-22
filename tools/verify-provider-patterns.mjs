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
 * Utfallet räknas ut mot HELA registret, inte mot en provider i taget. Det är så
 * `ai-detector.js` gör, och skillnaden är inte kosmetisk: en post vars mönster
 * svalde en annan providers trafik hade sett grön ut i en test som bara frågade
 * "matchar gemini det här?" — felet uppstår ju hos grannen. Abort testas före
 * network av samma skäl som i `onRequestStart`.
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
const ai = registry.ai ?? [];
const providerFor = id => {
  const p = ai.find(x => x.id === id);
  if (!p) { console.error(`ingen ${id}-post i registret`); process.exit(1); }
  return p;
};

// ---------------------------------------------------------------- registrets logik
// Speglar ai-detector.js. Ändras den där måste den ändras här, och det är
// avsiktligt billigare än att låta testet tro något annat än produktionskoden.

/** `providerFor(url)` i ai-detector.js: första network-träffen som inte utesluts. */
function networkOwner(url) {
  for (const p of ai) {
    if (!matches(url, p.network)) continue;
    if (matches(url, p.networkExclude)) return null;
    return p.id;
  }
  return null;
}

/** `onRequestStart`: abort prövas över alla providers, före completion. */
function abortOwner(url) {
  for (const p of ai) if (p.abort?.length && matches(url, p.abort)) return p.id;
  return null;
}

/** `providerForTabUrl`: första match-träffen vinner — ordningen är betydelsebärande. */
function tabOwner(url) {
  return ai.find(p => matches(url, p.match))?.id ?? null;
}

// ---------------------------------------------------------------- fall
// net/abort: förväntat utfall, `true` = suitens egen provider. Allt annat ska
// falla utanför båda mönstren, hos varenda provider i registret.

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
    cases: [
      ['ström (completion)',             `${CONV}/completion`,                                        { net: true }],
      ['ström med query',                `${CONV}/completion?rendering_mode=messages`,                 { net: true }],
      ['AVBROTT (stop_response)',        `${CONV}/stop_response`,                                     { abort: true }],
      // Fällan: POST under samma prefix som completion, fyrar ~1,4 s efter send.
      // Utan networkExclude läses den som en ny generering och musiken kommer
      // tillbaka i samma stund som den skulle dämpas.
      ['FÄLLA titelgenerering',          `${CONV}/title`,                                             {}],
      ['omhämtning av tråden',           `${CONV}?tree=True&rendering_mode=messages`,                 {}],
      ['bootstrap organisationen',       A,                                                           {}],
      ['bootstrap memory',               `${A}/memory/settings`,                                      {}],
      ['bootstrap notifieringar',        `${A}/notification/preferences`,                             {}],
      ['bootstrap skills',               `${A}/skills/list-skills`,                                   {}],
      ['artifacts',                      `${A}/artifacts/12345678-90ab-cdef-1234-567890abcdef/versions`, {}],
      ['telemetri event_logging',        'https://claude.ai/api/event_logging/v2/batch',               {}],
      ['telemetri datadog',              'https://browser-intake-datadoghq.com/api/v2/rum?ddsource=browser', {}],
      ['telemetri a-api',                'https://a-api.anthropic.com/v1/m',                          {}],
    ],
  },
  {
    // Claude Code har varken network eller abort: svaret går över WebSocket som
    // webRequest aldrig ser, och stopp-knappen är completion-signalen. Sviten är
    // en spärr mot att någon "fixar" den saknade signalen med ett mönster på
    // claude.ai — ett sådant hade svalt hela claudes trafik på köpet.
    id: 'claude-code',
    tabUrl: 'https://claude.ai/code/66666666-7777-8888-9999-000000000000',
    cases: [
      ['ström (ej synlig för webRequest)', 'wss://claude.ai/v1/sessions/ws/66666666/subscribe',        {}],
      // Claudes completion tillhör claude, inte claude-code. Faller den hit har
      // någon gett claude-code ett network-mönster, och tier 2 slutar gälla.
      ['claudes completion tillhör claude', `${CONV}/completion`,                                      { net: 'claude' }],
    ],
  },
  {
    id: 'chatgpt',
    tabUrl: 'https://chatgpt.com/c/66666666-7777-8888-9999-000000000000',
    cases: [
      ['ström (/f/conversation)',        `${O}/f/conversation`,                                       { net: true }],
      ['AVBROTT (stop_conversation)',    `${O}/stop_conversation`,                                    { abort: true }],
      // Den farliga: fyrar inom en sekund från att strömmen stänger. Utan
      // uteslutningen på ytterligare ett snedstreck läses den som ny generering.
      ['FÄLLA /f/conversation/prepare',  `${O}/f/conversation/prepare`,                               {}],
      ['stream_status',                  `${O}/conversation/66666666/stream_status`,                  {}],
      ['textdocs',                       `${O}/conversation/66666666/textdocs`,                       {}],
      ['bot-kontroll sentinel',          `${O}/sentinel/ping`,                                        {}],
      ['bot-kontroll chat-requirements', `${O}/chat-requirements/prepare`,                            {}],
      ['bootstrap sources_dropdown',     `${O}/apps/sources_dropdown`,                                {}],
      ['telemetri ces',                  'https://chatgpt.com/ces/v1/t',                              {}],
      ['telemetri ces flush',            'https://chatgpt.com/ces/statsc/flush',                      {}],
    ],
  },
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

/**
 * Providerval per flik-URL. Första match-träffen vinner, så ordningen i registret
 * är betydelsebärande: `claude-code` måste ligga före `claude`, eftersom claudes
 * `*://claude.ai/*` matchar även `/code/`. Går de om varandra får Code-fliken
 * claudes nätverkssignal — som aldrig fyrar, eftersom svaret går över WebSocket —
 * och tier 2 slutar gälla utan att något ser trasigt ut.
 */
const tabCases = [
  ['claude.ai/code (utan session)',   'https://claude.ai/code',                              'claude-code'],
  ['claude.ai/code?query',            'https://claude.ai/code?onboarding=1',                 'claude-code'],
  ['claude.ai/code/<session>',        'https://claude.ai/code/66666666-7777-8888-9999-0000', 'claude-code'],
  // Cowork har samma fälla som Code: claudes `*://claude.ai/*` sväljer /cowork/,
  // och ärver Cowork claudes nätverksmönster fyrar det aldrig — Cowork går inte
  // genom chat_conversations. Följden är inte tystnad utan att ångern i
  // noteUserSent löser ut mitt i svaret och dämpar medan stopp-knappen står kvar.
  ['claude.ai/cowork (utan session)', 'https://claude.ai/cowork',                            'cowork'],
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
  ['okänd sajt',                      'https://example.com/chat',                            null],
  // Musikflikar får aldrig läsas som AI-tjänster: en musikflik som råkade matcha
  // skulle bli styrande AI-flik i regel 5 och kunna dämpa sig själv.
  ['musikflik open.spotify.com',      'https://open.spotify.com/track/abc',                  null],
  ['musikflik music.youtube.com',     'https://music.youtube.com/watch?v=abc',               null],
];

// ---------------------------------------------------------------- körning

let fail = 0;

for (const suite of suites) {
  const p = providerFor(suite.id);
  const head = `${p.label}  —  network: ${p.network?.join(', ') ?? '(ingen)'}`;
  console.log(`\n${'='.repeat(78)}\n${head}\n${' '.repeat(p.label.length)}     abort:   ${p.abort?.join(', ') ?? '(ingen)'}`);
  if (p.networkExclude?.length) console.log(`${' '.repeat(p.label.length)}     utesluter: ${p.networkExclude.join(', ')}`);
  console.log('='.repeat(78));

  for (const [name, url, exp] of suite.cases) {
    const want = {
      net: exp.net === true ? suite.id : (exp.net ?? null),
      abort: exp.abort === true ? suite.id : (exp.abort ?? null),
    };
    const got = { abort: abortOwner(url), net: null };
    // Abort vinner, precis som i onRequestStart — den prövas före completion.
    if (!got.abort) got.net = networkOwner(url);

    const ok = got.net === want.net && got.abort === want.abort;
    if (!ok) fail++;
    const show = o => o.abort ? `abort:${o.abort}` : o.net ? `network:${o.net}` : 'ingen';
    console.log(`  ${ok ? '✓' : '✗ FEL'}  ${name.padEnd(36)} vill: ${show(want).padEnd(18)} fick: ${show(got)}`);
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

console.log(`\n${'='.repeat(78)}\nProviderval per flik-URL  —  första match-träffen vinner\n${'='.repeat(78)}`);

for (const [name, url, want] of tabCases) {
  const got = tabOwner(url);
  const ok = got === want;
  if (!ok) fail++;
  console.log(`  ${ok ? '✓' : '✗ FEL'}  ${name.padEnd(36)} vill: ${String(want).padEnd(14)} fick: ${String(got)}`);
}

// Varje AI-provider måste ha en signal som kan avsluta en tur. Utan network och
// utan stopButton finns ingen — musiken dämpas aldrig, och posten ser ändå hel ut.
console.log(`\n${'='.repeat(78)}\nVarje provider har en completion-signal\n${'='.repeat(78)}`);

for (const p of ai) {
  const viaNetwork = (p.network?.length ?? 0) > 0 && p.completion !== 'dom';
  const viaDom = p.completion === 'dom' && !!p.dom?.stopButton;
  const ok = viaNetwork || viaDom;
  if (!ok) fail++;
  const how = viaNetwork ? 'network' : viaDom ? 'dom (stopp-knappen)' : 'INGEN';
  console.log(`  ${ok ? '✓' : '✗ FEL'}  ${p.id.padEnd(14)} completion: ${how}`);

  // completion "dom" utan confirmWithinMs: 0 betyder att ångerknappen i
  // noteUserSent väntar på en request som aldrig kommer, och dämpar mitt i svaret.
  if (p.completion === 'dom' && p.send?.confirmWithinMs !== 0) {
    fail++;
    console.log(`  ✗ FEL  ${p.id}: completion "dom" kräver confirmWithinMs: 0`);
  }
}

console.log(fail ? `\n${fail} FEL` : `\nAlla fall gröna (register version ${registry.version}).`);
process.exit(fail ? 1 : 0);
