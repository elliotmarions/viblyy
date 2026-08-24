/**
 * Checks that only KNOWN AI TABS may control the music.
 *
 * The background: `ai-sensor.js` is registered on every origin Flow has host
 * permission to — including the music sites in the manifest and every origin the user
 * allowed themselves. By its own comment the sensor is meant to be "passive" on an
 * unknown site. It wasn't: the Enter branch falls back to "any editable field" when
 * the registry's selector doesn't hit, and that fallback applied even when there was
 * no provider at all. Nor did the service worker check — `flow/ai-sent` and
 * `flow/ai-stopped` were accepted from any tab whatsoever.
 *
 * The consequence was audible: an Enter in a notes field on an allowed site read as a
 * send, the music came back, and ten seconds later the undo ducked music no AI turn
 * had touched. A click on a button labelled "Cancel" ducked
 * immediately, with no grace period.
 *
 * The test runs the real files: the sensor in a vm context with a stubbed DOM, and
 * the service worker against a stubbed chrome.*.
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
 * Runs ai-sensor.js against a minimal DOM and returns what it sent.
 *
 * `config` is the answer to `flow/ai-config` — null means "no known AI service here",
 * which is exactly what the service worker answers for a music site or a custom origin.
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
      // The registry's composer field, if the site still has it. That is precisely
      // the question deciding whether the Enter fallback may fire.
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

// An ordinary text field on a site that is not an AI service. This is
// the "scratch tab": you type a line and press Enter.
const enterInTextarea = listeners => listeners.get('keydown')?.({
  key: 'Enter',
  shiftKey: false,
  isComposing: false,
  target: { tagName: 'TEXTAREA', isContentEditable: false, closest: () => null },
});

// A button labelled "Cancel" — found in every other dialog on any site whatsoever.
const clickCancel = listeners => listeners.get('click')?.({
  target: {
    closest: () => ({
      getAttribute: name => (name === 'aria-label' ? 'Avbryt' : null),
      type: 'button',
    }),
  },
});

const unknownSite = runSensor(null, { origin: 'https://example.com', act: enterInTextarea });
if (unknownSite.some(m => m.channel === 'flow/ai-sent')) {
  problems.push('the sensor reported a send from a site without a provider (Enter in a textarea)');
}

const unknownAbort = runSensor(null, { origin: 'https://example.com', act: clickCancel });
if (unknownAbort.some(m => m.channel === 'flow/ai-stopped')) {
  problems.push('the sensor reported an abort from a site without a provider (click on "Cancel")');
}

const CLAUDE = { id: 'claude', completion: 'network', dom: { input: 'div[data-testid="chat-input"]' } };

// The counter-test: on a known AI service the fallback must remain. It exists because
// a site can change its markup so the registry's selector misses, and the sensor should
// then work worse but not stop working. The field is therefore absent from the page here.
const stalSelektor = runSensor(CLAUDE, { origin: 'https://claude.ai', act: enterInTextarea });
if (!stalSelektor.some(m => m.channel === 'flow/ai-sent')) {
  problems.push('the sensor stopped reporting sends when the registry selector missed — the fallback was lost');
}

// The scratch tab in its narrower form: the same AI site, but Enter in ANOTHER field
// while the composer field is still on the page. The selector is therefore current, and
// then this is no fallback — it is renaming a chat or writing in a note.
const otherField = runSensor(CLAUDE, {
  origin: 'https://claude.ai',
  act: enterInTextarea,
  composerOnPage: true,
});
if (otherField.some(m => m.channel === 'flow/ai-sent')) {
  problems.push('Enter in another field on the AI site counted as a send although the composer was still there');
}

// And the real send must of course still get through.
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
  problems.push('a real Enter in the composer field was no longer reported');
}

// ============================================================ part 2: the service worker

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

// Two tabs. The music plays in one; in the other the user is typing.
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
  if (!path) throw new Error('network disabled in the test');
  return { ok: true, json: async () => JSON.parse(readFileSync(path, 'utf8')) };
};

await import('../extension/src/background/index.js');

const deliver = (msg, tab) => {
  for (const l of messageListeners) {
    try { l(msg, { tab, id: 'flow-test' }, () => {}); } catch (e) { console.error(e); }
  }
};

const wait = ms => new Promise(r => setTimeout(r, ms));

// The worker sweeps for stranded ducks at every load — see `recoverAfterReload`. The
// sweep has nothing to do with the sensor, but sends `restore` through the same path
// and lands in the same list. It also arrives asynchronously, so clearing the list
// before the measurement isn't enough: the sweep has to be out first.
//
await wait(500);

// An Enter in the scratch tab. No AI turn is running, no request will go out.
commands.length = 0;
deliver({ channel: 'flow/ai-sent', reason: 'enter' }, SCRATCH_TAB);
await wait(500);
const restores = commands.filter(c => c.cmd === 'restore');
if (restores.length) {
  problems.push(`an Enter in a non-AI tab brought the music back (${restores.length} restore)`);
}

// The undo in noteUserSent: ten seconds later the music is ducked.
await wait(10_500);
const ducks = commands.filter(c => c.cmd === 'duck');
if (ducks.length) {
  problems.push(`an Enter in a non-AI tab ducked the music after ~10 s (${ducks.length} duck)`);
}

// A click on "Cancel" in the same tab: ducking immediately, with no grace period.
commands.length = 0;
deliver({ channel: 'flow/ai-stopped' }, SCRATCH_TAB);
await wait(500);
if (commands.some(c => c.cmd === 'duck')) {
  problems.push('a click on "Cancel" in a non-AI tab ducked the music immediately');
}

// ============================================================ utfall

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — only known AI tabs control the music');
process.exit(0);
