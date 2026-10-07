/**
 * Viblyy — a second duck must not forget the tabs the first one took.
 *
 * `duck()` records the tabs it paused or turned down, because that record is the only way
 * back to them: a paused tab makes no sound, so `tabs.query({ audible: true })` never finds
 * it again (index.js, `withPausedTabs`). It wrote the record as a replacement — the tabs
 * THIS duck affected — and a duck that arrives while the music is already down affects
 * none: the tap skips an element it holds, and a paused element is not playing. So the
 * second duck wrote an empty list over the first one's, and the next send had no tab to
 * resume. The music stayed paused until someone pressed play.
 *
 * Found reading the code, 2026-10-07, and reproduced before the fix. One way there in
 * ordinary use: Pause, "As it arrives", and the stop button pressed while the answer is
 * being written — the answer paused the music, and the stop is carried out as a duck too
 * (index.js, `onIdle`, the abort exception).
 *
 * Turn-down mode wrote over its list the same way and got away with it, because a tab at
 * 15 % is still audible and `restore` finds it by that. Both are measured here, since it is
 * one write.
 *
 * The music tab below answers as the tap does: `pause` affects one element while it plays
 * and none once it is paused, `duck` one while it is up and none while it is held.
 *
 *   node tools/verify-second-duck-keeps-the-pause.mjs
 */

import { readFileSync } from 'node:fs';

const manifest = JSON.parse(
  readFileSync(new URL('../extension/manifest.json', import.meta.url), 'utf8'));

const SESSION_KEY = 'vibly/session';
const MUSIC_TAB = 7;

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
    async set(items) { for (const [k, v] of Object.entries(items)) store.set(k, structuredClone(v)); },
    async remove(key) { for (const k of [].concat(key)) store.delete(k); },
    onChanged: { addListener() {} },
  };
}

const messageListeners = [];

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

// The one music tab, as the tap keeps it.
const tab = { playing: true, held: false, soundsAnyway: false };
const TAB = { id: MUSIC_TAB, url: 'https://open.spotify.com/', muted: false };
const sent = [];

function answer(cmd) {
  switch (cmd) {
    case 'pause': { const n = tab.playing ? 1 : 0; tab.playing = false; return n; }
    case 'resume': { const n = tab.playing ? 0 : 1; tab.playing = true; return n; }
    case 'duck': { const n = tab.playing && !tab.held ? 1 : 0; if (n) tab.held = true; return n; }
    case 'restore': { const n = tab.held ? 1 : 0; tab.held = false; return n; }
    default: return 0;
  }
}

globalThis.chrome = new Proxy({
  storage: ns('storage', { local: area(local), session: area(session) }),
  runtime: ns('runtime', {
    id: 'vibly-test',
    getURL: p => `chrome-extension://vibly-test/${p}`,
    getManifest: () => manifest,
    onMessage: { addListener: l => messageListeners.push(l) },
    lastError: null,
  }),
  permissions: ns('permissions', {
    getAll: async () => ({ origins: ['https://open.spotify.com/*'], permissions: [] }),
    // Host permissions only: Viblyy Desktop is not linked in this test.
    contains: async query => !query?.permissions?.length,
  }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    executeScript: async () => [{ result: true }],
  }),
  tabs: ns('tabs', {
    // A paused tab is not audible. That is the whole of why the record matters.
    query: async q => (q?.audible ? (tab.playing || tab.soundsAnyway ? [TAB] : []) : [TAB]),
    get: async id => (id === MUSIC_TAB ? TAB : (() => { throw new Error('no such tab'); })()),
    sendMessage: async (tabId, payload) => {
      sent.push({ tabId, cmd: payload.cmd });
      return { ok: true, affected: answer(payload.cmd) };
    },
  }),
}, {
  get(target, prop) {
    if (prop in target) return target[prop];
    return autoStub(String(prop));
  },
});

globalThis.fetch = async () => { throw new Error('network disabled in the test'); };

const log = console.log;
console.log = () => {};
await import('../extension/src/background/index.js');

if (!messageListeners.length) {
  console.error('FAIL: no onMessage listener was registered — the test measures nothing');
  process.exit(1);
}

const send = msg => new Promise((resolve, reject) => {
  const timer = setTimeout(() => reject(new Error(`no answer to ${msg.cmd}`)), 5000);
  const done = value => { clearTimeout(timer); resolve(value); };
  for (const l of messageListeners) {
    try { l(msg, { id: 'vibly-test', url: chrome.runtime.getURL('src/ui/popup.html') }, done); }
    catch (e) { console.error('listener threw:', e); }
  }
});

const control = cmd => send({ channel: 'vibly/control', cmd });
const state = () => session.get(SESSION_KEY) ?? {};

// The worker sweeps every tab once when it starts (index.js, `recoverAfterReload`), with a
// `restore` and a `resume`. It has to be over before anything is measured, or its `resume`
// lands in the middle of the test and plays the tab the test just paused.
await new Promise(r => setTimeout(r, 300));

function arrange(mode) {
  sent.length = 0;
  tab.playing = true;
  tab.held = false;
  tab.soundsAnyway = false;
  local.set('vibly/settings', { enabled: true, mode, duckVolume: 0.15 });
  session.set(SESSION_KEY, { duckedTabs: [], pausedTabs: [] });
}

const problems = [];

// ------------------------------------------------------------ pause mode
{
  arrange('pause');

  await control('duck');
  if (tab.playing) problems.push('pause mode: the first duck did not pause the tab — the test measures nothing');
  if (!(state().pausedTabs ?? []).includes(MUSIC_TAB)) {
    problems.push('pause mode: the first duck did not record the tab it paused');
  }

  await control('duck');
  if (!(state().pausedTabs ?? []).includes(MUSIC_TAB)) {
    problems.push(`pause mode: a second duck left pausedTabs as ${JSON.stringify(state().pausedTabs)} — ` +
                  'the tab the first one paused is forgotten');
  }

  sent.length = 0;
  await control('restore');
  if (!sent.some(m => m.cmd === 'resume' && m.tabId === MUSIC_TAB)) {
    problems.push('pause mode: the send after two ducks sent no resume to the paused tab');
  }
  if (!tab.playing) problems.push('pause mode: the music is still paused after the send');
  if ((state().pausedTabs ?? []).length) {
    problems.push(`pause mode: pausedTabs was still ${JSON.stringify(state().pausedTabs)} after the send`);
  }
}

// ------------------------------------------------------------ turn-down mode
{
  arrange('duck');

  await control('duck');
  if (!tab.held) problems.push('turn-down mode: the first duck did not reach the tab — the test measures nothing');

  await control('duck');
  if (!(state().duckedTabs ?? []).includes(MUSIC_TAB)) {
    problems.push(`turn-down mode: a second duck left duckedTabs as ${JSON.stringify(state().duckedTabs)}`);
  }

  await control('restore');
  if (tab.held) problems.push('turn-down mode: the music is still down after the send');
  if ((state().duckedTabs ?? []).length) {
    problems.push(`turn-down mode: duckedTabs was still ${JSON.stringify(state().duckedTabs)} after the send`);
  }
}

// ------------------------------------------------------------ a duck that finds nothing
// The control: the record is the tabs Viblyy holds, not every tab it asked. Chrome calls
// this tab audible — something on it makes a sound — and the tap finds nothing of its own
// to pause there.
{
  arrange('pause');
  tab.playing = false;
  tab.soundsAnyway = true;

  await control('duck');
  if (!sent.some(m => m.cmd === 'pause' && m.tabId === MUSIC_TAB)) {
    problems.push('the tab that paused nothing was never asked — the control measures nothing');
  }
  if ((state().pausedTabs ?? []).length) {
    problems.push(`a duck that paused nothing recorded ${JSON.stringify(state().pausedTabs)} — ` +
                  'a tab that was already stopped is not ours to start');
  }
}

console.log = log;

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — a second duck keeps the tabs the first one took');
console.log('     pause mode resumes the tab after two ducks; turn-down mode raises it');
console.log('     a duck that found nothing playing records nothing');
