/**
 * Checks that the hand on the slider mid-duck moves the BASELINE instead of
 * ending the duck.
 *
 * The background: every user change cleared `volumeBeforeDuck`, and with it the
 * relationship between ducked and unducked. Raise the ducked music during an AI turn
 * and Viblyy let go — the level stayed after the turn, and the next duck computed its
 * 15 % on the already ducked level. The music crept downwards with every
 * meddelande.
 *
 * The test runs the real `media-tap.js` in a vm context with a fake
 * HTMLMediaElement, and MEASURES the volume after the ramps instead of reading the code.
 *
 *   node tools/verify-duck-rebase.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const SOURCE = readFileSync(new URL('../extension/src/content/media-tap.js', import.meta.url), 'utf8');
const FADE_MS = 40;
const problems = [];

/**
 * A minimal DOM with a real accessor pair for `volume` — the tap patches the
 * prototype's setter, so it has to exist as a real descriptor.
 */
function makeTap() {
  const docListeners = new Map();
  const actors = [];

  class HTMLMediaElement {
    constructor() {
      this._volume = 1;
      this._on = new Map();
      this.paused = false;
      this.ended = false;
      this.muted = false;
      this.readyState = 4;
      this.currentTime = 5;
      this.tagName = 'AUDIO';
      this.isConnected = false;
    }
    play() { this.paused = false; return Promise.resolve(); }
    pause() { this.paused = true; }
    load() {}
    addEventListener(type, fn) {
      if (!this._on.has(type)) this._on.set(type, []);
      this._on.get(type).push(fn);
    }
  }

  Object.defineProperty(HTMLMediaElement.prototype, 'volume', {
    configurable: true,
    get() { return this._volume; },
    set(v) {
      this._volume = v;
      // The browser fires volumechange as its own task, not synchronously in the middle
      // of the assignment. Attribution in the tap counts on time, so the order matters.
      queueMicrotask(() => { for (const fn of this._on.get('volumechange') ?? []) fn(); });
    },
  });

  class Document {}
  const document = Object.assign(new Document(), {
    addEventListener: (type, fn) => docListeners.set(type, fn),
    dispatchEvent: ev => { docListeners.get(ev.type)?.(ev); return true; },
    querySelectorAll: () => [],
    documentElement: {},
  });

  const context = {
    console: { log() {}, warn() {} },
    performance, MessageChannel, queueMicrotask, setTimeout, clearTimeout,
    CustomEvent: class { constructor(type, init) { this.type = type; this.detail = init?.detail; } },
    MutationObserver: class { observe() {} disconnect() {} },
    HTMLMediaElement,
    Document,
    document,
    Math, JSON, Number, Set, WeakSet, WeakMap, WeakRef, Object, Promise, Error, String,
  };
  context.window = context;
  vm.createContext(context);
  vm.runInContext(SOURCE, context);

  // The tap sends its events the same way as the answers. We listen so we can tell
  // "rebased" from "the hand took over" without guessing from the volume.
  docListeners.set('vibly:event', ev => {
    try { actors.push(JSON.parse(ev.detail)); } catch { /* silent */ }
  });

  let nextId = 1;
  const send = (cmd, extra = {}) => new Promise(resolve => {
    const id = nextId++;
    docListeners.set('vibly:res', ev => {
      const { id: got, payload } = JSON.parse(ev.detail);
      if (got === id) resolve(payload);
    });
    document.dispatchEvent(new context.CustomEvent('vibly:cmd', {
      type: 'vibly:cmd',
      detail: JSON.stringify({ id, cmd, ...extra }),
    }));
  });

  return { HTMLMediaElement, send, actors };
}

const wait = ms => new Promise(r => setTimeout(r, ms));

/** A playing element at a given volume, registered with the tap via play(). */
function playingAt(HTMLMediaElement, volume) {
  const el = new HTMLMediaElement();
  el.play();                 // the prototype patch registers the element here
  el.volume = volume;
  return el;
}

/**
 * The hand on the slider. Two steps with clearly different values, because a LONE
 * change that happens to land on the volume-before-the-duck has the player's signature
 * and is pulled down once — that is the deliberate choice in architecture.md, not
 * something this test should re-measure.
 */
async function dragTo(el, target) {
  el.volume = target * 0.5;
  await wait(20);
  el.volume = target;
  await wait(20);
}

// ------------------------------------------------- 1: a raise mid-duck
//
// Baseline 0.60, factor 0.15 → ducked 0.09. The hand drags to 0.18, i.e. double.
// The new baseline is then 0.18/0.15 = 1.20, clipped to 1.0.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.6);
  await wait(20);

  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);

  await dragTo(el, 0.18);

  if (Math.abs(el.volume - 0.18) > 0.01) {
    problems.push(`the hand was overwritten mid-duck: 0.18 → ${el.volume.toFixed(3)}`);
  }

  await send('restore', { fadeMs: FADE_MS, mode: 'respect-manual' });
  await wait(FADE_MS + 60);

  if (Math.abs(el.volume - 1) > 0.02) {
    problems.push(`the baseline did not follow the raise: came back at ${el.volume.toFixed(2)} against an expected 1.00`);
  }
}

// ------------------------------------------------- 2: the ratio holds afterwards
//
// This is what makes the difference audible over a whole session: the next duck should
// compute its 15 % on the new baseline, not on the ducked level you just dragged.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.4);
  await wait(20);

  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  await dragTo(el, 0.12);                       // new baseline: 0.12/0.15 = 0.80

  await send('restore', { fadeMs: FADE_MS, mode: 'respect-manual' });
  await wait(FADE_MS + 60);
  const baseline = el.volume;
  if (Math.abs(baseline - 0.8) > 0.02) {
    problems.push(`the new baseline became ${baseline.toFixed(2)}, expected 0.80`);
  }

  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  if (Math.abs(el.volume - 0.8 * 0.15) > 0.01) {
    problems.push(`the second duck computed on the wrong baseline: ${el.volume.toFixed(3)} against an expected 0.120`);
  }
}

// ------------------------------------------------- 3: lowering is the same rule
//
// The symmetry is the whole point — the ratio holds, the baseline moves. A lowering
// mid-turn means you want it quieter overall.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.6);
  await wait(20);

  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  await dragTo(el, 0.03);                       // new baseline: 0.03/0.15 = 0.20

  await send('restore', { fadeMs: FADE_MS, mode: 'respect-manual' });
  await wait(FADE_MS + 60);
  if (Math.abs(el.volume - 0.2) > 0.02) {
    problems.push(`the lowering was not rebased: ${el.volume.toFixed(2)} against an expected 0.20`);
  }
}

// ------------------------------------------------- 4: without a duck nothing is touched
//
// Raise between turns and there is no baseline to move — the level IS the baseline, and
// the next duck reads it. A regression guard so the rebase doesn't leak out to unducked
// elements.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.3);
  await wait(20);

  await dragTo(el, 0.7);

  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  if (Math.abs(el.volume - 0.7 * 0.15) > 0.01) {
    problems.push(`the duck after a raise computed on the wrong volume: ${el.volume.toFixed(3)} against an expected 0.105`);
  }
}

// ------------------------------------------------- 5: silence carries no ratio
//
// A factor of 0 is the slider at the bottom. Then there is no proportion to preserve —
// any number divided by zero is not a baseline — and the hand should take over as before.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.5);
  await wait(20);

  await send('duck', { volume: 0, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  await dragTo(el, 0.25);

  await send('restore', { fadeMs: FADE_MS, mode: 'always' });
  await wait(FADE_MS + 60);
  if (Math.abs(el.volume - 0.25) > 0.02) {
    problems.push(`silence was rebased instead of being left alone: ${el.volume.toFixed(2)} against 0.25`);
  }
}

// ------------------------------------------------- 6: the player is not rebased
//
// The most important regression guard. A player writing back its own value must NOT
// count as a hand — had it, the volume fight would be won by walkover, and
// `ducking-unsupported` could never have happened.

{
  const { HTMLMediaElement, send, actors } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.3);
  await wait(20);

  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);

  for (let i = 0; i < 5; i++) { el.volume = 0.3; await wait(15); }
  await wait(40);

  const gaveUp = actors.some(a => a.reason === 'ducking-unsupported');
  if (!gaveUp) {
    problems.push('the tap never gave up against a player writing back its own value');
  }
  const ombaserad = actors.some(a => a.rebasedTo !== undefined);
  if (ombaserad) {
    problems.push("the player's rewrite was read as a hand and moved the baseline");
  }
}

// ------------------------------------------------- 7: the hand wins during the rise
//
// The ramp up is not a duck. If the hand steps in there, the turn is over and Viblyy on
// its way out — the level should stay, not be overwritten for the rest of the ramp.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.6);
  await wait(20);

  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);

  send('restore', { fadeMs: 400, mode: 'respect-manual' });
  await wait(60);                               // mid-rise
  await dragTo(el, 0.45);
  await wait(400);

  if (Math.abs(el.volume - 0.45) > 0.02) {
    problems.push(`the ramp overwrote the hand during the rise: 0.45 → ${el.volume.toFixed(2)}`);
  }
}

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — the hand moves the baseline, the duck holds its ratio');
process.exit(0);
