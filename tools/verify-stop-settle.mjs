/**
 * Checks that the stop button is still heard while the answer is being written.
 *
 * The background: `watchStopButton` waits `STOP_SETTLE_MS` before believing a change,
 * so a button that is swapped out for a couple of frames doesn't read as the turn
 * starting or ending. The wait was armed with `clearTimeout` followed by a fresh
 * `setTimeout` — inside the MutationObserver's own callback. Every mutation therefore
 * pushed the window forward, and an answer being written mutates the DOM continuously.
 *
 * The failure was total rather than partial. The window never elapsed, `visible` was
 * never updated, and when the button disappeared at the end of the turn it agreed with
 * the state the watcher had never left — so `check` returned early and nothing was
 * ever sent again. One missed turn made the tab deaf for the rest of its life.
 *
 * Measured on Cowork 2026-08-26 with `tools/inspect-ai-provider.js`: the stop button
 * appeared 380 ms and 268 ms after the send and stood for 4.6 s and 56.1 s. Neither
 * turn produced a `vibly/ai-generating`, and neither produced a `vibly/ai-idle`.
 *
 * The test runs the real `ai-sensor.js` in a vm with a stubbed DOM, and drives the
 * observer at a rate a streaming answer produces. The mutation storm is the whole
 * point: a test that fires the observer once goes green against the broken code, for
 * the same reason the two tests before it missed the threshold fault — it stubs away
 * the layer the fault lives in.
 *
 *   node tools/verify-stop-settle.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const problems = [];
const url = p => new URL(p, import.meta.url);
const wait = ms => new Promise(r => setTimeout(r, ms));

const COWORK = {
  id: 'cowork',
  completion: 'dom',
  dom: {
    stopButton: 'button[data-testid="chat-input-stop"]',
    input: 'div[data-testid="chat-input"]',
  },
};

/**
 * Boots the sensor over a page whose stop button can be raised and lowered, and
 * whose DOM can be made to mutate as fast as a streaming answer does.
 */
function bootSensor(config) {
  const sent = [];
  let stopButtonUp = false;
  const observerCbs = new Set();
  const fireObservers = (records = []) => { for (const cb of [...observerCbs]) cb(records, null); };

  const context = {
    console: { log() {}, warn() {} },
    setTimeout,
    clearTimeout,
    location: { origin: 'https://claude.ai', pathname: '/cowork/cse_x', href: 'https://claude.ai/cowork/cse_x' },
    document: {
      addEventListener() {},
      querySelector: sel => {
        if (sel === config.dom.stopButton) return stopButtonUp ? {} : null;
        if (sel === config.dom.input) return {};
        return null;
      },
      documentElement: {},
    },
    MutationObserver: class {
      // A page carries SEVERAL. The sensor watches the answer container, the stop button
      // and — since 2026-09-09 — the path the tab is on, so a stub holding only the last
      // one registered fired whichever happened to be created most recently rather than
      // the one under test. Every callback is kept, and disconnect drops only its own.
      constructor(cb) { this.cb = cb; observerCbs.add(cb); }
      observe() {}
      disconnect() { observerCbs.delete(this.cb); }
    },
    chrome: {
      runtime: {
        lastError: null,
        sendMessage(msg, cb) {
          if (msg?.channel === 'vibly/ai-config') { cb?.(config); return; }
          sent.push(msg);
        },
        onMessage: { addListener() {} },
      },
    },
  };
  context.window = context;
  vm.createContext(context);
  vm.runInContext(readFileSync(url('../extension/src/content/ai-sensor.js'), 'utf8'), context);

  return {
    sent,
    raiseStopButton: () => { stopButtonUp = true; },
    lowerStopButton: () => { stopButtonUp = false; },
    /**
     * An answer arriving. The interval is deliberately shorter than STOP_SETTLE_MS:
     * that is the case the old code could not survive, and the case every real turn is.
     */
    async stream(ms, everyMs = 100) {
      const until = Date.now() + ms;
      while (Date.now() < until) {
        fireObservers([]);
        await wait(everyMs);
      }
    },
  };
}

// ============================================================ the turn

const page = bootSensor(COWORK);

// The button comes up 380 ms after the send — measured on Cowork — and the answer
// then writes itself into the DOM for four seconds.
page.raiseStopButton();
await page.stream(2500);

const generating = page.sent.filter(m => m.channel === 'vibly/ai-generating');
if (!generating.length) {
  problems.push(
    'the stop button stood up for 2.5 s of continuous mutations and the sensor never ' +
    'reported vibly/ai-generating — the settle window was pushed forward by every mutation');
}

// The turn ends: the button goes away while the page keeps mutating, as it does — the
// answer is still being laid out, and the composer comes back.
page.lowerStopButton();
await page.stream(2500);

const idle = page.sent.filter(m => m.channel === 'vibly/ai-idle');
if (!idle.length) {
  problems.push('the stop button went away and the sensor never reported vibly/ai-idle');
}

// ============================================================ what must NOT happen

// A swap: the button is out of the DOM for a couple of frames and comes back. That is
// the whole reason the settle window exists, and it must not read as the turn ending.
const swap = bootSensor(COWORK);
swap.raiseStopButton();
await swap.stream(1500);
swap.sent.length = 0;

swap.lowerStopButton();
await swap.stream(150, 50);        // shorter than STOP_SETTLE_MS
swap.raiseStopButton();
await swap.stream(1500);

if (swap.sent.some(m => m.channel === 'vibly/ai-idle')) {
  problems.push('a swap in the DOM of 150 ms read as the turn ending — the settle window is gone');
}

// Copilot's flicker, at its measured numbers. The one provider where the settle window
// is not a precaution but a requirement: a hashcash challenge at the start of a turn
// takes the button down and puts it back. Measured 2026-08-09, session 1 of 2 — up at
// 466 ms after the send, gone at 743, back at 1100. The 357 ms in between is what the
// window is sized for, and without it a fourteen-second turn reads as finished one
// second in.
//
// The old code survived this case by accident and only when the page was otherwise
// still: it re-armed on the flicker and then again on every mutation after it. This
// asserts the intent instead — ONE announcement of the turn, no end of it.
const copilot = bootSensor({ ...COWORK, id: 'copilot' });
copilot.raiseStopButton();
await copilot.stream(277);          // 466 → 743
copilot.lowerStopButton();
await copilot.stream(357);          // the challenge
copilot.raiseStopButton();
await copilot.stream(1500);

const flickerGenerating = copilot.sent.filter(m => m.channel === 'vibly/ai-generating');
if (flickerGenerating.length !== 1) {
  problems.push(`copilot's 357 ms flicker gave ${flickerGenerating.length} vibly/ai-generating, expected exactly 1`);
}
if (copilot.sent.some(m => m.channel === 'vibly/ai-idle')) {
  problems.push('copilot\'s 357 ms flicker read as the turn ending — a 14 s turn would have ducked 1 s in');
}

// And a page that never raises the button must stay silent. Without this the test
// would pass on code that simply reports on any mutation whatsoever.
const quiet = bootSensor(COWORK);
await quiet.stream(2500);
if (quiet.sent.length) {
  problems.push(`the sensor reported ${quiet.sent.length} event(s) although the stop button never appeared`);
}

// ============================================================ outcome

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — the stop button is heard through a streaming answer, and a swap is still ridden out');
process.exit(0);
