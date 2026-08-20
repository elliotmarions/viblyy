/**
 * Kör den riktiga service workern mot ett stubbat chrome.* och kontrollerar att
 * kodägda nycklar aldrig fastnar i chrome.storage.local.
 *
 * Varför det behöver en egen kontroll: `fadeInMs` går inte att ställa in i något
 * gränssnitt, men `settings`-patchen skrev tidigare tillbaka hela det DEFAULTS-fyllda
 * objektet. Första knapptrycket i popupen frös alltså rampernas längd per installation,
 * och en ändring i koden nådde aldrig fram. Felet syns inte i något gränssnitt — allt
 * rapporterar lyckat, musiken beter sig bara som förut.
 *
 *   node tools/verify-settings-persistence.mjs
 */

import { readFileSync } from 'node:fs';

const manifest = JSON.parse(
  readFileSync(new URL('../extension/manifest.json', import.meta.url), 'utf8'));

const local = new Map();
const session = new Map();

function area(store) {
  return {
    async get(key) {
      if (key === null || key === undefined) return Object.fromEntries(store);
      const keys = Array.isArray(key) ? key : [key];
      const out = {};
      for (const k of keys) if (store.has(k)) out[k] = store.get(k);
      return out;
    },
    async set(items) { for (const [k, v] of Object.entries(items)) store.set(k, v); },
    async remove(key) { for (const k of [].concat(key)) store.delete(k); },
    onChanged: { addListener() {} },
  };
}

const messageListeners = [];

/**
 * Allt utanför storage stubbas platt: workern registrerar lyssnare och startar
 * register- och desktop-loopen vid import, och inget av det hör hit. En Proxy
 * svarar på den ytan utan att den behöver räknas upp — den växer med API:t.
 */
function autoStub(name) {
  const fn = () => undefined;
  return new Proxy(fn, {
    get(_t, prop) {
      if (prop === 'then') return undefined;               // inte en thenable
      if (prop === 'addListener') {
        return name === 'runtime.onMessage' ? l => messageListeners.push(l) : () => {};
      }
      return autoStub(`${name}.${String(prop)}`);
    },
    apply() { return autoStub(`${name}()`); },
  });
}

/** Ett namnrum som svarar på det jag skrivit och autostubbar resten. */
const ns = (name, obj) => new Proxy(obj, {
  get: (t, prop) => (prop in t ? t[prop] : autoStub(`${name}.${String(prop)}`)),
});

globalThis.chrome = new Proxy({
  storage: ns('storage', { local: area(local), session: area(session) }),
  runtime: ns('runtime', {
    id: 'flow-test',
    getURL: p => `chrome-extension://flow-test/${p}`,
    getManifest: () => manifest,
    onMessage: { addListener: l => messageListeners.push(l) },
    lastError: null,
  }),
  permissions: ns('permissions', {
    getAll: async () => ({ origins: [], permissions: [] }),
    contains: async () => true,
  }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    executeScript: async () => [],
  }),
  tabs: ns('tabs', {
    query: async () => [],
    sendMessage: async () => ({ ok: true, affected: 0 }),
  }),
}, {
  get(target, prop) {
    if (prop in target) return target[prop];
    return autoStub(String(prop));
  },
});

globalThis.fetch = async () => { throw new Error('nätverk avstängt i testet'); };

await import('../extension/src/background/index.js');

if (!messageListeners.length) {
  console.error('FEL: ingen onMessage-lyssnare registrerades — testet mäter ingenting');
  process.exit(1);
}

const send = msg => new Promise((resolve, reject) => {
  const timer = setTimeout(() => reject(new Error(`inget svar på ${msg.cmd}`)), 5000);
  const done = value => { clearTimeout(timer); resolve(value); };
  for (const l of messageListeners) {
    try { l(msg, { id: 'flow-test' }, done); }
    catch (e) { console.error('lyssnare kastade:', e); }
  }
});

const CODE_OWNED = ['fadeOutMs', 'fadeInMs'];
const problems = [];

// 1. En vanlig ändring i popupen får inte lägga ramplängderna i lagret.
const afterPatch = await send({ channel: 'flow/control', cmd: 'settings', patch: { duckVolume: 0.3 } });
const stored = local.get('flow/settings') ?? {};

for (const key of CODE_OWNED) {
  if (key in stored) problems.push(`${key} skrevs till chrome.storage.local av en vanlig patch`);
  if (typeof afterPatch?.[key] !== 'number') problems.push(`${key} saknas i svaret till popupen`);
}
if (stored.duckVolume !== 0.3) problems.push('patchens egna värde nådde inte lagret');

// 2. En installation som redan frusit värdet ska tina: lagret vinner inte över koden.
local.set('flow/settings', { duckVolume: 0.3, fadeInMs: 450, fadeOutMs: 900 });
const afterThaw = await send({ channel: 'flow/control', cmd: 'settings', patch: { mode: 'duck' } });
const thawed = local.get('flow/settings') ?? {};

for (const key of CODE_OWNED) {
  if (key in thawed) problems.push(`${key} låg kvar i lagret efter en ny patch`);
}
if (afterThaw.fadeInMs === 450) {
  problems.push('fadeInMs lästes fortfarande ur lagret (450) i stället för ur DEFAULTS');
}
if (afterThaw.duckVolume !== 0.3) problems.push('rensningen tog med sig en användarinställning');

// 3. Reglaget bottnar på 1 %, och golvet gäller också det som redan ligger i lagret.
//
// En sparad nolla från en äldre version får inte överleva som dämpningsnivå: 0 är den
// enda volym Chrome slutar räkna som `audible` — uppmätt i riktig Chromium 2026-08-20
// är 0.004 fortfarande ljudande — och en tur som dämpar dit tappar sin egen flik.
// Golvet ligger därför vid inläsningen och inte bara i popupen.

{
  const floored = await send({ channel: 'flow/control', cmd: 'settings', patch: { duckVolume: 0 } });
  if (floored.duckVolume !== 0.01) {
    problems.push(`en patch med 0 gav ${floored.duckVolume} i stället för golvet 0.01`);
  }
  if ((local.get('flow/settings') ?? {}).duckVolume !== 0.01) {
    problems.push('nollan skrevs till lagret i stället för golvet');
  }

  // Rakt in i lagret, som en äldre version hade lämnat det.
  local.set('flow/settings', { duckVolume: 0 });
  const läst = await send({ channel: 'flow/control', cmd: 'status' });
  if (läst.settings.duckVolume !== 0.01) {
    problems.push(`en sparad nolla lästes som ${läst.settings.duckVolume} i stället för 0.01`);
  }
}

if (problems.length) {
  for (const p of problems) console.error(`FEL: ${p}`);
  process.exit(1);
}

console.log('OK — kodägda nycklar stannar i koden');
console.log(`     fadeOutMs ${afterThaw.fadeOutMs} ms ned, fadeInMs ${afterThaw.fadeInMs} ms upp`);
console.log(`     lagret innehåller: ${JSON.stringify(thawed)}`);
