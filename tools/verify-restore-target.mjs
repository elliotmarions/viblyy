/**
 * Checks that `restore` never goes to a volume Flow hasn't measured.
 *
 * The background: `const target = s.volumeBeforeDuck ?? 1`. The memory is null for
 * everything Flow didn't duck — a track that started after the duck, or an element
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
    docListeners.set('flow:res', ev => {
      const { id: got, payload } = JSON.parse(ev.detail);
      if (got === id) resolve(payload);
    });
    document.dispatchEvent(new context.CustomEvent('flow:cmd', {
      type: 'flow:cmd',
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
    problems.push(`"always" raised a track Flow never ducked: 0.30 → ${el.volume.toFixed(2)}`);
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
    problems.push(`"${mode}" touched a volume Flow no longer remembers: 0.05 → ${el.volume.toFixed(2)}`);
  }
}

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — restore never goes to a volume Flow hasn\'t measured');
process.exit(0);
