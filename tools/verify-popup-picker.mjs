/**
 * Kör den riktiga popupen mot den riktiga service workern och kontrollerar att
 * flikväljaren ritas.
 *
 * Finns för att en tom väljare inte går att skilja från en trasig genom att titta.
 * Sektionen döljs med `hidden`, och varje väg dit — ett kastat `listAiTabs`, ett
 * meddelande som inte når fram, en tom lista — ger exakt samma bild: ingenting.
 * Det kostade två felsökningsrundor med gissningar i stället för mätning.
 *
 * DOM:et är påhittat men elementen är hämtade ur popup.html, så en id-ändring där
 * fäller testet i stället för att smyga förbi det.
 *
 *   node tools/verify-popup-picker.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const POPUP_HTML = readFileSync(url('../extension/src/ui/popup.html'), 'utf8');
const POPUP_JS = readFileSync(url('../extension/src/ui/popup.js'), 'utf8');

const problems = [];

const A = { id: 11, url: 'https://claude.ai/chat/abc', title: 'Flow-arkitektur — Claude', active: true };
const B = { id: 22, url: 'https://claude.ai/code/xyz', title: 'flow — Claude Code', active: false };
const M = { id: 33, url: 'https://open.spotify.com/', title: 'Spotify', audible: true, active: false };

let openTabs = [A, B, M];

// ------------------------------------------------------------ service workern

const stores = { local: new Map(), session: new Map() };

function area(store) {
  return {
    async get(key) {
      if (key == null) return Object.fromEntries(store);
      const out = {};
      for (const k of [].concat(key)) if (store.has(k)) out[k] = store.get(k);
      return out;
    },
    async set(items) { for (const [k, v] of Object.entries(items)) store.set(k, v); },
    async remove(key) { for (const k of [].concat(key)) store.delete(k); },
    onChanged: { addListener() {} },
  };
}

const messageListeners = [];

function autoStub(name) {
  return new Proxy(() => undefined, {
    get(_t, prop) {
      if (prop === 'then') return undefined;
      if (prop === 'addListener') return () => {};
      return autoStub(`${name}.${String(prop)}`);
    },
    apply() { return autoStub(`${name}()`); },
  });
}

const ns = (name, obj) => new Proxy(obj, {
  get: (t, prop) => (prop in t ? t[prop] : autoStub(`${name}.${String(prop)}`)),
});

const readJson = u => JSON.parse(readFileSync(new URL(u), 'utf8'));

globalThis.chrome = new Proxy({
  storage: ns('storage', { local: area(stores.local), session: area(stores.session) }),
  runtime: ns('runtime', {
    id: 'flow-test',
    getURL: p => url(`../extension/${p}`).href,
    getManifest: () => manifest,
    onMessage: { addListener: l => messageListeners.push(l) },
    lastError: null,
  }),
  permissions: ns('permissions', {
    getAll: async () => ({ origins: manifest.host_permissions, permissions: [] }),
    contains: async () => false,
  }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    executeScript: async () => [],
  }),
  tabs: ns('tabs', {
    query: async q => {
      let out = [...openTabs];
      if (q?.audible) out = out.filter(t => t.audible);
      if (q?.active) out = out.filter(t => t.active);
      return out;
    },
    get: async id => {
      const tab = openTabs.find(t => t.id === id);
      if (!tab) throw new Error('ingen sådan flik');
      return tab;
    },
    sendMessage: async () => ({ ok: true, affected: 0, elements: [] }),
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  if (!String(u).startsWith('file:')) throw new Error('nätverk avstängt i testet');
  return { ok: true, json: async () => readJson(u) };
};

await import('../extension/src/background/index.js');

// ------------------------------------------------------------ popupens DOM

/**
 * Elementen hämtas ur popup.html i stället för att räknas upp här. Byter någon ett
 * id i markupen ska testet falla, inte tyst rita mot ett element som inte finns.
 */
const ids = [...POPUP_HTML.matchAll(/\bid="([^"]+)"/g)].map(m => m[1]);

class El {
  constructor(tag = 'div') {
    this.tagName = tag.toUpperCase();
    this.children = [];
    this.dataset = {};
    this.style = { setProperty() {} };
    this._attrs = {};
    this._on = {};
    this.hidden = false;
    this.textContent = '';
    this.className = '';
    this.title = '';
    this.value = '0';
    this.max = '100';
    this.checked = false;
  }
  append(...nodes) { this.children.push(...nodes); }
  replaceChildren(...nodes) { this.children = nodes; }
  setAttribute(k, v) { this._attrs[k] = String(v); }
  getAttribute(k) { return this._attrs[k] ?? null; }
  addEventListener(type, fn) { (this._on[type] ??= []).push(fn); }
  querySelectorAll() { return []; }
  /** Texten i raden, ihopsatt av barnen — det användaren faktiskt läser. */
  get text() {
    if (this.textContent) return this.textContent;
    return this.children.map(c => (c instanceof El ? c.text : '')).join(' ').trim();
  }
}

const byId = new Map(ids.map(id => [id, new El()]));

const document = {
  getElementById: id => byId.get(id) ?? null,
  querySelectorAll: () => [],
  createElement: tag => new El(tag),
  createElementNS: (_ns, tag) => new El(tag),
  createTextNode: text => Object.assign(new El('#text'), { textContent: String(text) }),
  addEventListener() {},
};

const popupChrome = {
  runtime: {
    id: 'flow-test',
    getURL: p => url(`../extension/${p}`).href,
    lastError: null,
    openOptionsPage() {},
    // Popupens enda väg till workern. Går genom samma lyssnare som i skarp drift.
    sendMessage: msg => new Promise((resolve, reject) => {
      const timer = setTimeout(() => reject(new Error(`inget svar på ${msg.cmd}`)), 4000);
      let answered = false;
      for (const l of messageListeners) {
        l(msg, { id: 'flow-test' }, value => {
          if (answered) return;
          answered = true;
          clearTimeout(timer);
          resolve(value);
        });
      }
    }),
  },
};

const context = {
  console: { log() {}, warn() {}, error() {} },
  document,
  chrome: popupChrome,
  fetch: globalThis.fetch,
  requestAnimationFrame: fn => setTimeout(fn, 0),
  setTimeout, clearTimeout, Promise, JSON, Math, Number, String, Object, Set, RegExp, Error,
};
context.window = context;
vm.createContext(context);

let threw = null;
try {
  vm.runInContext(POPUP_JS, context);
} catch (e) {
  threw = e;
}
if (threw) problems.push(`popup.js kastade vid start: ${threw.message}`);

await new Promise(r => setTimeout(r, 400));

// ------------------------------------------------------------ vad blev det

const section = byId.get('control-section');
const picker = byId.get('aiTabs');
const help = byId.get('controlHelp');

if (section.hidden) {
  problems.push('flikväljaren är dold trots två öppna AI-flikar');
}

// En rad för automatiken plus en per AI-flik. Musikfliken ska inte med.
if (picker.children.length !== 3) {
  problems.push(`väljaren fick ${picker.children.length} rader, väntat 3 ` +
                `(Automatiskt + två AI-flikar): ${picker.children.map(c => c.text).join(' | ')}`);
}

const rader = picker.children.map(c => c.text);
if (!rader.some(t => t.includes('Flow-arkitektur'))) {
  problems.push(`flikens titel syns inte i väljaren: ${rader.join(' | ')}`);
}
// Chrome hänger på tjänstens namn i titeln; det ska inte stå två gånger på en rad.
if (rader.some(t => (t.match(/Claude Code/g) ?? []).length > 1)) {
  problems.push(`tjänstenamnet står dubbelt: ${rader.join(' | ')}`);
}

if (!help.textContent) problems.push('hjälptexten under väljaren är tom');

// Automatiken ska vara förvald när ingenting är låst.
//
// Väljaren är en rullgardin sedan 2026-08-22, inte en lodrät lista med knappar.
// Valet läses därför ur `select.value` i stället för ur `aria-pressed` per rad.
// Bytet var en höjdfråga: listan växte 39 px per öppen AI-flik, och popupen
// rullade vid tre flikar. Innebörden provet mäter är oförändrad — att automatiken
// är förvald, att ett val låser, och att låsningen syns i kontrollen efteråt.
if (picker.value !== 'auto') {
  problems.push(`"Följ senast använda" är inte förvalt när ingen flik är låst (value=${picker.value})`);
}

// ------------------------------------------------------------ ett val låser

const aiTabId = picker.children[1]?.value;
picker.value = aiTabId;
for (const fn of picker._on?.change ?? []) fn({ target: picker });
await new Promise(r => setTimeout(r, 300));

const efter = byId.get('aiTabs');
if (efter.value !== aiTabId) {
  problems.push(`ett val i väljaren låste inte fliken (value=${efter.value}, väntat ${aiTabId})`);
}
if (efter.value === 'auto') {
  problems.push('"Följ senast använda" står kvar som valt efter att en flik låsts');
}

// Att välja automatiken igen ska släppa låsningen. Med knapprader var raden en
// växel — klick på den låsta raden låste upp. En rullgardin har ingen växel, och
// ska inte låtsas ha en: vägen tillbaka är att välja automatiken.
picker.value = 'auto';
for (const fn of picker._on?.change ?? []) fn({ target: picker });
await new Promise(r => setTimeout(r, 300));

if (byId.get('aiTabs').value !== 'auto') {
  problems.push('att välja automatiken igen släppte inte låsningen');
}

// ------------------------------------------------------------ en ensam flik

openTabs = [A, M];
stores.session.clear();
byId.get('aiTabs').replaceChildren();
byId.get('control-section').hidden = false;

const info = await popupChrome.runtime.sendMessage({ channel: 'flow/control', cmd: 'ai-tabs' });
if (info.tabs.length !== 1) {
  problems.push(`med en AI-flik öppen listade workern ${info.tabs.length}`);
}

// `flowTabs()` är felsökningsvägen som README hänvisar till, och samtidigt det enda
// som skiljer den här versionen från en äldre i konsolen. Försvinner den finns inget
// sätt att svara på "kör jag ens den nya koden?".
if (typeof globalThis.flowTabs !== 'function') {
  problems.push('flowTabs() saknas i workern — felsökningsvägen i README fungerar inte');
} else if (!Array.isArray((await globalThis.flowTabs())?.tabs)) {
  problems.push('flowTabs() svarade inte med en fliklista');
}

const status = await popupChrome.runtime.sendMessage({ channel: 'flow/control', cmd: 'status' });
if (!Array.isArray(status?.aiTabs?.tabs)) {
  problems.push('flowStatus().aiTabs saknas — felsökningsvägen i README fungerar inte');
}

// ------------------------------------------------------------ utfall

if (problems.length) {
  for (const p of problems) console.error(`FEL: ${p}`);
  process.exit(1);
}

console.log('OK — popupen ritar flikväljaren, och ett klick låser');
process.exit(0);
