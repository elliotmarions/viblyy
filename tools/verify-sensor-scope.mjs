/**
 * Kontrollerar att bara KÄNDA AI-FLIKAR får styra musiken.
 *
 * Bakgrunden: `ai-sensor.js` registreras på varje origin Flow har host permission
 * till — alltså även musiksajterna i manifestet och varje origin användaren själv
 * släppt in. Sensorn ska enligt sin egen kommentar vara "passiv" på en okänd sajt.
 * Den var det inte: Enter-grenen faller tillbaka på "vilket redigerbart fält som
 * helst" när registrets selektor inte träffar, och den fallbacken gällde även när
 * det inte fanns någon provider alls. Service workern kontrollerade inte heller
 * saken — `flow/ai-sent` och `flow/ai-stopped` togs emot från vilken flik som helst.
 *
 * Följden var hörbar: ett Enter i ett anteckningsfält på en insläppt sajt läste som
 * ett skick, musiken kom tillbaka, och tio sekunder senare dämpade ångerknappen
 * musik som ingen AI-tur hade rört. Ett klick på en knapp märkt "Avbryt" dämpade
 * direkt, utan andrum.
 *
 * Testet kör de riktiga filerna: sensorn i en vm-kontext med ett stubbat DOM, och
 * service workern mot ett stubbat chrome.*.
 *
 *   node tools/verify-sensor-scope.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const problems = [];
const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));

// ============================================================ del 1: sensorn

/**
 * Kör ai-sensor.js mot ett minimalt DOM och returnerar vad den skickade.
 *
 * `config` är svaret på `flow/ai-config` — null betyder "ingen känd AI-tjänst här",
 * vilket är exakt vad service workern svarar för en musiksajt eller en egen origin.
 */
function runSensor(configResponse, { origin, act, composerOnPage = false }) {
  const listeners = new Map();
  const sent = [];

  const context = {
    console: { log() {}, warn() {} },
    setTimeout,
    clearTimeout,
    location: { origin, pathname: '/', href: `${origin}/` },
    document: {
      addEventListener: (type, fn) => listeners.set(type, fn),
      // Registrets kompositionsfält, om sajten fortfarande har det. Det är just
      // den frågan som avgör om Enter-fallbacken får slå till.
      querySelector: sel => (composerOnPage && sel === configResponse?.dom?.input ? {} : null),
      documentElement: {},
    },
    MutationObserver: class { observe() {} disconnect() {} },
    chrome: {
      runtime: {
        lastError: null,
        sendMessage(msg, cb) {
          if (msg?.channel === 'flow/ai-config') { cb?.(configResponse); return; }
          sent.push(msg);
        },
        onMessage: { addListener() {} },
      },
    },
  };
  context.window = context;
  vm.createContext(context);
  vm.runInContext(readFileSync(url('../extension/src/content/ai-sensor.js'), 'utf8'), context);

  act(listeners);
  return sent;
}

// Ett vanligt textfält på en sajt som inte är någon AI-tjänst. Det här är
// "kladdfliken": man skriver en rad och trycker Enter.
const enterInTextarea = listeners => listeners.get('keydown')?.({
  key: 'Enter',
  shiftKey: false,
  isComposing: false,
  target: { tagName: 'TEXTAREA', isContentEditable: false, closest: () => null },
});

// En knapp märkt "Avbryt" — finns i var och varannan dialog på vilken sajt som helst.
const clickCancel = listeners => listeners.get('click')?.({
  target: {
    closest: () => ({
      getAttribute: name => (name === 'aria-label' ? 'Avbryt' : null),
      type: 'button',
    }),
  },
});

const okänd = runSensor(null, { origin: 'https://example.com', act: enterInTextarea });
if (okänd.some(m => m.channel === 'flow/ai-sent')) {
  problems.push('sensorn rapporterade skick från en sajt utan provider (Enter i textarea)');
}

const okändAvbryt = runSensor(null, { origin: 'https://example.com', act: clickCancel });
if (okändAvbryt.some(m => m.channel === 'flow/ai-stopped')) {
  problems.push('sensorn rapporterade avbrott från en sajt utan provider (klick på "Avbryt")');
}

const CLAUDE = { id: 'claude', completion: 'network', dom: { input: 'div[data-testid="chat-input"]' } };

// Motprovet: på en känd AI-tjänst måste fallbacken finnas kvar. Den finns för att
// en sajt kan ändra sin markup så att registrets selektor missar, och sensorn ska
// då fungera sämre men inte sluta fungera. Fältet saknas alltså på sidan här.
const stalSelektor = runSensor(CLAUDE, { origin: 'https://claude.ai', act: enterInTextarea });
if (!stalSelektor.some(m => m.channel === 'flow/ai-sent')) {
  problems.push('sensorn slutade rapportera skick när registrets selektor missade — fallbacken gick förlorad');
}

// Kladdfliken i sin trängre form: samma AI-sajt, men Enter i ett ANNAT fält medan
// kompositionsfältet finns kvar på sidan. Selektorn är alltså färsk, och då är det
// här ingen fallback — det är att döpa om en chatt eller skriva i en anteckning.
const annatFält = runSensor(CLAUDE, {
  origin: 'https://claude.ai',
  act: enterInTextarea,
  composerOnPage: true,
});
if (annatFält.some(m => m.channel === 'flow/ai-sent')) {
  problems.push('Enter i ett annat fält på AI-sajten räknades som skick fast skrivfältet fanns kvar');
}

// Och det riktiga skicket måste förstås fortfarande gå fram.
const riktigtSkick = runSensor(CLAUDE, {
  origin: 'https://claude.ai',
  composerOnPage: true,
  act: listeners => listeners.get('keydown')?.({
    key: 'Enter',
    shiftKey: false,
    isComposing: false,
    target: { tagName: 'DIV', isContentEditable: true, closest: sel => (sel === CLAUDE.dom.input ? {} : null) },
  }),
});
if (!riktigtSkick.some(m => m.channel === 'flow/ai-sent')) {
  problems.push('ett riktigt Enter i kompositionsfältet rapporterades inte längre');
}

// ============================================================ del 2: service workern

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

// Två flikar. Musiken spelar i den ena; i den andra skriver användaren.
const MUSIC_TAB = { id: 1, url: 'https://open.spotify.com/', audible: true, active: false };
const SCRATCH_TAB = { id: 2, url: 'https://www.youtube.com/', audible: false, active: true };

const commands = [];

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
  tabs: ns('tabs', {
    query: async q => (q?.audible ? [MUSIC_TAB] : [MUSIC_TAB, SCRATCH_TAB]),
    get: async id => [MUSIC_TAB, SCRATCH_TAB].find(t => t.id === id),
    sendMessage: async (tabId, msg) => {
      if (msg?.channel === 'flow/music-cmd') commands.push({ tabId, cmd: msg.cmd });
      return { ok: true, affected: 1 };
    },
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  const path = u.startsWith('file:') ? new URL(u) : null;
  if (!path) throw new Error('nätverk avstängt i testet');
  return { ok: true, json: async () => JSON.parse(readFileSync(path, 'utf8')) };
};

await import('../extension/src/background/index.js');

const deliver = (msg, tab) => {
  for (const l of messageListeners) {
    try { l(msg, { tab, id: 'flow-test' }, () => {}); } catch (e) { console.error(e); }
  }
};

const wait = ms => new Promise(r => setTimeout(r, ms));

// Workern sveper efter strandade dämpningar vid varje laddning — se
// `recoverAfterReload`. Svepet har ingenting med sensorn att göra, men skickar
// `restore` genom samma väg och landar i samma lista. Det kommer dessutom
// asynkront, så det räcker inte att nollställa listan före mätningen: svepet måste
// vara ute först.
await wait(500);

// Ett Enter i kladdfliken. Ingen AI-tur pågår, ingen request kommer att gå ut.
commands.length = 0;
deliver({ channel: 'flow/ai-sent', reason: 'enter' }, SCRATCH_TAB);
await wait(500);
const restores = commands.filter(c => c.cmd === 'restore');
if (restores.length) {
  problems.push(`ett Enter i en icke-AI-flik tog tillbaka musiken (${restores.length} restore)`);
}

// Ångerknappen i noteUserSent: tio sekunder senare dämpas musiken.
await wait(10_500);
const duckar = commands.filter(c => c.cmd === 'duck');
if (duckar.length) {
  problems.push(`ett Enter i en icke-AI-flik dämpade musiken efter ~10 s (${duckar.length} duck)`);
}

// Ett klick på "Avbryt" i samma flik: dämpning direkt, utan andrum.
commands.length = 0;
deliver({ channel: 'flow/ai-stopped' }, SCRATCH_TAB);
await wait(500);
if (commands.some(c => c.cmd === 'duck')) {
  problems.push('ett klick på "Avbryt" i en icke-AI-flik dämpade musiken direkt');
}

// ============================================================ utfall

if (problems.length) {
  for (const p of problems) console.error(`FEL: ${p}`);
  process.exit(1);
}

console.log('OK — bara kända AI-flikar styr musiken');
process.exit(0);
