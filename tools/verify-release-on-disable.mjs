/**
 * Kör den riktiga service workern mot ett stubbat chrome.* och kontrollerar att en
 * pågående dämpning släpps när Flow slås av.
 *
 * Varför det behöver en egen kontroll: `restore()` börjar med `if (!s.enabled) return []`,
 * och ingenting lyssnar på att inställningen ändras — `case 'settings'` sparade bara
 * värdet. Slog man av Flow medan musiken stod på dämpningsnivån blev den kvar där:
 * Flow fick inte längre röra den, och svepet som hade räddat den körs bara vid
 * laddning. Vägen tillbaka var att slå på Flow igen och skicka ett meddelande, eller
 * att skruva upp volymen för hand.
 *
 * Felet syns inte i något gränssnitt. Popupen rapporterar avstängt, statusen är
 * riktig, och allt ser lyckat ut — musiken är bara fortfarande nere.
 *
 * Provet mäter tre saker, och den tredje är den som gör de två första meningsfulla:
 * att flanken läses och inte sluttillståndet. En rättelse som släpper vid varje
 * sparande hade varit grön på 1 och 2 och fel i praktiken.
 *
 *   node tools/verify-release-on-disable.mjs
 */

import { readFileSync } from 'node:fs';

const manifest = JSON.parse(
  readFileSync(new URL('../extension/manifest.json', import.meta.url), 'utf8'));

const SESSION_KEY = 'flow/session';
const DUCKED_TAB = 7;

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

/*
  Kortkommandots lyssnare måste fångas uttryckligen: autoStub sväljer addListener
  för allt utom runtime.onMessage, och `toggle-enabled` är den andra av de två
  vägar som stänger av Flow. Utan den här listan mäter provet bara halva felet.
*/
const commandListeners = [];

/** Samma platta stubb som i verify-settings-persistence.mjs. */
function autoStub(name) {
  const fn = () => undefined;
  return new Proxy(fn, {
    get(_t, prop) {
      if (prop === 'then') return undefined;
      if (prop === 'addListener') {
        return name === 'runtime.onMessage' ? l => messageListeners.push(l) : () => {};
      }
      return autoStub(`${name}.${String(prop)}`);
    },
    apply() { return autoStub(`${name}()`); },
  });
}

const ns = (name, obj) => new Proxy(obj, {
  get: (t, prop) => (prop in t ? t[prop] : autoStub(`${name}.${String(prop)}`)),
});

/**
 * Varje kommando som går ut till en flik bokförs. Det är det provet läser: vad
 * workern faktiskt bad tappen om, inte vad den svarade popupen.
 */
const sent = [];

const TAB = { id: DUCKED_TAB, url: 'https://open.spotify.com/', audible: false, muted: false };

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
    getAll: async () => ({ origins: ['https://open.spotify.com/*'], permissions: [] }),
    contains: async () => true,
  }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    executeScript: async () => [{ result: true }],
  }),
  commands: ns('commands', {
    onCommand: { addListener: l => commandListeners.push(l) },
  }),
  tabs: ns('tabs', {
    // Dämpad till 15 % räknas fortfarande som audible, men fliken hittas via
    // `duckedTabs` och inte via sökningen — därför tom lista här. Det är just den
    // vägen som `alsoTabs` finns för, och som fällan gjorde oanvändbar.
    query: async () => [],
    get: async id => (id === DUCKED_TAB ? TAB : (() => { throw new Error('ingen flik'); })()),
    sendMessage: async (tabId, payload) => {
      sent.push({ tabId, ...payload });
      return { ok: true, affected: 1 };
    },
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

/** Ställer upp läget: Flow på, en flik bokförd som dämpad. */
async function armDuck() {
  sent.length = 0;
  local.set('flow/settings', { enabled: true, mode: 'duck', duckVolume: 0.15 });
  session.set(SESSION_KEY, { duckedTabs: [DUCKED_TAB], pausedTabs: [] });
}

const problems = [];
const held = () => (session.get(SESSION_KEY) ?? {}).duckedTabs ?? [];

// ---------------------------------------------------------------- 1. popupens väg
{
  await armDuck();
  await send({ channel: 'flow/control', cmd: 'settings', patch: { enabled: false } });

  const restore = sent.find(m => m.cmd === 'restore' && m.tabId === DUCKED_TAB);
  if (!restore) {
    problems.push('att slå av Flow från popupen skickade ingen restore till den dämpade fliken');
  } else if (restore.mode !== 'respect-manual') {
    problems.push(`restore gick med mode="${restore.mode}" — avstängningen ska aldrig ` +
                  'ta tillbaka musik användaren pausat själv');
  }

  if (!sent.some(m => m.cmd === 'resume' && m.tabId === DUCKED_TAB)) {
    problems.push('ingen resume följde med — en dämpning som slutat som en paus blir kvar');
  }
  if (held().length) {
    problems.push(`duckedTabs låg kvar som ${JSON.stringify(held())} efter avstängningen`);
  }
}

// ---------------------------------------------------------------- 2. kortkommandots väg
//
// Den andra vägen till av. En dämpning som blir kvar låter likadant oavsett vilken
// väg som togs dit, så båda måste släppa.
{
  await armDuck();

  if (!commandListeners.length) {
    problems.push('ingen onCommand-lyssnare registrerades — kortkommandot mäts inte');
  } else {
    for (const l of commandListeners) await l('toggle-enabled');
    if (!sent.some(m => m.cmd === 'restore' && m.tabId === DUCKED_TAB)) {
      problems.push('Alt+Shift+F stängde av Flow utan att släppa dämpningen');
    }
    if (held().length) {
      problems.push('duckedTabs låg kvar efter avstängning via kortkommandot');
    }
  }
}

// ---------------------------------------------------------------- 3. flanken, inte tillståndet
//
// Det här provet är skälet till att de två ovan betyder något. En rättelse som
// släpper vid varje sparande — eller varje gång `enabled` råkar vara falskt — hade
// varit grön på 1 och 2 och ändå fel: den hade tagit tillbaka musiken mitt i en
// dämpning så fort användaren rörde reglaget.
{
  // a) ett sparande som inte rör `enabled` får inte röra musiken
  await armDuck();
  await send({ channel: 'flow/control', cmd: 'settings', patch: { duckVolume: 0.3 } });
  if (sent.some(m => m.cmd === 'restore' || m.cmd === 'resume')) {
    problems.push('en patch som inte rörde enabled släppte ändå dämpningen');
  }
  if (!held().length) problems.push('duckedTabs rensades av en orelaterad patch');

  // b) av → på ska inte heller släppa: det är påslaget, inte avstängningen
  sent.length = 0;
  local.set('flow/settings', { enabled: false, mode: 'duck', duckVolume: 0.15 });
  await send({ channel: 'flow/control', cmd: 'settings', patch: { enabled: true } });
  if (sent.some(m => m.cmd === 'restore' || m.cmd === 'resume')) {
    problems.push('att slå PÅ Flow körde släppvägen');
  }

  // c) av → av ska vara en tom handling, OCH något måste ligga bokfört medan den
  //    mätningen görs. Utan den bokföringen hade provet blivit grönt av att det inte
  //    fanns något att släppa i stället för av att flanken lästes — samma sorts
  //    falska gröna som ett prov utan worker.
  sent.length = 0;
  local.set('flow/settings', { enabled: false, mode: 'duck', duckVolume: 0.15 });
  session.set(SESSION_KEY, { duckedTabs: [DUCKED_TAB], pausedTabs: [] });

  await send({ channel: 'flow/control', cmd: 'settings', patch: { enabled: false } });
  if (sent.some(m => m.cmd === 'restore' || m.cmd === 'resume')) {
    problems.push('ett sparande med enabled:false på en redan avstängd Flow släppte ändå — ' +
                  'villkoret läser sluttillståndet och inte flanken');
  }
  if (!held().length) problems.push('duckedTabs rensades trots att ingen flank passerades');
}

if (problems.length) {
  for (const p of problems) console.error(`FEL: ${p}`);
  process.exit(1);
}

console.log('OK — en dämpning släpps när Flow slås av, och bara då');
console.log(`     popupens väg och Alt+Shift+F skickar båda restore+resume med respect-manual`);
console.log(`     en orelaterad patch, ett påslag och ett andra av rör inte musiken`);
