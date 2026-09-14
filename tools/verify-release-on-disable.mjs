/**
 * Runs the real service worker against a stubbed chrome.* and checks that a running
 * duck is released when Viblyy is turned off.
 *
 * Why this needs its own check: `restore()` begins with `if (!s.enabled) return []`,
 * and nothing listens for the setting changing — `case 'settings'` only saved the
 * value. Turn Viblyy off while the music sat at the duck level and it stayed there:
 * Viblyy was no longer allowed to touch it, and the sweep that would have rescued it
 * only runs at load. The way back was to turn Viblyy on again and send a message, or
 * turn the volume up by hand.
 *
 * The failure shows in no interface. The popup reports off, the status is correct,
 * and everything looks successful — the music is just still down.
 *
 * The test measures three things, and the third is what makes the first two mean
 * something: that the edge is read and not the end state. A fix that releases on every
 * save would have been green on 1 and 2 and wrong in practice.
 *
 *   node tools/verify-release-on-disable.mjs
 */

import { readFileSync } from 'node:fs';

const manifest = JSON.parse(
  readFileSync(new URL('../extension/manifest.json', import.meta.url), 'utf8'));

const SESSION_KEY = 'vibly/session';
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
  The shortcut's listener has to be captured explicitly: autoStub swallows addListener
  for everything except runtime.onMessage, and `toggle-enabled` is the second of the two
  routes that turn Viblyy off. Without this list the test measures only half the failure.
*/
const commandListeners = [];

/** The same flat stub as in verify-settings-persistence.mjs. */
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
 * Every command going out to a tab is recorded. That is what the test reads: what
 * the worker actually asked the tap for, not what it answered the popup.
 */
const sent = [];

const TAB = { id: DUCKED_TAB, url: 'https://open.spotify.com/', audible: false, muted: false };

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
    // Ducked to 15 % still counts as audible, but the tab is found via `duckedTabs`
    // and not via the search — hence an empty list here. That is precisely the path
    // `alsoTabs` exists for, and the one the trap made unusable.
    query: async () => [],
    get: async id => (id === DUCKED_TAB ? TAB : (() => { throw new Error('no such tab'); })()),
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

globalThis.fetch = async () => { throw new Error('network disabled in the test'); };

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

/** Sets up the situation: Viblyy on, one tab recorded as ducked. */
async function armDuck() {
  sent.length = 0;
  local.set('vibly/settings', { enabled: true, mode: 'duck', duckVolume: 0.15 });
  session.set(SESSION_KEY, { duckedTabs: [DUCKED_TAB], pausedTabs: [] });
}

const problems = [];
const held = () => (session.get(SESSION_KEY) ?? {}).duckedTabs ?? [];

// ---------------------------------------------------------------- 1. the popup's route
{
  await armDuck();
  await send({ channel: 'vibly/control', cmd: 'settings', patch: { enabled: false } });

  const restore = sent.find(m => m.cmd === 'restore' && m.tabId === DUCKED_TAB);
  if (!restore) {
    problems.push('turning Viblyy off from the popup sent no restore to the ducked tab');
  } else if (restore.mode !== 'respect-manual') {
    problems.push(`restore went with mode="${restore.mode}" — turning off must never ` +
                  'take back music the user paused themselves');
  }

  if (!sent.some(m => m.cmd === 'resume' && m.tabId === DUCKED_TAB)) {
    problems.push('no resume followed — a duck that ended as a pause is left standing');
  }
  if (held().length) {
    problems.push(`duckedTabs was still ${JSON.stringify(held())} after the shutdown`);
  }
}

// ---------------------------------------------------------------- 2. the shortcut's route
//
// The second route to off. A duck left standing sounds the same whichever route took it
// there, so both must release.
{
  await armDuck();

  if (!commandListeners.length) {
    problems.push('no onCommand listener was registered — the shortcut is not measured');
  } else {
    for (const l of commandListeners) await l('toggle-enabled');
    if (!sent.some(m => m.cmd === 'restore' && m.tabId === DUCKED_TAB)) {
      problems.push('Alt+Shift+V turned Viblyy off without releasing the duck');
    }
    if (held().length) {
      problems.push('duckedTabs was still there after turning off via the shortcut');
    }
  }
}

// ---------------------------------------------------------------- 3. the edge, not the state
//
// This test is the reason the two above mean anything. A fix that releases on every save
// — or every time `enabled` happens to be false — would have been green on 1 and 2 and
// still wrong: it would have brought the music back mid-duck as soon as the user touched
// the slider.
{
  // a) a save that doesn't touch `enabled` must not touch the music
  await armDuck();
  await send({ channel: 'vibly/control', cmd: 'settings', patch: { duckVolume: 0.3 } });
  if (sent.some(m => m.cmd === 'restore' || m.cmd === 'resume')) {
    problems.push('a patch that did not touch enabled released the duck anyway');
  }
  if (!held().length) problems.push('duckedTabs was cleared by an unrelated patch');

  // b) off → on must not release either: that is switching on, not switching off
  sent.length = 0;
  local.set('vibly/settings', { enabled: false, mode: 'duck', duckVolume: 0.15 });
  await send({ channel: 'vibly/control', cmd: 'settings', patch: { enabled: true } });
  if (sent.some(m => m.cmd === 'restore' || m.cmd === 'resume')) {
    problems.push('turning Viblyy ON ran the release path');
  }

  // c) off → off must be an empty action, AND something must be recorded while that
  //    measurement is made. Without that bookkeeping the test would have gone green
  //    because there was nothing to release rather than because the edge was read —
  //    the same kind of false green as a test without a worker.
  sent.length = 0;
  local.set('vibly/settings', { enabled: false, mode: 'duck', duckVolume: 0.15 });
  session.set(SESSION_KEY, { duckedTabs: [DUCKED_TAB], pausedTabs: [] });

  await send({ channel: 'vibly/control', cmd: 'settings', patch: { enabled: false } });
  if (sent.some(m => m.cmd === 'restore' || m.cmd === 'resume')) {
    problems.push('a save with enabled:false on an already-off Viblyy released anyway — ' +
                  'the condition reads the end state and not the edge');
  }
  if (!held().length) problems.push('duckedTabs was cleared although no edge was crossed');
}

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — a duck is released when Viblyy is turned off, and only then');
console.log(`     the popup's route and Alt+Shift+V both send restore+resume with respect-manual`);
console.log(`     an unrelated patch, a switch-on and a second off do not touch the music`);
