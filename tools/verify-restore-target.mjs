/**
 * Kontrollerar att `restore` aldrig går till en volym Flow inte mätt.
 *
 * Bakgrunden: `const target = s.volumeBeforeDuck ?? 1`. Minnet är null för allt Flow
 * inte dämpat — en låt som startade efter dämpningen, eller ett element där
 * användaren själv tagit över reglaget — och i `resumeMode: "always"` betydde `?? 1`
 * att rampen gick mot full volym. Alltså max på musik som stod på 30 %, vid varje
 * skickat meddelande, för att inställningen hette "alltid".
 *
 * Testet kör den riktiga `media-tap.js` i en vm-kontext med ett påhittat
 * HTMLMediaElement, och mäter volymen efter rampen i stället för att läsa koden.
 *
 *   node tools/verify-restore-target.mjs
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

/** Ett spelande element på given volym, registrerat hos tappen via play(). */
function playingAt(HTMLMediaElement, volume) {
  const el = new HTMLMediaElement();
  el.play();                 // prototyp-patchen registrerar elementet här
  el.volume = volume;
  return el;
}

// ---------------------------------------------------------------- 1: aldrig dämpad

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.3);
  await wait(20);

  await send('restore', { fadeMs: FADE_MS, mode: 'always' });
  await wait(FADE_MS + 60);

  if (Math.abs(el.volume - 0.3) > 0.01) {
    problems.push(`"alltid" höjde en låt Flow aldrig dämpat: 0.30 → ${el.volume.toFixed(2)}`);
  }
}

// ---------------------------------------------------------------- 2: normalfallet

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.3);
  await wait(20);

  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  const dämpad = el.volume;
  if (dämpad > 0.3 * 0.15 + 0.01) {
    problems.push(`dämpningen nådde inte sitt mål: ${dämpad.toFixed(3)} mot väntat ~0.045`);
  }

  await send('restore', { fadeMs: FADE_MS, mode: 'always' });
  await wait(FADE_MS + 60);
  if (Math.abs(el.volume - 0.3) > 0.01) {
    problems.push(`en dämpad låt kom inte tillbaka till sitt eget värde: ${el.volume.toFixed(2)} mot 0.30`);
  }
}

// ---------------------------------------------------------------- 3: efter uppgivning
//
// Här såg det ut att finnas ett undantag: uppgivningen släcker `duckedByUs` men
// behåller `volumeBeforeDuck`, så "alltid" borde kunna ta tillbaka en spelare som
// vann volymstriden. Mätningen säger nej — rör spelaren volymen efter uppgivningen
// faller händelsen till användar-grenen, som nollar minnet. Kontrollen står kvar för
// att det är den som håller påståendet i `restore()` ärligt: lägena sammanfaller i
// dämpningsläge, och ingetdera får höja volymen.

async function gaveUpOn(send, el) {
  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  // Spelaren lägger tillbaka sitt eget värde, tätt, tills tappen ger upp.
  for (let i = 0; i < 5; i++) { el.volume = 0.3; await wait(15); }
  await wait(40);
}

for (const mode of ['always', 'respect-manual']) {
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, 0.3);
  await wait(20);
  await gaveUpOn(send, el);

  el.volume = 0.05;                        // spelaren står lågt när turen tar slut
  await wait(20);
  await send('restore', { fadeMs: FADE_MS, mode });
  await wait(FADE_MS + 60);

  if (Math.abs(el.volume - 0.05) > 0.01) {
    problems.push(`"${mode}" rörde en volym Flow inte längre minns: 0.05 → ${el.volume.toFixed(2)}`);
  }
}

if (problems.length) {
  for (const p of problems) console.error(`FEL: ${p}`);
  process.exit(1);
}

console.log('OK — restore går aldrig till en volym Flow inte mätt');
process.exit(0);
