/**
 * Runs the real service worker against a stubbed chrome.* and checks that a duck or a
 * pause is taken back after the user switches mode while the music is down.
 *
 * Reported 2026-09-10: switch from Turn Down to Pause while the music is ducked, send a
 * message, and nothing rises. The pause branch of `restore()` only sent `resume` to
 * `pausedTabs`, and the duck — recorded in `duckedTabs` under the old mode — was never
 * taken back. The answer then paused the tab at the ducked level, and only the second
 * send brought the music back.
 *
 * The failure shows in no interface: the popup says "Music is paused" or nothing at all,
 * and the status is correct. The music is just still down.
 *
 *   node tools/verify-mode-switch-restore.mjs
 */

import { readFileSync } from 'node:fs';

const manifest = JSON.parse(
  readFileSync(new URL('../extension/manifest.json', import.meta.url), 'utf8'));

const SESSION_KEY = 'vibly/session';
const MUSIC_TAB = 7;
const OTHER_TAB = 8;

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

/** The same flat stub as in verify-release-on-disable.mjs. */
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

/** Every command going out to a tab — what the worker asked the tap for. */
const sent = [];

const TABS = {
  [MUSIC_TAB]: { id: MUSIC_TAB, url: 'https://open.spotify.com/', muted: false },
  [OTHER_TAB]: { id: OTHER_TAB, url: 'https://www.youtube.com/', muted: false },
};

// What `tabs.query({ audible: true })` answers. Empty by default: a paused tab is never
// audible, and the recorded lists are the path under test.
let audible = [];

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
  tabs: ns('tabs', {
    query: async () => audible.map(id => TABS[id]),
    get: async id => TABS[id] ?? (() => { throw new Error('no such tab'); })(),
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

const control = (cmd, extra = {}) => send({ channel: 'vibly/control', cmd, ...extra });
const state = () => session.get(SESSION_KEY) ?? {};
const to = (cmd, tabId) => sent.some(m => m.cmd === cmd && m.tabId === tabId);

function arrange(mode, recorded) {
  sent.length = 0;
  audible = [];
  local.set('vibly/settings', { enabled: true, mode, duckVolume: 0.15 });
  session.set(SESSION_KEY, { duckedTabs: [], pausedTabs: [], ...recorded });
}

const problems = [];

// ------------------------------------------------- 1. Turn Down → Pause, the reported case
{
  arrange('duck', { duckedTabs: [MUSIC_TAB] });

  // The switch itself leaves the music where it is. The duck said the answer was ready,
  // and changing a setting while reading it is not a send.
  await control('settings', { patch: { mode: 'pause' } });
  if (sent.length) {
    problems.push(`switching mode sent ${JSON.stringify(sent.map(m => m.cmd))} — ` +
                  'the music should stay down until the next send');
  }

  // The first send after the switch.
  await control('restore');
  if (!to('restore', MUSIC_TAB)) {
    problems.push('the first send after Turn Down → Pause did not raise the ducked tab');
  }
  if ((state().duckedTabs ?? []).length) {
    problems.push(`duckedTabs was still ${JSON.stringify(state().duckedTabs)} after the send`);
  }

  // And the round that follows is a plain pause round: the answer pauses, the next send
  // resumes. The music now plays at its own level, so it is audible again.
  sent.length = 0;
  audible = [MUSIC_TAB];
  await control('duck');
  if (!to('pause', MUSIC_TAB)) problems.push('the answer after the switch did not pause');
  if (sent.some(m => m.cmd === 'duck')) problems.push('pause mode sent a duck');

  sent.length = 0;
  audible = [];
  await control('restore');
  if (!to('resume', MUSIC_TAB)) problems.push('the second send did not resume the paused tab');
}

// ------------------------------------------------- 2. Pause → Turn Down, the opposite switch
//
// Worked before the fix, through the duck branch's own pass over `pausedTabs`. Kept here
// so the two directions cannot drift apart again.
{
  arrange('pause', { pausedTabs: [MUSIC_TAB] });
  await control('settings', { patch: { mode: 'duck' } });
  await control('restore');
  if (!to('resume', MUSIC_TAB)) {
    problems.push('the first send after Pause → Turn Down did not resume the paused tab');
  }
  if ((state().pausedTabs ?? []).length) {
    problems.push(`pausedTabs was still ${JSON.stringify(state().pausedTabs)} after the send`);
  }
}

// ------------------------------------------------- 3. the fix does not widen pause mode
//
// With nothing ducked, a send in pause mode must not start sending volume commands to
// whatever happens to be playing. Without this case the fix could have been "always send
// restore", which is green on 1 and reaches tabs Viblyy never touched.
{
  arrange('pause', { pausedTabs: [MUSIC_TAB] });
  audible = [OTHER_TAB];
  await control('restore');
  if (sent.some(m => m.cmd === 'restore')) {
    problems.push('a pause-mode send with nothing ducked sent a volume restore');
  }
  if (!to('resume', MUSIC_TAB)) problems.push('the paused tab was not resumed');
}

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — a mode switch while the music is down is taken back on the next send');
console.log('     Turn Down → Pause raises the duck; Pause → Turn Down resumes the pause');
console.log('     switching sends nothing, and pause mode sends no restore it has no duck for');
