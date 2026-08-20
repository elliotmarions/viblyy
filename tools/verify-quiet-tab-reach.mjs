/**
 * Når kommandot fram till en flik som blivit för tyst för att räknas som ljudande?
 *
 * `broadcast` letar upp mottagare med `chrome.tabs.query({ audible: true })`, och en
 * flik som skruvats ner tillräckligt räknas inte längre som audible. Varje kommando som
 * SÄNKER volymen förstör därmed sökningen efter sig själv, och det som ska ta tillbaka
 * musiken hittar ingen att prata med.
 *
 * Stubben nedan är med flit strängare än den webbläsare som mättes: uppmätt i riktig
 * Chromium 2026-08-20 slår flaggan om vid EXAKT noll och ingen annanstans — 0.004
 * räknas fortfarande som ljudande — men var gränsen går är webbläsarens ensak och kan
 * flytta sig. Provet ska fälla koden om den flyttar sig, inte bara om den står still.
 *
 * Pausen hade felet först och löstes med `pausedTabs`. Previewen och dämpningen bar
 * det kvar till 2026-08-15: reglaget "dämpa till" går till 0, och en dragning dit
 * lämnade musiken tyst utan väg tillbaka.
 *
 * Testet kör den RIKTIGA service workern mot ett stubbat `chrome.*` där flikens
 * `audible` följer dess volym — alltså den egenskap hos webbläsaren som fällde oss.
 * Båda tidigare prov för det här felet stubbade bort just workern, och missade det.
 *
 *   node tools/verify-quiet-tab-reach.mjs
 */

import { readFileSync } from 'node:fs';

const url = u => new URL(u, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const problems = [];

// Fliken speglar en riktig spelare: volymen sjunker när tappen får ett kommando, och
// `audible` följer volymen precis som Chrome låter den göra.
const AUDIBLE_FLOOR = 0.05;   // strängare än verkligheten, se noten överst
const tab = { id: 7, url: 'https://open.spotify.com/', title: 'Spotify', volume: 0.8, muted: false };
Object.defineProperty(tab, 'audible', { get: () => tab.volume > AUDIBLE_FLOOR, enumerable: true });

/** Vad tappen tog emot, i ordning. */
const received = [];

const stores = { local: new Map(), session: new Map() };
const area = store => ({
  async get(key) {
    if (key == null) return Object.fromEntries(store);
    const out = {};
    for (const k of [].concat(key)) if (store.has(k)) out[k] = store.get(k);
    return out;
  },
  async set(items) { for (const [k, v] of Object.entries(items)) store.set(k, v); },
  async remove(key) { for (const k of [].concat(key)) store.delete(k); },
  onChanged: { addListener() {} },
});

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
    contains: async () => true,
  }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    executeScript: async () => [],
  }),
  tabs: ns('tabs', {
    query: async q => {
      let out = [tab];
      if (q?.audible) out = out.filter(t => t.audible);
      if (q?.muted === false) out = out.filter(t => !t.muted);
      return out;
    },
    get: async id => {
      if (id !== tab.id) throw new Error('ingen sådan flik');
      return tab;
    },
    // Tappen i miniatyr: den gör mot flikens volym vad den riktiga gör mot elementets.
    sendMessage: async (id, msg) => {
      if (id !== tab.id) throw new Error('ingen sådan flik');
      received.push(msg.cmd);
      if (msg.cmd === 'preview') tab.volume = 0.8 * msg.volume;
      if (msg.cmd === 'duck') tab.volume = 0.8 * msg.volume;
      if (msg.cmd === 'preview-end' || msg.cmd === 'restore') tab.volume = 0.8;
      return { ok: true, affected: 1 };
    },
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  if (!String(u).startsWith('file:')) throw new Error('nätverk avstängt i testet');
  return { ok: true, json: async () => JSON.parse(readFileSync(new URL(u), 'utf8')) };
};

await import('../extension/src/background/index.js');

const control = (cmd, extra = {}) => new Promise(resolve => {
  for (const l of messageListeners) l({ channel: 'flow/control', cmd, ...extra }, { id: 'flow-test' }, resolve);
});

const wait = ms => new Promise(r => setTimeout(r, ms));
await wait(200);

// ------------------------------------------------- 1: dragning ända ner till noll

{
  received.length = 0;
  await control('preview', { volume: 0.15 });
  await control('preview', { volume: 0 });          // reglaget i botten
  if (tab.audible) problems.push('förutsättningen brast: fliken räknas fortfarande som ljudande');

  await control('preview-end');
  await wait(50);

  if (!received.includes('preview-end')) {
    problems.push(`preview-end nådde aldrig fliken. Tappen fick: ${received.join(', ') || '(inget)'}`);
  }
  if (tab.volume < 0.7) {
    problems.push(`musiken kom inte tillbaka: ${tab.volume.toFixed(2)} mot 0.80`);
  }
}

// ------------------------------------------------- 2: en vanlig tur, djupt dämpad
//
// Samma fälla i huvudflödet. Med en dämpning under tröskeln hittar restore ingen
// flik att prata med, och musiken blir kvar nere resten av sessionen.

{
  received.length = 0;
  tab.volume = 0.8;
  await control('settings', { patch: { duckVolume: 0.02 } });

  await control('duck');
  await wait(20);
  if (tab.audible) problems.push('förutsättningen brast: fliken är ljudande trots djup dämpning');

  await control('restore');
  await wait(50);

  if (!received.includes('restore')) {
    problems.push(`restore nådde aldrig fliken. Tappen fick: ${received.join(', ') || '(inget)'}`);
  }
  if (tab.volume < 0.7) {
    problems.push(`musiken kom inte tillbaka efter turen: ${tab.volume.toFixed(2)} mot 0.80`);
  }
}

// ------------------------------------------------- 3: dragningen fortsätter uppåt
//
// Fällan slår till redan MITT I dragningen, inte bara vid släppet. Stannar reglaget
// till i botten hinner Chrome sluta räkna fliken som ljudande — uppmätt i riktig
// Chromium 2026-08-20 tar det drygt en sekund — och nästa preview i samma drag letar
// då i en lista dragningen just tömt. Musiken följer inte med tillbaka upp, hur långt
// man än drar, förrän man släpper.

{
  received.length = 0;
  tab.volume = 0.8;
  await control('preview', { volume: 0.15 });
  await control('preview', { volume: 0 });          // reglaget i botten
  if (tab.audible) problems.push('förutsättningen brast: fliken räknas fortfarande som ljudande');

  await control('preview', { volume: 0.5 });        // och upp igen, utan att släppa
  await wait(50);

  if (received.filter(c => c === 'preview').length < 3) {
    problems.push(`previewen på väg upp nådde aldrig fliken. Tappen fick: ${received.join(', ') || '(inget)'}`);
  }
  if (tab.volume < 0.35) {
    problems.push(`musiken följde inte med reglaget upp: ${tab.volume.toFixed(2)} mot 0.40`);
  }

  await control('preview-end');
  await wait(50);
}

if (problems.length) {
  console.error(`FEL (${problems.length}):`);
  for (const p of problems) console.error(`  - ${p}`);
  process.exit(1);
}
console.log('Allt grönt: kommandot når fram även när fliken tystnat under tröskeln.');
