/**
 * Flow — prövar Geminis network- och abort-mönster
 *
 * Avbrottet mättes 2026-08-04 och gav bara EN giltig punkt: efter det första
 * stoppet slutade Geminis gränssnitt skicka StreamGenerate. Mönstret vilar
 * alltså på n=1, och då ska åtminstone mönstertolkningen vara prövad.
 *
 * `patternToRegex` extraheras ur registry.js i stället för att kopieras hit.
 * En kopia hade bara bevisat att kopian stämmer med sig själv — och det är
 * precis den sortens glidning registry.js egen kommentar varnar för.
 *
 * URL:erna är oförändrade ur rapporten, med konversations-ID kvar: mönstren
 * byggs av just de URL:erna, och en städad URL prövar inte det som gäller.
 *
 * Kör:  node tools/verify-gemini-abort.mjs
 */

import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';

const here = dirname(fileURLToPath(import.meta.url));
const src = readFileSync(join(here, '../extension/src/background/registry.js'), 'utf8');
const fn = src.match(/function patternToRegex\(pattern\) \{[\s\S]*?\n\}/);
if (!fn) { console.error('hittade inte patternToRegex'); process.exit(1); }
const patternToRegex = eval(`(${fn[0].replace('function patternToRegex', 'function')})`);
const matches = (url, pats) => (pats ?? []).some(p => patternToRegex(p).test(url));

// Mönstren läses ur det bundlade registret, inte ur en kopia här. Ändras posten
// utan att fallen nedan fortfarande stämmer ska det här skriptet gå rött.
const registry = JSON.parse(readFileSync(join(here, '../extension/src/registry/providers.json'), 'utf8'));
const gemini = (registry.ai ?? []).find(p => p.id === 'gemini');
if (!gemini) { console.error('ingen gemini-post i registret'); process.exit(1); }
if (!gemini.abort?.length) { console.error('gemini-posten saknar abort'); process.exit(1); }

const { network: NETWORK, abort: ABORT, match: MATCH } = gemini;
console.log(`Register version ${registry.version}\nnetwork: ${NETWORK.join(', ')}\nabort:   ${ABORT.join(', ')}\n`);

const B = 'https://gemini.google.com/_/BardChatUi/data/batchexecute';
const q = 'source-path=%2Fapp%2F9bb04422b19cebb4&bl=boq_assistant-bard-web-server_20260802.16_p0&f.sid=-7580703027364369474&hl=sv&_reqid=3355834&rt=c';

// URL:er exakt ur rapporten 2026-08-04.
const cases = [
  ['ström (StreamGenerate, hl=sv)', 'https://gemini.google.com/_/BardChatUi/data/assistant.lamda.BardFrontendService/StreamGenerate?bl=boq_assistant-bard-web-server_20260802.16_p0&f.sid=-7580703027364369474&hl=sv&_reqid=3255834&rt=c', { net: true,  abort: false }],
  ['ström (engelskt gränssnitt)',   'https://gemini.google.com/_/BardChatUi/data/assistant.lamda.BardFrontendService/StreamGenerate?bl=x&hl=en-US&_reqid=1&rt=c',                                                                      { net: true,  abort: false }],
  ['AVBROTT rpcids=NkpXw',          `${B}?rpcids=NkpXw&${q}`,                                    { net: false, abort: true  }],
  ['brus rpcids=ESY5D',             `${B}?rpcids=ESY5D&${q}`,                                    { net: false, abort: false }],
  ['brus rpcids=aPya6c',            `${B}?rpcids=aPya6c&${q}`,                                   { net: false, abort: false }],
  ['brus rpcids=VxUbXb',            `${B}?rpcids=VxUbXb&${q}`,                                   { net: false, abort: false }],
  ['avbrott med omkastad ordning',  `${B}?source-path=%2Fapp%2Fx&rpcids=NkpXw&rt=c`,             { net: false, abort: true  }],
  ['avbrott i en batch med flera',  `${B}?rpcids=NkpXw,aPya6c&${q}`,                             { net: false, abort: true  }],
  ['bundle (annan värd)',           'https://gemini.gstatic.com/_/boq-bard-web/_/r/XytT4kFAhW4.json',                                                                                                                                 { net: false, abort: false }],
  ['telemetri play.google.com',     'https://play.google.com/log?format=json&hasfast=true&authuser=0',                                                                                                                                { net: false, abort: false }],
  ['telemetri analytics',           'https://region1.google-analytics.com/g/collect?v=2&tid=G-WC57KJ50ZZ',                                                                                                                            { net: false, abort: false }],
];

let fail = 0;
console.log('signal        förväntat  utfall   fall');
console.log('─'.repeat(72));
for (const [name, url, exp] of cases) {
  for (const [sig, pats] of [['network', NETWORK], ['abort', ABORT]]) {
    const got = matches(url, pats), want = exp[sig === 'network' ? 'net' : 'abort'];
    const ok = got === want;
    if (!ok) fail++;
    if (!ok || want) console.log(`${sig.padEnd(13)} ${String(want).padEnd(10)} ${String(got).padEnd(8)} ${ok ? '✓' : '✗ FEL'}  ${name}`);
  }
}

// En Gemini-flik måste fortfarande landa på rätt provider.
const tabOk = matches('https://gemini.google.com/app/9bb04422b19cebb4', MATCH);
if (!tabOk) fail++;
console.log(`\nflik-URL träffar match-mönstret: ${tabOk ? '✓' : '✗ FEL'}`);

// Avbrottet får inte samtidigt läsas som en completion — onRequestStart testar
// abort först, men överlapp vore ändå ett fel i posten.
const overlap = matches(`${B}?rpcids=NkpXw&${q}`, NETWORK);
if (overlap) fail++;
console.log(`abort överlappar inte network:   ${overlap ? '✗ FEL' : '✓'}`);

console.log(fail ? `\n${fail} FEL` : '\nAlla fall gröna.');
process.exit(fail ? 1 : 0);
