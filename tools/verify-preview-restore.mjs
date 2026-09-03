/**
 * Checks that the music comes back after dragging the "turn down to" slider.
 *
 * Reported 2026-08-15: drag the slider to hear the level and the music stays at the
 * low volume afterwards.
 *
 * The popup sends `preview` during the drag and `preview-end` when the slider is
 * released. The two are separate asynchronous round trips through the service worker
 * and the order between them is not given: the last `input` queues its preview in a
 * `requestAnimationFrame` while `change` is already on its way.
 *
 * Three bugs have lived here, all with the same symptom — the music stays low:
 *
 *   1. a preview landing after the release ducks again, and nothing cleans up
 *   2. the release asked a status picture that hadn't arrived yet, and therefore
 *      abstained from doing anything at all
 *   3. if the music was already ducked the release abstained on purpose — which locked
 *      the state, because the next drag saw the same duck and abstained again
 *
 * The test runs the real `media-tap.js` and the real `popup.js` and measures the volume
 * and what is sent, instead of reasoning about the order.
 *
 *   node tools/verify-preview-restore.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const SOURCE = readFileSync(new URL('../extension/src/content/media-tap.js', import.meta.url), 'utf8');
const FADE_MS = 40;
const START = 0.80;
const problems = [];

function makeTap() {
  const docListeners = new Map();
  const resWaiters = new Set();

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

  // Several response listeners at once: a single `docListeners.set` per call overwrites
  // the previous one, and then the answer that arrived first goes silent. The preview and
  // restore are in the air simultaneously in exactly the case this test exists for.
  docListeners.set('vibly:res', ev => {
    const { id, payload } = JSON.parse(ev.detail);
    for (const w of [...resWaiters]) if (w.id === id) { resWaiters.delete(w); w.resolve(payload); }
  });

  let nextId = 1;
  const send = (cmd, extra = {}) => new Promise(resolve => {
    const id = nextId++;
    resWaiters.add({ id, resolve });
    document.dispatchEvent(new context.CustomEvent('vibly:cmd', {
      type: 'vibly:cmd',
      detail: JSON.stringify({ id, cmd, ...extra }),
    }));
  });

  return { HTMLMediaElement, send };
}

const wait = ms => new Promise(r => setTimeout(r, ms));

function playingAt(HTMLMediaElement, volume) {
  const el = new HTMLMediaElement();
  el.play();
  el.volume = volume;
  return el;
}

const check = (label, actual, expected, tol = 0.02) => {
  if (Math.abs(actual - expected) > tol) {
    problems.push(`${label}: ${actual.toFixed(3)} against an expected ${expected.toFixed(3)}`);
    return false;
  }
  return true;
};

// ------------------------------------------------- 1: drag, then release in order
//
// This is how it is MEANT to go. The previews arrive before the release, and the music
// comes back to its own volume.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, START);
  await wait(20);

  for (const v of [0.60, 0.30, 0.15]) {
    await send('preview', { volume: v });
    await wait(10);
  }
  check('under dragningen', el.volume, START * 0.15);

  await send('preview-end', { fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  check('after release, previews first', el.volume, START);
}

// ------------------------------------------------- 2 and 3: why the order must hold
//
// These two describe the consequence, not a requirement on the tap. A preview against
// unducked music SHOULD duck — that is its whole job, and the tap has no idea a release
// has happened. That a preview arriving after the release locks the music low is
// therefore expected, and precisely why the popup must guarantee the order instead.
//
// They stay as a measurement so that the day someone is tempted to move the
// responsibility here, the number exists: 0.120 of 0.800, and nothing to take it back.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, START);
  await wait(20);

  await send('preview', { volume: 0.15 });
  await wait(10);

  await send('preview-end', { fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  check('release after preview', el.volume, START);

  // The lagging preview: the release cleared the memory, so it measures the restored
  // volume as a new baseline and lowers from there.
  await send('preview', { volume: 0.15 });
  await wait(60);
  check('consequence of a preview after the release', el.volume, START * 0.15);
}

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, START);
  await wait(20);

  await send('preview', { volume: 0.15 });
  await wait(10);

  send('preview-end', { fadeMs: FADE_MS });
  await wait(Math.round(FADE_MS / 2));
  await send('preview', { volume: 0.15 });
  await wait(FADE_MS + 80);

  // The ramp is cancelled mid-way, and the memory remains — the same low level, a different route there.
  check('consequence of a preview mid-ramp', el.volume, START * 0.15);
}

// ------------------------------------------------- 3b: a drag in the middle of an AI turn
//
// The turn owns the duck. Trying a level should then leave the music at the level you
// listened your way to — not raise it mid-turn — and the turn's own restore should
// still take it all the way back afterwards.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, START);
  await wait(20);

  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  check('the turn ducked', el.volume, START * 0.15);

  await send('preview', { volume: 0.40 });
  await wait(20);
  await send('preview-end', { fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  check('after release mid-turn', el.volume, START * 0.40);

  await send('restore', { fadeMs: FADE_MS, mode: 'respect-manual' });
  await wait(FADE_MS + 60);
  check("the turn's own restore afterwards", el.volume, START);
}

// ------------------------------------------------- 3c: two drags in a row
//
// Reported 2026-08-15: "many people will try new volumes while the AI is working".
// The rise after the first release ramps, and `duckedByUs` is only cleared when the ramp
// is done. If the release read ownership from that flag, the second drag saw a true flag,
// believed an AI turn owned the duck and left the music down — in the middle of the only
// workflow the slider exists for.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, START);
  await wait(20);

  await send('preview', { volume: 0.15 });
  await wait(10);
  await send('preview-end', { fadeMs: FADE_MS });

  // The second drag begins WHILE the rise is still ramping.
  await wait(Math.round(FADE_MS / 3));
  await send('preview', { volume: 0.30 });
  await wait(10);
  check('the second drag ducks', el.volume, START * 0.30, 0.06);

  await send('preview-end', { fadeMs: FADE_MS });
  await wait(FADE_MS + 80);
  check('after the second release', el.volume, START);
}

// ------------------------------------------------- 3e: the drag passes the bottom
//
// The slider goes to 0, and 0 means silence. The preview picks its elements with
// `isPlaying`, which requires volume above zero — so a drag to the bottom makes the
// element invisible to every later preview in the same drag. The music doesn't come back
// up with it, however far you drag, until you release.
//
// Measured in real Chromium 2026-08-20 with `tools/probe-slider-live.mjs`:
// `preview(0)` gives `affected: 1`, and `preview(0.5)` straight after gives
// `affected: 0` with the volume still at 0.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, START);
  await wait(20);

  await send('preview', { volume: 0.40 });
  await wait(10);
  await send('preview', { volume: 0 });
  await wait(10);
  check('reglaget i botten', el.volume, 0);

  await send('preview', { volume: 0.50 });
  await wait(10);
  check('and up again, without releasing', el.volume, START * 0.50);

  await send('preview-end', { fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  check('after release from the bottom and up', el.volume, START);
}

// ------------------------------------------------- 3d: dragging while streaming
//
// During an AI answer the music is up — the turn only ducks when the answer is done. So
// trying a level then should end with the music going back up and staying there until
// the turn ducks by itself.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, START);
  await wait(20);

  for (const v of [0.40, 0.20, 0.10]) {
    await send('preview', { volume: v });
    await wait(8);
    await send('preview-end', { fadeMs: FADE_MS });
    await wait(12);                       // the next drag starts mid-ramp
  }
  await wait(FADE_MS + 80);
  check('after several drags while streaming', el.volume, START);

  // And the turn that follows should still duck from the right baseline.
  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  check("the turn's duck afterwards", el.volume, START * 0.15);
}

// ================================================================= the popup
//
// The tap above shows the consequence. Here the cause is measured: does the popup send
// any restore at all when the slider is released, and does a preview arrive after it?
//
// The popup runs for real, against a stubbed `chrome.runtime.sendMessage` that only
// records what is sent. The worker adds nothing to that particular question.

const POPUP_JS = readFileSync(new URL('../extension/src/ui/popup.js', import.meta.url), 'utf8');
const POPUP_HTML = readFileSync(new URL('../extension/src/ui/popup.html', import.meta.url), 'utf8');

/**
 * @param statusDelayMs How long `status` takes. The popup decides "was the music ducked
 *   before?" in its startup routine, and that question goes through every music tab — so
 *   the answer may well arrive after a quick hand has already dragged the slider.
 */
function runPopup({ statusDelayMs, duckedBefore = false }) {
  const sent = [];
  // What is SENT and what LANDS are two different lists, and that is the whole point.
  // Preview and restore are separate round trips through the service worker; that one
  // left first says nothing about which arrived first. The preview is therefore allowed
  // to take longer than restore here — that order is permitted, and the code must bear it.
  const landed = [];

  // The elements are taken from popup.html, not from a list here: if anyone changes an id
  // the test should fail instead of silently drawing against an element that isn't there.
  const ids = [...POPUP_HTML.matchAll(/\bid="([^"]+)"/g)].map(m => m[1]);

  class El {
    constructor(tag = 'div') {
      this.tagName = tag.toUpperCase();
      this.children = [];
      this.dataset = {};
      this.style = { setProperty() {} };
      this._on = {};
      this.hidden = false;
      this.textContent = '';
      this.className = '';
      this.title = '';
      this.value = '15';
      this.max = '100';
      this.checked = false;
    }
    append(...n) { this.children.push(...n); }
    replaceChildren(...n) { this.children = n; }
    setAttribute() {}
    getAttribute() { return null; }
    addEventListener(type, fn) { (this._on[type] ??= []).push(fn); }
    querySelectorAll() { return []; }
    async fire(type) { for (const fn of this._on[type] ?? []) await fn({ target: this }); }
  }

  const byId = new Map(ids.map(id => [id, new El()]));
  const document = {
    getElementById: id => byId.get(id) ?? null,
    querySelectorAll: () => [],
    createElement: t => new El(t),
    createElementNS: (_n, t) => new El(t),
    createTextNode: text => Object.assign(new El('#text'), { textContent: String(text) }),
    addEventListener() {},
  };

  const settings = { enabled: true, mode: 'duck', duckVolume: 0.15, resumeMode: 'respect-manual' };
  const sleep = ms => new Promise(r => setTimeout(r, ms));

  const chrome = {
    // The popup subscribes to `storage.session` to follow a turn while it is open.
    // Stubbed here because the popup now depends on it at load: without the field the
    // script throws before it has drawn anything, which every assertion below reads as
    // its own failure.
    storage: { onChanged: { addListener: () => {} } },
    runtime: {
      id: 'vibly-test',
      getURL: p => new URL(`../extension/${p}`, import.meta.url).href,
      lastError: null,
      openOptionsPage() {},
      sendMessage: async msg => {
        sent.push(msg.cmd);
        if (msg.cmd === 'status') {
          await sleep(statusDelayMs);
          landed.push(msg.cmd);
          return { settings, agents: [{ elements: [{ duckedByUs: duckedBefore }] }] };
        }
        if (msg.cmd === 'settings') { await sleep(5); landed.push(msg.cmd); return { ...settings, ...msg.patch }; }
        await sleep(msg.cmd === 'preview' ? 40 : 5);
        landed.push(msg.cmd);
        return { ok: true, affected: 1 };
      },
    },
  };

  const context = {
    console: { log() {}, warn() {}, error() {} },
    document, chrome,
    fetch: async () => { throw new Error('no network in the test'); },
    requestAnimationFrame: fn => setTimeout(fn, 0),
    setTimeout, clearTimeout, Promise, JSON, Math, Number, String, Object, Set, RegExp, Error,
  };
  context.window = context;
  vm.createContext(context);
  vm.runInContext(POPUP_JS, context);

  return { sent, landed, slider: byId.get('duckVolume') };
}

/**
 * A drag. The last `input` is followed by `change` with no wait in between — which is
 * what a mouse does: the final slider step and the release are in the same breath, and
 * the preview for that step doesn't arrive before the release is a fact.
 */
async function drag(slider, values) {
  for (const [i, v] of values.entries()) {
    slider.value = String(v);
    await slider.fire('input');
    if (i < values.length - 1) await wait(5);
  }
  await slider.fire('change');
  await wait(300);
}

// ------------------------------------------------- 4: drag after the popup has read the state

{
  const { sent, landed, slider } = runPopup({ statusDelayMs: 5 });
  await wait(60);                       // the startup routine has time to finish
  await drag(slider, [60, 30, 15]);

  if (!sent.includes('preview-end')) {
    problems.push('the popup never sent restore after the release (state read)');
  }
  const last = landed.lastIndexOf('preview-end');
  if (last !== -1 && landed.slice(last + 1).includes('preview')) {
    problems.push(`preview LANDED after the restore: ${landed.slice(Math.max(0, last - 1)).join(' -> ')}`);
  }
}

// ------------------------------------------------- 5: a drag before status has answered
//
// `wasDuckedBefore` starts as null and only becomes a boolean once the startup routine's
// status has come back. That question talks to every music tab. If the hand is faster, the
// condition `=== false` is false because the value is null — and no restore is sent.

{
  const { sent, slider } = runPopup({ statusDelayMs: 400 });
  await wait(10);                       // status is still in the air
  await drag(slider, [60, 15]);

  if (!sent.includes('preview-end')) {
    problems.push('the popup never sent restore when status had not answered yet');
  }
}

// ------------------------------------------------- 6: the music was already ducked
//
// The self-reinforcing state. `wasDuckedBefore === true` makes the release ABSTAIN from
// restore — the idea being that a running AI turn owns the duck and should keep it. But
// if that duck was in fact a preview that was never cleaned up, every new popup sees the
// same true flag and abstains again. The music is stuck, and reloading the extension
// changes nothing: the state lives in the tab, not in the popup.

{
  const { sent, slider } = runPopup({ statusDelayMs: 5, duckedBefore: true });
  await wait(60);
  await drag(slider, [60, 15]);

  if (!sent.includes('preview-end')) {
    problems.push('the music was already ducked: the preview was left, no restore was sent');
  }
}

// ----------------------------------------------------------------------- outcome

if (problems.length) {
  console.error(`FAIL (${problems.length}):`);
  for (const p of problems) console.error(`  - ${p}`);
  process.exit(1);
}
console.log('All green: the music comes back after dragging "turn down to".');
