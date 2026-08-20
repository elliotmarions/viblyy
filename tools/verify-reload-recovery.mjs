/**
 * Kontrollerar att en dämpning inte blir stående när tillägget laddas om.
 *
 * Rapporterat 2026-08-15, och det som gjorde varje felsökningsrunda den dagen
 * omöjlig att lita på: laddar man om tillägget medan musiken är dämpad kommer den
 * aldrig tillbaka. Bron i varje öppen flik blir föräldralös — loggen säger
 * `Could not establish connection` — och workern startar med tomt minne, så ingen
 * tur tar slut och ingen `restore` skickas.
 *
 * Uppmätt i riktig Chromium 2026-08-20 med `tools/probe-extension-reload.mjs`:
 * tappen i MAIN world lever kvar med hela sitt tillstånd (`volumeBeforeDuck` 0.80),
 * och en `restore` efter ny injicering tar musiken tillbaka. Det saknades alltså
 * bara någon som frågade. Workern gör det numera själv, en gång per laddning.
 *
 * Det här provet kör den riktiga service workern mot påhittade flikar och mäter vad
 * den skickar vid start. Tappens egen `respect-manual`-spärr — att bara röra element
 * Flow själv dämpat — är mätt i `verify-restore-target.mjs` och upprepas inte här.
 *
 *   node tools/verify-reload-recovery.mjs
 */

import { readFileSync } from 'node:fs';

const url = u => new URL(u, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));

const problems = [];

// ------------------------------------------------------------ flikarna

/**
 * Fyra flikar, och tre av dem finns för att svepet ska ha något att välja bort.
 *
 * `url` saknas för flik 3 av samma skäl som i skarp drift: Chrome döljer adressen
 * för origins vi inte har host permission till, och det är gränsen för vad vi får
 * röra. Flik 4 är bortkastad — sidan finns inte kvar att dämpa, och en injicering
 * hade väckt den för ingenting.
 */
function makeTabs() {
  return [
    { id: 1, url: 'https://open.spotify.com/', ducked: true, paused: false },
    { id: 2, url: 'https://claude.ai/', ducked: false, paused: false },
    { id: 3, url: undefined, ducked: true, paused: false },
    { id: 4, url: 'https://music.youtube.com/', ducked: true, paused: true, discarded: true },
  ];
}

let tabs = makeTabs();
let sent = [];
let injected = [];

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
    onMessage: { addListener() {} },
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
    executeScript: async ({ target }) => { injected.push(target.tabId); return []; },
  }),
  tabs: ns('tabs', {
    query: async q => {
      let out = tabs;
      if (q?.audible) out = out.filter(() => false);   // inget "låter" efter en omladdning
      return out;
    },
    get: async id => tabs.find(t => t.id === id) ?? Promise.reject(new Error('ingen sådan flik')),
    sendMessage: async (id, msg) => {
      const tab = tabs.find(t => t.id === id);
      if (!tab) throw new Error('ingen sådan flik');
      if (!injected.includes(id)) throw new Error('Could not establish connection.');
      sent.push({ id, cmd: msg.cmd, mode: msg.mode });

      // Tappen i miniatyr: `respect-manual` rör bara det Flow själv tagit.
      if (msg.cmd === 'restore' && tab.ducked) { tab.ducked = false; return { ok: true, affected: 1 }; }
      if (msg.cmd === 'resume' && tab.paused) { tab.paused = false; return { ok: true, affected: 1 }; }
      return { ok: true, affected: 0 };
    },
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  if (!String(u).startsWith('file:')) throw new Error('nätverk avstängt i testet');
  return { ok: true, json: async () => JSON.parse(readFileSync(new URL(u), 'utf8')) };
};

/** Workerns start är fire-and-forget. Vänta tills den slutat skicka. */
async function settle(ticks = 25) {
  for (let i = 0, quiet = 0; i < 400 && quiet < ticks; i++) {
    const before = sent.length + injected.length;
    await new Promise(r => setTimeout(r, 1));
    quiet = before === sent.length + injected.length ? quiet + 1 : 0;
  }
}

// ------------------------------------------------------------ 1: efter en omladdning

await import('../extension/src/background/index.js');
await settle();

const swept = sent.filter(m => m.id === 1);
if (!swept.some(m => m.cmd === 'restore' && m.mode === 'respect-manual')) {
  problems.push('flik 1 fick ingen restore vid workerstart — dämpningen blir stående');
}
if (!swept.some(m => m.cmd === 'resume' && m.mode === 'respect-manual')) {
  problems.push('flik 1 fick ingen resume — en dämpning som slutat som paus blir stående');
}
if (tabs[0].ducked) problems.push('flik 1 är fortfarande dämpad efter svepet');

if (!injected.includes(1)) {
  problems.push('svepet pratade utan att injicera först — efter en omladdning är bron föräldralös');
}
if (sent.some(m => m.id === 3)) problems.push('svepet rörde en flik vi saknar host permission till');
if (injected.includes(4) || sent.some(m => m.id === 4)) {
  problems.push('svepet väckte en bortkastad flik');
}
if (!sent.some(m => m.id === 2)) {
  problems.push('svepet hoppade över en flik utan dämpning — vi kan inte veta i förväg vilka som är strandade');
}

// ------------------------------------------------------------ 2: workern vaknar ur sömn

const before = sent.length;
tabs = makeTabs();
injected = [];
await import('../extension/src/background/index.js?vaken');
await settle();

if (sent.length !== before) {
  problems.push(`workern svepte om trots att markören låg kvar: ${sent.length - before} kommando(n)`);
}

// ------------------------------------------------------------ 3: nästa laddning sveper igen

stores.session.clear();
sent = [];
injected = [];
tabs = makeTabs();
await import('../extension/src/background/index.js?omladdad');
await settle();

if (!sent.some(m => m.id === 1 && m.cmd === 'restore')) {
  problems.push('en ny laddning svepte inte — markören måste följa storage.session, som töms av omladdningen');
}

// ------------------------------------------------------------ utfall

if (problems.length) {
  console.error('FEL:');
  for (const p of problems) console.error(' -', p);
  process.exit(1);
}
console.log('OK — en dämpning som stod kvar vid omladdning tas tillbaka, och bara en gång per laddning');
