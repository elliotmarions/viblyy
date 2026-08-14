/**
 * Kontrollerar regel 5 — vem som får röra musiken när flera AI-flikar är öppna.
 *
 * Två saker mäts. Den första är att regeln gäller åt BÅDA hållen. Den satt bara på
 * dämpningen: `onRequestEnd` och `noteDomIdle` jämförde mot `activeAiTabId`, medan
 * `onRequestStart` och `noteDomGenerating` fyrade `onGenerating` villkorslöst. Med
 * två flikar öppna räckte det att den andra började skriva för att musiken skulle
 * komma tillbaka mitt i ditt läsande — och när samma flik blev klar stoppades
 * dämpningen av regeln, så musiken låg kvar uppe till nästa gång DIN flik gjorde en
 * hel tur. Asymmetrin var själva felet: en signal som bara fungerar åt ena hållet
 * lämnar tillståndet fel, inte bara sent.
 *
 * Den andra är låsningen: väljer man en flik i popupen ska ingen annan kunna ta över,
 * inte ens genom att vara den man tittar på.
 *
 *   node tools/verify-tab-control.mjs
 */

import { readFileSync } from 'node:fs';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const problems = [];

// A är Claude-fliken man sitter i. B är den andra — en till AI-flik som skriver
// för sig själv. M är musiken.
const A = { id: 11, url: 'https://claude.ai/chat/abc', title: 'Flow-arkitektur', active: true };
const B = { id: 22, url: 'https://chatgpt.com/c/def', title: 'Sidospår', active: false };
const M = { id: 33, url: 'https://open.spotify.com/', title: 'Spotify', audible: true, active: false };

const COMPLETION = {
  [A.id]: 'https://claude.ai/api/organizations/o/chat_conversations/c/completion',
  [B.id]: 'https://chatgpt.com/backend-api/f/conversation',
};

let openTabs = [A, B, M];
const commands = [];

// ------------------------------------------------------------ chrome-stub

const local = new Map();
const session = new Map();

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
const web = { start: [], end: [] };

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
  storage: ns('storage', { local: area(local), session: area(session) }),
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
  webRequest: ns('webRequest', {
    onBeforeRequest: { addListener: l => web.start.push(l) },
    onCompleted: { addListener: l => web.end.push(l) },
    onErrorOccurred: { addListener: () => {} },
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
    sendMessage: async (tabId, msg) => {
      if (msg?.channel === 'flow/music-cmd') commands.push({ tabId, cmd: msg.cmd });
      return { ok: true, affected: 1 };
    },
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  if (!u.startsWith('file:')) throw new Error('nätverk avstängt i testet');
  return { ok: true, json: async () => JSON.parse(readFileSync(new URL(u), 'utf8')) };
};

await import('../extension/src/background/index.js');

// ------------------------------------------------------------ hjälpare

const wait = ms => new Promise(r => setTimeout(r, ms));

const control = (cmd, extra = {}) => new Promise(resolve => {
  for (const l of messageListeners) l({ channel: 'flow/control', cmd, ...extra }, { id: 'flow-test' }, resolve);
});

/** Fokusera en flik. Speglar både `active`-flaggan och det bakgrunden lyssnar på. */
function focus(tab) {
  for (const t of openTabs) t.active = t === tab;
}

let reqId = 0;

/** En hel tur i en flik: strömmen öppnas, strömmen stänger, andrummet löper ut. */
async function turn(tab) {
  const details = { tabId: tab.id, requestId: `r${++reqId}`, url: COMPLETION[tab.id] };
  for (const l of web.start) l(details);
  await wait(120);
  for (const l of web.end) l(details);
  await wait(1500);           // GRACE_MS är 1200
}

/** Vad Flow gjorde med musiken sedan förra nollställningen. */
function since() {
  const out = commands.filter(c => c.cmd === 'duck' || c.cmd === 'restore').map(c => c.cmd);
  commands.length = 0;
  return out;
}

// ------------------------------------------------------------ 1: bakgrundsflik

focus(A);
await wait(50);
commands.length = 0;

await turn(B);
const bakgrund = since();
if (bakgrund.length) {
  problems.push(`en bakgrundsflik rörde musiken: ${bakgrund.join(', ')} (väntat: ingenting)`);
}

// ------------------------------------------------------------ 2: den man sitter i

await turn(A);
const egen = since();
if (egen.join() !== 'restore,duck') {
  problems.push(`den styrande fliken gav "${egen.join(', ') || 'ingenting'}", väntat "restore, duck"`);
}

// ------------------------------------------------------------ 3: låsningen håller

await control('pin-ai-tab', { tabId: B.id });

// A är fortfarande den man tittar på, och gör en hel tur. Låsningen ska vinna.
focus(A);
await wait(50);
commands.length = 0;
await turn(A);
const trotsLås = since();
if (trotsLås.length) {
  problems.push(`en olåst flik rörde musiken trots låsning: ${trotsLås.join(', ')}`);
}

// Den låsta fliken styr, fast den ligger i bakgrunden.
await turn(B);
const låst = since();
if (låst.join() !== 'restore,duck') {
  problems.push(`den låsta fliken gav "${låst.join(', ') || 'ingenting'}", väntat "restore, duck"`);
}

// ------------------------------------------------------------ 4: skick kringgår inte låset

for (const l of messageListeners) l({ channel: 'flow/ai-sent', reason: 'enter' }, { tab: A, id: 'flow-test' }, () => {});
await wait(300);
if (since().length) {
  problems.push('ett skick i en olåst flik kringgick låsningen');
}

// ------------------------------------------------------------ 5: stängd flik släpper låset

const före = await control('ai-tabs');
if (före.pinnedTabId !== B.id) problems.push(`låsningen syns inte i ai-tabs: ${JSON.stringify(före)}`);
if (före.tabs.length !== 2) problems.push(`ai-tabs listade ${före.tabs.length} flikar, väntat 2 (musikfliken ska inte med)`);

// `tabs.onRemoved` går inte via onMessage, så städningen anropas direkt — samma
// funktion som index.js kopplar till lyssnaren.
openTabs = openTabs.filter(t => t !== B);
const { forgetTab } = await import('../extension/src/background/ai-detector.js');
await forgetTab(B.id);

const efter = await control('ai-tabs');
if (efter.pinnedTabId !== null) {
  problems.push(`låsningen låg kvar på en stängd flik (${efter.pinnedTabId}) — musiken hade aldrig rörts igen`);
}

// Och styrningen fungerar igen.
focus(A);
await wait(50);
commands.length = 0;
await turn(A);
const efteråt = since();
if (efteråt.join() !== 'restore,duck') {
  problems.push(`efter att den låsta fliken stängts gav A "${efteråt.join(', ') || 'ingenting'}"`);
}

// ------------------------------------------------------------ utfall

if (problems.length) {
  for (const p of problems) console.error(`FEL: ${p}`);
  process.exit(1);
}

console.log('OK — bara den styrande fliken rör musiken, och låsningen håller');
process.exit(0);
