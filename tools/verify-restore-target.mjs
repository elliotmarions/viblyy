/**
 * Checks that `restore` never goes to a volume Viblyy hasn't measured.
 *
 * The background: `const target = s.volumeBeforeDuck ?? 1`. The memory is null for
 * everything Viblyy didn't duck — a track that started after the duck, or an element
 * where the user took over the slider — and in `resumeMode: "always"` that `?? 1`
 * meant the ramp went to full volume. Maximum on music sitting at 30 %, on every
 * sent message, because the setting was called "always".
 *
 * The test runs the real `media-tap.js` in a vm context with a fake
 * HTMLMediaElement, and measures the volume after the ramp instead of reading the code.
 *
 *   node tools/verify-restore-target.mjs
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

  return { HTMLMediaElement, send };
}

const wait = ms => new Promise(r => setTimeout(r, ms));

/** A playing element at a given volume, registered with the tap via play(). */
function playingAt(HTMLMediaElement, volume) {
  const el = new HTMLMediaElement();
  el.play();                 // the prototype patch registers the element here
  el.volume = volume;
  return el;
}

// ---------------------------------------------------------------- 1: never ducked

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.3);
  await wait(20);

  await send('restore', { fadeMs: FADE_MS, mode: 'always' });
  await wait(FADE_MS + 60);

  if (Math.abs(el.volume - 0.3) > 0.01) {
    problems.push(`"always" raised a track Viblyy never ducked: 0.30 → ${el.volume.toFixed(2)}`);
  }
}

// ---------------------------------------------------------------- 2: the normal case

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.3);
  await wait(20);

  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  const ducked = el.volume;
  if (ducked > 0.3 * 0.15 + 0.01) {
    problems.push(`the duck did not reach its target: ${ducked.toFixed(3)} against an expected ~0.045`);
  }

  await send('restore', { fadeMs: FADE_MS, mode: 'always' });
  await wait(FADE_MS + 60);
  if (Math.abs(el.volume - 0.3) > 0.01) {
    problems.push(`a ducked track did not return to its own value: ${el.volume.toFixed(2)} against 0.30`);
  }
}

// ---------------------------------------------------------------- 3: after giving up
//
// Here it looked as if there were an exception: giving up clears `duckedByUs` but
// keeps `volumeBeforeDuck`, so "always" ought to be able to take back a player that
// won the volume fight. The measurement says no — if the player touches the volume
// after the give-up, the event falls to the user branch, which clears the memory. The
// check stays because it is what keeps the claim in `restore()` honest: the modes
// coincide in duck mode, and neither may raise the volume.

async function gaveUpOn(send, el) {
  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  // The player puts back its own value, rapidly, until the tap gives up.
  for (let i = 0; i < 5; i++) { el.volume = 0.3; await wait(15); }
  await wait(40);
}

for (const mode of ['always', 'respect-manual']) {
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.3);
  await wait(20);
  await gaveUpOn(send, el);

  el.volume = 0.05;                        // the player sits low when the turn ends
  await wait(20);
  await send('restore', { fadeMs: FADE_MS, mode });
  await wait(FADE_MS + 60);

  if (Math.abs(el.volume - 0.05) > 0.01) {
    problems.push(`"${mode}" touched a volume Viblyy no longer remembers: 0.05 → ${el.volume.toFixed(2)}`);
  }
}

// ---------------------------------------------------------------- 5: a duck inside a restore

/*
  THE TURN THAT DID NOT DUCK, and the reason it was intermittent rather than broken.

  `restore` clears `duckedByUs` in its ramp's onDone, which is 800 ms after it starts. For
  the whole of that fade the element still reads as ducked while its volume is on the way
  up, and `duck` skips anything already ducked — a guard that exists so a held duck is not
  re-based onto its own ducked level.

  Under on-response-start the send restores and the answer ducks, and the gap between them
  is the provider's. Measured on chatgpt 2026-08-28 over four turns: 430, 654, 730 and
  1183 ms. Three land inside the fade. Against the tap as it stood, those three returned
  `affected: 0` and the music simply stayed up — reported as "it doesn't always duck when
  it starts writing", which is what one turn in four looks like from the outside.

  The bug lives in the RELATIONSHIP between two durations — an answer that arrives before
  a fade has finished — so the measured numbers are kept in the source and divided by ten
  to run. FADE_MS at 40 ms could not express it at all: no real gap fits inside it. Run at
  full scale the file took 21 seconds, which is a tenth of the whole suite for one case.
*/

const REAL_FADE = 800;                     // the settings default the gaps were measured against
const SCALE = 10;
const fade = REAL_FADE / SCALE;

for (const measured of [430, 654, 730, 1183]) {
  const gap = measured / SCALE;
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.3);
  await wait(20);

  await send('duck', { volume: 0.15, fadeMs: fade });         // the previous answer
  await wait(fade + 60);
  await send('restore', { fadeMs: fade, mode: 'respect-manual' });   // the send
  await wait(gap);                                            // the answer arrives
  const res = await send('duck', { volume: 0.15, fadeMs: fade });
  await wait(fade + 120);

  if (!res.affected) {
    problems.push(`an answer ${measured} ms after the send ducked nothing — it landed inside the fade`);
  }
  // 0.3 * 0.15 = 0.045. The tolerance is wide because what is being asserted is that the
  // volume went down at all and to the right neighbourhood, not the shape of the ramp.
  if (el.volume > 0.045 * 1.5) {
    problems.push(`an answer ${measured} ms after the send left the volume at ${el.volume.toFixed(3)}`);
  }
}

/*
  And the baseline survives it. Interrupting a restore mid-ramp and reading `el.volume`
  for the new `volumeBeforeDuck` would take a partial value as the new normal — 0.127 of
  a 0.30 baseline at 430 ms — and the music would step downwards on every turn. That is
  the same creep the skip-if-ducked guard exists to prevent, arriving by the other door,
  and only a run of several turns shows it.
*/
{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.3);
  await wait(20);

  for (let turn = 0; turn < 4; turn++) {
    await send('duck', { volume: 0.15, fadeMs: fade });
    await wait(fade + 60);
    await send('restore', { fadeMs: fade, mode: 'respect-manual' });
    await wait(430 / SCALE);               // the shortest measured gap, deepest into the fade
    await send('duck', { volume: 0.15, fadeMs: fade });
    await wait(fade + 120);
  }

  await send('restore', { fadeMs: fade, mode: 'respect-manual' });
  await wait(fade + 120);

  if (Math.abs(el.volume - 0.3) > 0.02) {
    problems.push(`four interrupted restores moved the baseline: 0.30 → ${el.volume.toFixed(3)}`);
  }
}

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — restore never goes to a volume Viblyy hasn\'t measured, and a duck inside a fade still lands');
process.exit(0);
