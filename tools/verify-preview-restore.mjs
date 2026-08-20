/**
 * Kontrollerar att musiken kommer tillbaka efter att man dragit i "dämpa till".
 *
 * Rapporterat 2026-08-15: drar man reglaget för att höra nivån stannar musiken kvar
 * på den låga volymen efteråt.
 *
 * Popupen skickar `preview` under dragningen och `preview-end` när reglaget släpps.
 * De två är egna asynkrona vändor genom service workern och ordningen mellan dem är
 * inte given: den sista `input` köar sin preview i en `requestAnimationFrame` medan
 * `change` redan är på väg.
 *
 * Tre fel har bott här, alla med samma symtom — musiken stannar kvar lågt:
 *
 *   1. en preview som landar efter släppet dämpar om, och inget städar upp
 *   2. släppet frågade en statusbild som ännu inte kommit, och avstod då från att
 *      göra någonting alls
 *   3. var musiken redan dämpad avstod släppet med flit — vilket låste läget, för
 *      nästa dragning såg samma dämpning och avstod igen
 *
 * Testet kör den riktiga `media-tap.js` och den riktiga `popup.js` och mäter volymen
 * respektive vad som skickas, i stället för att resonera om ordningen.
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

  // Flera svarslyssnare samtidigt: ett enda `docListeners.set` per anrop skriver över
  // föregående, och då tystnar det svar som kom först. Previewen och restore ligger
  // i luften samtidigt i just det fall testet finns för.
  docListeners.set('flow:res', ev => {
    const { id, payload } = JSON.parse(ev.detail);
    for (const w of [...resWaiters]) if (w.id === id) { resWaiters.delete(w); w.resolve(payload); }
  });

  let nextId = 1;
  const send = (cmd, extra = {}) => new Promise(resolve => {
    const id = nextId++;
    resWaiters.add({ id, resolve });
    document.dispatchEvent(new context.CustomEvent('flow:cmd', {
      type: 'flow:cmd',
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
    problems.push(`${label}: ${actual.toFixed(3)} mot väntat ${expected.toFixed(3)}`);
    return false;
  }
  return true;
};

// ------------------------------------------------- 1: dragning, sedan släpp i ordning
//
// Så här är det TÄNKT att gå. Previewarna hinner fram före släppet, och musiken
// kommer tillbaka till sin egen volym.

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
  check('efter släpp, previewarna först', el.volume, START);
}

// ------------------------------------------------- 2 och 3: varför ordningen måste hållas
//
// De här två beskriver följden, inte ett krav på tappen. En preview mot odämpad musik
// SKA dämpa — det är hela dess uppgift, och tappen har ingen aning om att ett släpp
// hunnit ske. Att en preview som kommer efter släppet låser musiken lågt är alltså
// väntat, och det är just därför popupen måste garantera ordningen i stället.
//
// De står kvar som mätning för att den dagen någon frestas flytta ansvaret hit ska
// siffran finnas: 0.120 av 0.800, och ingenting som tar tillbaka den.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, START);
  await wait(20);

  await send('preview', { volume: 0.15 });
  await wait(10);

  await send('preview-end', { fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  check('släpp efter preview', el.volume, START);

  // Den eftersläpande previewen: släppet har nollat minnet, så den mäter den
  // återställda volymen som ny grund och sänker därifrån.
  await send('preview', { volume: 0.15 });
  await wait(60);
  check('följden av en preview efter släppet', el.volume, START * 0.15);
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

  // Mitt i rampen avbryts den, och minnet är kvar — samma låga nivå, andra vägen dit.
  check('följden av en preview mitt i rampen', el.volume, START * 0.15);
}

// ------------------------------------------------- 3b: dragning mitt i en AI-tur
//
// Turen äger dämpningen. Att prova en nivå ska då lämna musiken på den nivå man
// lyssnat sig fram till — inte höja den mitt i turen — och turens egen restore ska
// fortfarande ta den hela vägen tillbaka efteråt.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, START);
  await wait(20);

  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  check('turen dämpade', el.volume, START * 0.15);

  await send('preview', { volume: 0.40 });
  await wait(20);
  await send('preview-end', { fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  check('efter släpp mitt i turen', el.volume, START * 0.40);

  await send('restore', { fadeMs: FADE_MS, mode: 'respect-manual' });
  await wait(FADE_MS + 60);
  check('turens egen restore efteråt', el.volume, START);
}

// ------------------------------------------------- 3c: två dragningar i följd
//
// Rapporterat 2026-08-15: "många kommer att prova nya volymer under tiden AIn jobbar".
// Uppgången efter det första släppet rampar, och `duckedByUs` nollas först när rampen
// är klar. Läste släppet ägarskapet ur den flaggan såg den andra dragningen en sann
// flagga, trodde att en AI-tur ägde dämpningen och lämnade musiken nere — mitt i det
// enda arbetsflöde reglaget finns för.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, START);
  await wait(20);

  await send('preview', { volume: 0.15 });
  await wait(10);
  await send('preview-end', { fadeMs: FADE_MS });

  // Andra dragningen börjar MEDAN uppgången fortfarande rampar.
  await wait(Math.round(FADE_MS / 3));
  await send('preview', { volume: 0.30 });
  await wait(10);
  check('andra dragningen dämpar', el.volume, START * 0.30, 0.06);

  await send('preview-end', { fadeMs: FADE_MS });
  await wait(FADE_MS + 80);
  check('efter andra släppet', el.volume, START);
}

// ------------------------------------------------- 3e: dragningen passerar botten
//
// Reglaget går till 0, och 0 betyder tystnad. Previewen väljer sina element med
// `isPlaying`, som kräver volym över noll — alltså gör en dragning ner i botten
// elementet osynligt för varje senare preview i samma drag. Musiken följer inte med
// tillbaka upp, hur långt man än drar, förrän man släpper.
//
// Uppmätt i riktig Chromium 2026-08-20 med `tools/probe-slider-live.mjs`:
// `preview(0)` ger `affected: 1`, och `preview(0.5)` direkt därefter ger
// `affected: 0` med volymen kvar på 0.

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
  check('och upp igen, utan att släppa', el.volume, START * 0.50);

  await send('preview-end', { fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  check('efter släpp från botten och upp', el.volume, START);
}

// ------------------------------------------------- 3d: dragning under strömningen
//
// Under ett AI-svar är musiken uppe — turen dämpar först när svaret är klart. Att
// prova en nivå då ska alltså sluta med att musiken går tillbaka upp och stannar där
// tills turen själv dämpar.

{
  const { HTMLMediaElement, send } = makeTap();
  const el = playingAt(HTMLMediaElement, START);
  await wait(20);

  for (const v of [0.40, 0.20, 0.10]) {
    await send('preview', { volume: v });
    await wait(8);
    await send('preview-end', { fadeMs: FADE_MS });
    await wait(12);                       // nästa dragning börjar mitt i rampen
  }
  await wait(FADE_MS + 80);
  check('efter flera dragningar under strömningen', el.volume, START);

  // Och turen som kommer efteråt ska fortfarande dämpa från rätt grund.
  await send('duck', { volume: 0.15, fadeMs: FADE_MS });
  await wait(FADE_MS + 60);
  check('turens dämpning efteråt', el.volume, START * 0.15);
}

// ================================================================== popupen
//
// Tappen ovan visar följden. Här mäts orsaken: skickar popupen över huvud taget
// någon restore när reglaget släpps, och kommer det något preview efter den?
//
// Popupen körs på riktigt, mot en stubbad `chrome.runtime.sendMessage` som bara
// bokför vad som skickas. Workern tillför ingenting till just den frågan.

const POPUP_JS = readFileSync(new URL('../extension/src/ui/popup.js', import.meta.url), 'utf8');
const POPUP_HTML = readFileSync(new URL('../extension/src/ui/popup.html', import.meta.url), 'utf8');

/**
 * @param statusDelayMs Hur länge `status` dröjer. Popupen avgör "var musiken dämpad
 *   innan?" i sin startrutin, och den frågan går genom varje musikflik — så svaret
 *   kan mycket väl komma efter att en snabb hand redan dragit i reglaget.
 */
function runPopup({ statusDelayMs, duckedBefore = false }) {
  const sent = [];
  // Vad som SKICKAS och vad som LANDAR är två olika listor, och det är hela poängen.
  // Preview och restore är egna vändor genom service workern; att den ena avgick
  // först säger ingenting om vilken som kom fram först. Previewen får därför ta
  // längre tid än restore här — den ordningen är tillåten, och koden måste tåla den.
  const landed = [];

  // Elementen hämtas ur popup.html, inte ur en lista här: byter någon ett id ska
  // testet falla i stället för att tyst rita mot ett element som inte finns.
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
    runtime: {
      id: 'flow-test',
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
    fetch: async () => { throw new Error('inget nät i testet'); },
    requestAnimationFrame: fn => setTimeout(fn, 0),
    setTimeout, clearTimeout, Promise, JSON, Math, Number, String, Object, Set, RegExp, Error,
  };
  context.window = context;
  vm.createContext(context);
  vm.runInContext(POPUP_JS, context);

  return { sent, landed, slider: byId.get('duckVolume') };
}

/**
 * En dragning. Sista `input` följs av `change` utan mellanliggande väntan — så gör
 * en mus: det sista reglagesteget och släppet ligger i samma andetag, och previewen
 * för det steget hinner inte fram innan släppet är ett faktum.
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

// ------------------------------------------------- 4: dragning efter att popupen läst av

{
  const { sent, landed, slider } = runPopup({ statusDelayMs: 5 });
  await wait(60);                       // startrutinen hinner klart
  await drag(slider, [60, 30, 15]);

  if (!sent.includes('preview-end')) {
    problems.push('popupen skickade aldrig restore efter släpp (avläst läge)');
  }
  const last = landed.lastIndexOf('preview-end');
  if (last !== -1 && landed.slice(last + 1).includes('preview')) {
    problems.push(`preview LANDADE efter restore: ${landed.slice(Math.max(0, last - 1)).join(' -> ')}`);
  }
}

// ------------------------------------------------- 5: dragning innan status svarat
//
// `wasDuckedBefore` börjar som null och blir boolean först när startrutinens status
// kommit tillbaka. Den frågan pratar med varje musikflik. Hinner handen före är
// villkoret `=== false` falskt för att värdet är null — och ingen restore skickas.

{
  const { sent, slider } = runPopup({ statusDelayMs: 400 });
  await wait(10);                       // status är fortfarande i luften
  await drag(slider, [60, 15]);

  if (!sent.includes('preview-end')) {
    problems.push('popupen skickade aldrig restore när status ännu inte svarat');
  }
}

// ------------------------------------------------- 6: musiken var redan dämpad
//
// Det självförstärkande läget. `wasDuckedBefore === true` gör att släppet AVSTÅR från
// restore — tanken är att en pågående AI-tur äger dämpningen och ska få behålla den.
// Men var den dämpningen i själva verket en preview som aldrig städades upp, ser varje
// ny popup samma sanna flagga och avstår igen. Musiken sitter fast, och att ladda om
// tillägget ändrar ingenting: tillståndet bor i fliken, inte i popupen.

{
  const { sent, slider } = runPopup({ statusDelayMs: 5, duckedBefore: true });
  await wait(60);
  await drag(slider, [60, 15]);

  if (!sent.includes('preview-end')) {
    problems.push('musiken var redan dämpad: previewen lämnades kvar, ingen restore skickades');
  }
}

// ----------------------------------------------------------------------- utfall

if (problems.length) {
  console.error(`FEL (${problems.length}):`);
  for (const p of problems) console.error(`  - ${p}`);
  process.exit(1);
}
console.log('Allt grönt: musiken kommer tillbaka efter dragning i "dämpa till".');
