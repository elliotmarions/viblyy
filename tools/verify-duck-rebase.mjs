/**
 * Kontrollerar att handen på reglaget mitt i en dämpning flyttar GRUNDEN i stället
 * för att avsluta dämpningen.
 *
 * Bakgrunden: varje användarändring nollade `volumeBeforeDuck`, och därmed
 * förhållandet mellan dämpat och odämpat. Höjde man den dämpade musiken under en
 * AI-tur släppte Flow taget — nivån blev kvar efter turen, och nästa dämpning
 * räknade sina 15 % på den redan dämpade nivån. Musiken kröp nedåt för varje
 * meddelande.
 *
 * Testet kör den riktiga `media-tap.js` i en vm-kontext med ett påhittat
 * HTMLMediaElement, och MÄTER volymen efter ramperna i stället för att läsa koden.
 *
 *   node tools/verify-duck-rebase.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const SOURCE = readFileSync(new URL('../extension/src/content/media-tap.js', import.meta.url), 'utf8');
const FADE_MS = 40;
const problems = [];

/**
 * Ett minimalt DOM med ett äkta accessor-par för `volume` — tappen patchar
 * prototypens setter, så den måste finnas som en riktig deskriptor.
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
      // Webbläsaren fyrar volumechange som en egen uppgift, inte synkront mitt i
      // tilldelningen. Attributionen i tappen räknar på tid, så ordningen spelar roll.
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

  // Tappen skickar sina händelser samma väg som svaren. Vi lyssnar för att kunna
  // skilja "ombaserad" från "handen tog över" utan att gissa ur volymen.
  docListeners.set('flow:event', ev => {
    try { actors.push(JSON.parse(ev.detail)); } catch { /* tyst */ }
  });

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

  return { HTMLMediaElement, send, actors };
}

const wait = ms => new Promise(r => setTimeout(r, ms));

/** Ett spelande element på given volym, registrerat hos tappen via play(). */
function playingAt(HTMLMediaElement, volume) {
  const el = new HTMLMediaElement();
  el.play();                 // prototyp-patchen registrerar elementet här
  el.volume = volume;
  return el;
}

/**
 * Handen på reglaget. Två steg med tydligt olika värden, eftersom en ENSAM ändring
 * som råkar landa på volymen-innan-dämpningen har spelarens signatur och dras ner
 * en gång — det är det medvetna valet i architecture.md, inte något det här testet
 * ska mäta om.
 */
async function dragTo(el, target) {
  el.volume = target * 0.5;
  await wait(20);
  el.volume = target;
  await wait(20);
}

// ------------------------------------------------- 1: höjning mitt i en dämpning
//
// Grunden 0.60, faktorn 0.15 → dämpat 0.09. Handen drar till 0.18, alltså dubbelt.
// Då är den nya grunden 0.18/0.15 = 1.20, klippt till 1.0.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.6);
  await wait(20);

  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);

  await dragTo(el, 0.18);

  if (Math.abs(el.volume - 0.18) > 0.01) {
    problems.push(`handen skrevs över mitt i dämpningen: 0.18 → ${el.volume.toFixed(3)}`);
  }

  await send('restore', { fadeMs: FADE_MS, mode: 'respect-manual' });
  await wait(FADE_MS + 60);

  if (Math.abs(el.volume - 1) > 0.02) {
    problems.push(`grunden följde inte med höjningen: kom tillbaka på ${el.volume.toFixed(2)} mot väntat 1.00`);
  }
}

// ------------------------------------------------- 2: andelen står still efteråt
//
// Det är det här som gör skillnaden hörbar över en hel session: nästa dämpning ska
// räkna sina 15 % på den nya grunden, inte på den dämpade nivån man just drog i.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.4);
  await wait(20);

  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  await dragTo(el, 0.12);                       // ny grund: 0.12/0.15 = 0.80

  await send('restore', { fadeMs: FADE_MS, mode: 'respect-manual' });
  await wait(FADE_MS + 60);
  const grund = el.volume;
  if (Math.abs(grund - 0.8) > 0.02) {
    problems.push(`ny grund blev ${grund.toFixed(2)}, väntat 0.80`);
  }

  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  if (Math.abs(el.volume - 0.8 * 0.15) > 0.01) {
    problems.push(`andra dämpningen räknade på fel grund: ${el.volume.toFixed(3)} mot väntat 0.120`);
  }
}

// ------------------------------------------------- 3: sänkning är samma regel
//
// Symmetrin är själva poängen — förhållandet står still, grunden flyttar. En
// sänkning mitt i turen betyder att man vill ha tystare överlag.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.6);
  await wait(20);

  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  await dragTo(el, 0.03);                       // ny grund: 0.03/0.15 = 0.20

  await send('restore', { fadeMs: FADE_MS, mode: 'respect-manual' });
  await wait(FADE_MS + 60);
  if (Math.abs(el.volume - 0.2) > 0.02) {
    problems.push(`sänkningen ombaserades inte: ${el.volume.toFixed(2)} mot väntat 0.20`);
  }
}

// ------------------------------------------------- 4: utan dämpning rörs ingenting
//
// Höjer man mellan turerna finns ingen grund att flytta — nivån ÄR grunden, och
// nästa dämpning läser den. Regressionsvakt för att ombaseringen inte läcker ut
// till odämpade element.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.3);
  await wait(20);

  await dragTo(el, 0.7);

  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  if (Math.abs(el.volume - 0.7 * 0.15) > 0.01) {
    problems.push(`dämpningen efter en höjning räknade på fel volym: ${el.volume.toFixed(3)} mot väntat 0.105`);
  }
}

// ------------------------------------------------- 5: tystnad bär inget förhållande
//
// Faktorn 0 är reglaget i botten. Då finns ingen andel att bevara — vilket tal som
// helst delat med noll är inte en grund — och handen ska ta över som förut.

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
    problems.push(`tystnad ombaserades i stället för att lämnas: ${el.volume.toFixed(2)} mot 0.25`);
  }
}

// ------------------------------------------------- 6: spelaren ombaseras inte
//
// Den viktigaste regressionsvakten. En spelare som skriver tillbaka sitt eget värde
// får INTE räknas som en hand — hade den fått det vore volymstriden vunnen på
// walkover, och `ducking-unsupported` hade aldrig kunnat inträffa.

{
  const { HTMLMediaElement, send, actors } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.3);
  await wait(20);

  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);

  for (let i = 0; i < 5; i++) { el.volume = 0.3; await wait(15); }
  await wait(40);

  const gavUpp = actors.some(a => a.reason === 'ducking-unsupported');
  if (!gavUpp) {
    problems.push('tappen gav aldrig upp mot en spelare som skriver tillbaka sitt värde');
  }
  const ombaserad = actors.some(a => a.rebasedTo !== undefined);
  if (ombaserad) {
    problems.push('spelarens återskrivning lästes som en hand och flyttade grunden');
  }
}

// ------------------------------------------------- 7: handen vinner under uppgången
//
// Rampen upp är inte en dämpning. Griper handen in där är turen över och Flow på
// väg bort — då ska nivån stå kvar, inte skrivas över resten av rampen.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.6);
  await wait(20);

  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);

  send('restore', { fadeMs: 400, mode: 'respect-manual' });
  await wait(60);                               // mitt i uppgången
  await dragTo(el, 0.45);
  await wait(400);

  if (Math.abs(el.volume - 0.45) > 0.02) {
    problems.push(`rampen skrev över handen under uppgången: 0.45 → ${el.volume.toFixed(2)}`);
  }
}

if (problems.length) {
  for (const p of problems) console.error(`FEL: ${p}`);
  process.exit(1);
}

console.log('OK — handen flyttar grunden, dämpningen står kvar i förhållandet');
process.exit(0);
