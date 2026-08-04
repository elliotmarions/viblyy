/**
 * Flow — prövar portsvepets kadens
 *
 * Överlämningen 2026-08-03 lämnade en öppen punkt efter 61f0c91: att kadensen
 * återvänder till svep var femte återförsök var *uträknat men aldrig sett*. Stämmer
 * det inte hittas en flyttad port aldrig igen förrän tillägget laddas om, och det
 * felet ser ut som att desktop-kopplingen bara slutat fungera.
 *
 * Skriptet importerar `portOrder` och `retryDelayMs` ur desktop-link.js och kör
 * dem. Det prövar alltså den kod som körs i tillägget, inte en kopia av logiken —
 * en kopia hade bara bevisat att kopian stämmer med sig själv.
 *
 * Räknaren stegas som `scheduleRetry` gör det: `attempts++` villkorslöst efter
 * varje misslyckad runda. Det är den enda platsen räknaren växer, och den enda
 * platsen som kan få den att fastna.
 *
 * Kör:  node tools/verify-sweep-cadence.mjs
 */

import { portOrder, retryDelayMs } from '../extension/src/background/desktop-link.js';

const REMEMBERED = 8393;
const ROUNDS = 16;

let attempts = 0;
let elapsedMs = 0;
let redLines = 0;
const sweeps = [];

console.log(`ihågkommen port ${REMEMBERED}, appen nere, ${ROUNDS} rundor\n`);
console.log('runda  attempts  fördröjning  portar som provas');
console.log('─'.repeat(64));

for (let round = 1; round <= ROUNDS; round++) {
  const order = portOrder(attempts, REMEMBERED);
  const sweep = order.length > 1;
  if (sweep) sweeps.push({ round, atMs: elapsedMs, lines: redLines });

  // Varje port som provas mot en nedstängd app är en misslyckad WebSocket, och
  // Chrome loggar den som ett rött fel oavsett att vi hanterar den. Det är den här
  // summan hela ändringen handlade om.
  redLines += order.length;

  const delay = retryDelayMs(attempts);
  console.log(
    String(round).padStart(5),
    String(attempts).padStart(9),
    `${String(delay / 1000).padStart(8)}s`,
    ' ',
    order.join(', '),
    sweep ? '  ← SVEP' : '');

  // Exakt vad scheduleRetry gör efter en misslyckad runda.
  elapsedMs += delay;
  attempts++;
}

console.log('─'.repeat(64));

// ------------------------------------------------------------ slutsatser

const gaps = sweeps.slice(1).map((s, i) => s.round - sweeps[i].round);
const even = gaps.every(g => g === gaps[0]);

console.log(`\nsvep vid runda: ${sweeps.map(s => s.round).join(', ')}`);
console.log(`avstånd:        ${gaps.join(', ')} rundor${even ? ' — jämnt' : ' — OJÄMNT'}`);

// Det som gör punkten öppen är inte första svepet utan att det kommer tillbaka.
if (sweeps.length < 2) {
  console.log('\nFEL: svepet återkommer inte. En flyttad port hittas aldrig igen.');
  process.exit(1);
}
if (!even) {
  console.log('\nFEL: kadensen är ojämn.');
  process.exit(1);
}

// Väggklockan mellan två svep är det tal kommentaren i desktop-link.js påstår.
const between = sweeps.slice(1).map((s, i) => (s.atMs - sweeps[i].atMs) / 1000);
const settled = between[between.length - 1];

console.log(`\nväggklocka mellan svep: ${between.map(s => `${s}s`).join(', ')}`);
console.log(`med backoffen på taket: ${settled}s (${(settled / 60).toFixed(1)} min)`);

// Bruset i första fönstret är det överlämningen mätte för hand med appen stoppad.
// Stämmer det här talet mot den mätningen beskriver modellen verkligheten.
const firstWindow = sweeps[1].atMs / 1000;
const firstLines = sweeps[1].lines;
console.log(`\nförsta fönstret: ${firstLines} röda rader över ${firstWindow}s`);
console.log(`överlämningen mätte för hand: 9 rader över 104 s`);
console.log(firstLines === 9 && firstWindow === 104
  ? 'samma tal — modellen beskriver det som faktiskt hände'
  : 'AVVIKER från handmätningen — någon av dem är fel');

// Vilan är det andra talet i överlämningen: 1,8 rader/min mot 5,0 före ändringen.
const settledLines = sweeps[sweeps.length - 1].lines - sweeps[sweeps.length - 2].lines;
console.log(`\ni vila: ${(settledLines / (settled / 60)).toFixed(1)} rader/min`);
// Gamla koden svepte varje runda: fem portar per runda, fem rundor per fönster.
console.log(`gamla koden hade gett: ${(5 * 5 / (settled / 60)).toFixed(1)} rader/min`);

console.log('\nOK — svepet återkommer, kadensen är jämn, och en flyttad port hittas');
console.log(`inom ${(settled / 60).toFixed(1)} minuter i insvängt läge.`);
