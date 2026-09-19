/**
 * A question card brings the music down, in both modes, on the chat and on Code.
 *
 * THE FAULT, reported 2026-09-19: when Claude asks a question with options, the music
 * does not go down — on the chat, on Code and on Cowork, under "when it's done" and "as
 * it arrives" alike. Measured the same day in a real session:
 *
 *   chat   the card is [data-testid="hub-ask-user-question-card"]. No answer text is
 *          written, and the stop button goes about 600 ms after the card. The chat had
 *          also stopped calling chat_conversations/…/completion, so claude's network
 *          signal matched nothing at all.
 *   Code   the card is .epitaxy-approval-card, and the stop button stands for as long
 *          as the card waits. No answer text either.
 *
 * So "as it arrives" had no answer to act on, and "when it's done" had no end of the
 * turn: on the chat because nothing ended it, on Code because the button never went.
 *
 * Two halves, each against the real file. The sensor runs in a vm over a stubbed page,
 * with the registry's own selectors. The worker runs with stubbed chrome.* and is driven
 * by the messages the sensor sends, in the order the measurement saw them.
 *
 *   node tools/verify-question-card.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const problems = [];
const url = p => new URL(p, import.meta.url);
const wait = ms => new Promise(r => setTimeout(r, ms));
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const registry = JSON.parse(readFileSync(url('../extension/src/registry/providers.json'), 'utf8'));
const entry = id => registry.ai.find(p => p.id === id);

// ============================================================ the registry

const CARDS = {
  claude: '[data-testid="hub-ask-user-question-card"]',
  'claude-code': '.epitaxy-approval-card',
};
for (const [id, selector] of Object.entries(CARDS)) {
  if (entry(id)?.dom?.waitingForYou !== selector) {
    problems.push(`${id}: dom.waitingForYou is ${entry(id)?.dom?.waitingForYou}, and the card measured on 2026-09-19 is ${selector}`);
  }
}
if (entry('claude')?.completion !== 'dom' || entry('claude')?.network?.length) {
  problems.push('claude is back on a network signal — the chat has had no completion request since 2026-09-19');
}
if (entry('claude')?.send?.confirmWithinMs !== 0) {
  problems.push('claude has an undo timer again — with no request to confirm a send, it ducks ten seconds after every one');
}

// ============================================================ the sensor

function bootSensor(provider, pathname, initial = {}) {
  const sent = [];
  const page = { stop: false, card: false, ...initial };
  const observerCbs = new Set();
  const location = { origin: 'https://claude.ai', pathname, href: `https://claude.ai${pathname}` };

  const context = {
    console: { log() {}, warn() {} },
    setTimeout,
    clearTimeout,
    setInterval: () => 0,
    clearInterval() {},
    location,
    document: {
      addEventListener() {},
      querySelector: sel => {
        if (sel === provider.dom.stopButton) return page.stop ? {} : null;
        if (sel === provider.dom.waitingForYou) return page.card ? {} : null;
        if (sel === provider.dom.input) return {};
        return null;
      },
      querySelectorAll: () => [],
      documentElement: {},
    },
    MutationObserver: class {
      constructor(cb) { this.cb = cb; observerCbs.add(cb); }
      observe() {}
      disconnect() { observerCbs.delete(this.cb); }
    },
    chrome: {
      runtime: {
        id: 'vibly-test',
        lastError: null,
        sendMessage(msg, cb) {
          if (msg?.channel === 'vibly/ai-config') { cb?.(provider); return; }
          sent.push(msg);
        },
        onMessage: { addListener() {} },
      },
    },
  };
  context.window = context;
  vm.createContext(context);
  vm.runInContext(readFileSync(url('../extension/src/content/ai-sensor.js'), 'utf8'), context);

  const settle = async () => {
    for (let i = 0; i < 12; i++) { for (const cb of [...observerCbs]) cb([], null); await wait(100); }
  };
  const channels = () => sent.map(m => m.channel.replace('vibly/ai-', '') + (m.reason ? `:${m.reason}` : ''));
  return { page, location, sent, settle, channels };
}

// ---- the chat: the button goes 600 ms after the card, and comes back with the answer

{
  const s = bootSensor(entry('claude'), '/chat/x');
  s.page.stop = true; await s.settle();
  s.page.card = true; await s.settle();
  s.page.stop = false; await s.settle();
  const asked = s.channels().join(' ');
  if (asked !== 'generating waiting idle') {
    problems.push(`chat: the card should read as generating, waiting, idle — got "${asked}"`);
  }

  s.sent.length = 0;
  s.page.card = false; s.page.stop = true; await s.settle();
  const answered = s.channels().join(' ');
  if (answered !== 'sent:question answered generating') {
    problems.push(`chat: answering the card should be a send and the turn resuming — got "${answered}"`);
  }
}

// ---- Code: the button stands through the whole question

{
  const s = bootSensor(entry('claude-code'), '/code/session_x');
  s.page.stop = true; await s.settle();
  s.page.card = true; await s.settle();
  if (s.channels().join(' ') !== 'generating waiting') {
    problems.push(`Code: the card should read as waiting while the stop button stands — got "${s.channels().join(' ')}"`);
  }

  s.sent.length = 0;
  s.page.card = false; await s.settle();
  // The stop button never went, so its watcher will not say the turn resumed — the card
  // watcher has to, or the end of the turn after the answer finds no turn to end.
  if (s.channels().join(' ') !== 'sent:question answered generating') {
    problems.push(`Code: answering should be a send and the turn resuming — got "${s.channels().join(' ')}"`);
  }
}

// ---- what must NOT happen

{
  // A conversation opened again with a question still unanswered: the card is there
  // before the sensor is.
  const fresh = bootSensor(entry('claude'), '/chat/x', { card: true });
  await fresh.settle();
  if (fresh.sent.some(m => m.channel === 'vibly/ai-waiting')) {
    problems.push('a card already on the page when the sensor started was announced — an old question ducked');
  }

  // The tab moving to another conversation takes the card with it. That is not an answer.
  const moved = bootSensor(entry('claude'), '/chat/x');
  await moved.settle();
  moved.page.card = true; await moved.settle();
  moved.sent.length = 0;
  moved.location.pathname = '/chat/y';
  moved.page.card = false; await moved.settle();
  if (moved.sent.some(m => m.channel === 'vibly/ai-sent')) {
    problems.push('a card that left with its conversation was read as answered — the music came back for nothing');
  }
}

// ============================================================ the worker

const AI = { id: 11, url: 'https://claude.ai/chat/x', active: true, audible: false };
const CODE = { id: 12, url: 'https://claude.ai/code/session_x', active: false, audible: false };
const MUSIC = { id: 21, url: 'https://open.spotify.com/x', active: false, audible: true };
const openTabs = [AI, CODE, MUSIC];
const commands = [];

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

globalThis.chrome = new Proxy({
  storage: ns('storage', { local: area(local), session: area(session) }),
  runtime: ns('runtime', {
    id: 'vibly-test',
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
    onBeforeRequest: { addListener() {} },
    onResponseStarted: { addListener() {} },
    onCompleted: { addListener() {} },
    onErrorOccurred: { addListener() {} },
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
      if (!tab) throw new Error('no such tab');
      return tab;
    },
    sendMessage: async (tabId, msg) => {
      if (msg?.channel === 'vibly/music-cmd') commands.push({ tabId, cmd: msg.cmd });
      return { ok: true, affected: 1 };
    },
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  if (!String(u).startsWith('file:')) throw new Error('network disabled in the test');
  return { ok: true, json: async () => JSON.parse(readFileSync(new URL(u), 'utf8')) };
};

await import('../extension/src/background/index.js');

const control = (cmd, extra = {}) => new Promise(resolve => {
  for (const l of messageListeners) l({ channel: 'vibly/control', cmd, ...extra }, { id: 'vibly-test', url: chrome.runtime.getURL('src/ui/popup.html') }, resolve);
});
/** One message from the sensor in `tab`, and time for the worker to act on it. */
async function from(tab, channel, extra = {}) {
  for (const l of messageListeners) l({ channel, origin: 'https://claude.ai', ...extra }, { id: 'vibly-test', tab }, () => {});
  await wait(320);                                   // past the 250 ms debounce
}
const shape = () => commands.filter(c => c.cmd === 'duck' || c.cmd === 'restore')
  .map(c => c.cmd).join(' → ') || '(nothing)';

await wait(120);

for (const duckAt of ['on-response-end', 'on-response-start']) {
  await control('settings', { patch: { enabled: true, duckAt } });
  await wait(60);

  // ---- the chat, in the order measured: send, button, card, button gone
  commands.length = 0;
  AI.active = true; CODE.active = false;
  // Two AI tabs open locks control to one of them, which is the picker's job; the test
  // picks the tab it is driving, as the person would.
  await control('pin-ai-tab', { tabId: AI.id });
  await from(AI, 'vibly/ai-sent', { reason: 'enter' });
  await from(AI, 'vibly/ai-generating', { signal: 'dom-stopbutton' });
  await from(AI, 'vibly/ai-waiting');
  await from(AI, 'vibly/ai-idle', { signal: 'dom-stopbutton' });

  if (shape() !== 'restore → duck') {
    problems.push(`${duckAt}, chat: a question should bring the music down once — got ${shape()}`);
  }

  // Answering it: a send, the turn running again, and an answer at the end of it.
  commands.length = 0;
  await from(AI, 'vibly/ai-sent', { reason: 'question answered' });
  await from(AI, 'vibly/ai-generating', { signal: 'dom-stopbutton' });
  await from(AI, 'vibly/ai-writing');
  await from(AI, 'vibly/ai-idle', { signal: 'dom-stopbutton' });

  if (shape() !== 'restore → duck') {
    problems.push(`${duckAt}, chat: answering the card should bring the music back and the answer after it take it down — got ${shape()}`);
  }

  // ---- Code: the button stands through the question
  commands.length = 0;
  AI.active = false; CODE.active = true;
  await control('pin-ai-tab', { tabId: CODE.id });
  await from(CODE, 'vibly/ai-sent', { reason: 'enter' });
  await from(CODE, 'vibly/ai-generating', { signal: 'dom-stopbutton' });
  await from(CODE, 'vibly/ai-waiting');

  if (shape() !== 'restore → duck') {
    problems.push(`${duckAt}, Code: a question should bring the music down while the stop button stands — got ${shape()}`);
  }

  commands.length = 0;
  await from(CODE, 'vibly/ai-sent', { reason: 'question answered' });
  await from(CODE, 'vibly/ai-generating', { signal: 'dom-stopbutton' });
  await from(CODE, 'vibly/ai-writing');
  await from(CODE, 'vibly/ai-idle', { signal: 'dom-stopbutton' });

  if (shape() !== 'restore → duck') {
    problems.push(`${duckAt}, Code: after the answer to the question the turn should end with the music down — got ${shape()}`);
  }

  // ---- a card nobody's turn put there
  await control('pin-ai-tab', { tabId: AI.id });
  commands.length = 0;
  await from(AI, 'vibly/ai-waiting');
  if (shape() !== '(nothing)') {
    problems.push(`${duckAt}: a card with no turn running moved the music — got ${shape()}`);
  }
}

// ============================================================ outcome

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — a question card brings the music down in both modes, and answering it brings it back');
process.exit(0);
