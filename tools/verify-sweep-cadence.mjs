/**
 * Vibly — tests the cadence of the port sweep
 *
 * The handover on 2026-08-03 left an open point after 61f0c91: that the cadence
 * returns to a sweep every fifth retry was *computed but never seen*. If it isn't
 * true, a moved port is never found again until the extension is reloaded, and that
 * the failure looks like the desktop connection has simply stopped working.
 *
 * The script imports `portOrder` and `retryDelayMs` from desktop-link.js and runs
 * them. It therefore tests the code that runs in the extension, not a copy of the
 * logic — a copy would only have proved that the copy agrees with itself.
 *
 * The counter is stepped the way `scheduleRetry` steps it: `attempts++`
 * unconditionally after every failed round. That is the only place the counter
 * grows, and the only place that can make it stick.
 *
 * Run:  node tools/verify-sweep-cadence.mjs
 */

import { portOrder, retryDelayMs } from '../extension/src/background/desktop-link.js';

const REMEMBERED = 8393;
const ROUNDS = 16;

let attempts = 0;
let elapsedMs = 0;
let redLines = 0;
const sweeps = [];

console.log(`remembered port ${REMEMBERED}, app down, ${ROUNDS} rounds\n`);
console.log('round  attempts  delay        ports tried');
console.log('─'.repeat(64));

for (let round = 1; round <= ROUNDS; round++) {
  const order = portOrder(attempts, REMEMBERED);
  const sweep = order.length > 1;
  if (sweep) sweeps.push({ round, atMs: elapsedMs, lines: redLines });

  // Every port tried against a shut-down app is a failed WebSocket, and Chrome logs
  // it as a red error regardless of us handling it. This sum is what the whole change
  // was about.
  redLines += order.length;

  const delay = retryDelayMs(attempts);
  console.log(
    String(round).padStart(5),
    String(attempts).padStart(9),
    `${String(delay / 1000).padStart(8)}s`,
    ' ',
    order.join(', '),
    sweep ? '  ← SVEP' : '');

  // Exactly what scheduleRetry does after a failed round.
  elapsedMs += delay;
  attempts++;
}

console.log('─'.repeat(64));

// ------------------------------------------------------------ conclusions

const gaps = sweeps.slice(1).map((s, i) => s.round - sweeps[i].round);
const even = gaps.every(g => g === gaps[0]);

console.log(`\nsvep vid runda: ${sweeps.map(s => s.round).join(', ')}`);
console.log(`spacing:        ${gaps.join(', ')} rounds${even ? ' — even' : ' — UNEVEN'}`);

// What makes the point open is not the first sweep but that it comes back.
if (sweeps.length < 2) {
  console.log('\nFAIL: the sweep does not return. A moved port is never found again.');
  process.exit(1);
}
if (!even) {
  console.log('\nFAIL: the cadence is uneven.');
  process.exit(1);
}

// The wall clock between two sweeps is the number the comment in desktop-link.js claims.
const between = sweeps.slice(1).map((s, i) => (s.atMs - sweeps[i].atMs) / 1000);
const settled = between[between.length - 1];

console.log(`\nwall clock between sweeps: ${between.map(s => `${s}s`).join(', ')}`);
console.log(`with the backoff at its ceiling: ${settled}s (${(settled / 60).toFixed(1)} min)`);

// The noise in the first window is what the handover measured by hand with the app stopped.
// If this number matches that measurement, the model describes reality.
const firstWindow = sweeps[1].atMs / 1000;
const firstLines = sweeps[1].lines;
console.log(`\nfirst window: ${firstLines} red lines over ${firstWindow}s`);
console.log(`the handover measured by hand: 9 lines over 104 s`);
console.log(firstLines === 9 && firstWindow === 104
  ? 'same number — the model describes what actually happened'
  : 'DIFFERS from the hand measurement — one of them is wrong');

// The rest is the second number in the handover: 1.8 lines/min against 5.0 before the change.
const settledLines = sweeps[sweeps.length - 1].lines - sweeps[sweeps.length - 2].lines;
console.log(`\nat rest: ${(settledLines / (settled / 60)).toFixed(1)} lines/min`);
// The old code swept every round: five ports per round, five rounds per window.
console.log(`the old code would have given: ${(5 * 5 / (settled / 60)).toFixed(1)} lines/min`);

console.log('\nOK — the sweep returns, the cadence is even, and a moved port is found');
console.log(`within ${(settled / 60).toFixed(1)} minutes once settled.`);
