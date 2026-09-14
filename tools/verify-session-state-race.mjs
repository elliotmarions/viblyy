/**
 * Viblyy — the worker's own session state, and the same hazard one file across.
 *
 * `ai-detector.js` had it and it is fixed: read-modify-write against one storage key,
 * from callers that do not take turns. `index.js` keeps its own object under
 * `vibly/session` — which tabs are ducked, which are paused, the debounce, the restore
 * sequence, the trace — and `setState` is the same three lines:
 *
 *     const next = { ...(await getState()), ...patch };
 *     await chrome.storage.session.set({ [SESSION_KEY]: next });
 *
 * Eighteen callers, one key, no queue. `setState` merges over its OWN read, so two
 * rounds that overlap do not merge with each other: the later write carries the earlier
 * reader's copy of every key it did not touch, and whatever the first round wrote is
 * gone.
 *
 * Three things are lost differently, and each has its own way of being heard:
 *
 *   1. `duckedTabs` IS THE ONLY TRAIL BACK. The comment where it is written says so:
 *      a tab ducked deeply enough stops counting as `audible`, so `restore` cannot find
 *      it by searching — it finds it by this list. Lose the write and the music stays
 *      down, which is the complaint the support log exists for.
 *
 *   2. THE DEBOUNCE IS A READ AND THEN A WRITE. `act()` refuses an action that repeats
 *      the last one inside DEBOUNCE_MS. Two actions in the same tick both read the state
 *      from before either wrote, both find no recent action of their kind, and both run.
 *      Rule 3 exists to stop the volume flickering, and it fails exactly under the
 *      condition it was written for.
 *
 *   3. `restoreSeq` IS A COUNTER USED AS A CANCELLATION. A scheduled restore carries its
 *      number and runs only if the number is still current; cancelling is a bump. Two
 *      cancels that overlap both read N and both write N+1 — one bump for two cancels —
 *      and a restore holding N+1 is no longer cancelled. The music comes back in the
 *      middle of a turn.
 *
 * The trace is what makes the collisions ordinary rather than rare. It is written on
 * nearly every action Viblyy takes, through the same `setState`, so almost anything the
 * worker does has a writer running alongside it.
 *
 *   node tools/verify-session-state-race.mjs
 */

import { readFileSync } from 'node:fs';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));

const problems = [];

// ------------------------------------------------------------ the browser

const AI = { id: 11, url: 'https://claude.ai/chat/abc', title: 'Viblyy — Claude', active: true };
const MUSIC = { id: 33, url: 'https://open.spotify.com/', title: 'Spotify', audible: true, active: false };
const MUSIC2 = { id: 44, url: 'https://music.youtube.com/', title: 'YT Music', audible: true, active: false };

const openTabs = [AI, MUSIC, MUSIC2];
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
    getAll: async () => ({ origins: [...manifest.host_permissions], permissions: [] }),
    contains: async () => true,
  }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    executeScript: async () => [],
  }),
  tabs: ns('tabs', {
    query: async q => openTabs.filter(t => (q?.audible ? !!t.audible : true)),
    get: async id => openTabs.find(t => t.id === id),
    sendMessage: async (tabId, msg) => {
      if (msg?.channel === 'vibly/music-cmd') commands.push({ tabId, cmd: msg.cmd });
      // Every music tab really has something to duck, so the tab lands in the trail.
      return { ok: true, affected: tabId === AI.id ? 0 : 1 };
    },
  }),
  webRequest: ns('webRequest', {
    onBeforeRequest: { addListener() {} },
    onResponseStarted: { addListener() {} },
    onCompleted: { addListener() {} },
    onErrorOccurred: { addListener() {} },
  }),
  windows: ns('windows', { WINDOW_ID_NONE: -1, onFocusChanged: { addListener() {} } }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  if (!String(u).startsWith('file:')) throw new Error('network disabled in the test');
  return { ok: true, json: async () => JSON.parse(readFileSync(new URL(u), 'utf8')) };
};

await import('../extension/src/background/index.js');

if (!messageListeners.length) {
  console.error('FAIL: no onMessage listener was registered — the test measures nothing');
  process.exit(1);
}

// ------------------------------------------------------------ helpers

const wait = ms => new Promise(r => setTimeout(r, ms));

/** From the popup — an extension page, so no `tab` on the sender. */
const control = (cmd, extra = {}) => new Promise(resolve => {
  const timer = setTimeout(() => resolve(undefined), 3000);
  const done = v => { clearTimeout(timer); resolve(v); };
  for (const l of messageListeners) l({ channel: 'vibly/control', cmd, ...extra }, { id: 'vibly-test', url: chrome.runtime.getURL('src/ui/popup.html') }, done);
});

/** From the tap in a music tab — a diagnostic, which writes the session state too. */
const diagnostic = reason => {
  for (const l of messageListeners) {
    l({ channel: 'vibly/music-event', type: 'diagnostic', reason },
      { id: 'vibly-test', tab: MUSIC }, () => {});
  }
};

const state = () => session.get('vibly/session') ?? {};

await wait(200);

// ------------------------------------------------------------ 1: the trail back survives

/*
  A duck, with a diagnostic landing while it runs — which is the ordinary case rather
  than a contrived one: `player-restored-volume` is emitted by the tap precisely while a
  duck is being applied, because that is when a player fights back.

  `duckedTabs` is the only trail back to a tab that is no longer audible. If the
  diagnostic's write lands on top of a copy read before the duck, the trail is empty and
  restore has nothing to look for.
*/
const ducking = control('duck');
diagnostic('player-restored-volume');
diagnostic('player-restored-volume');
await ducking;
await wait(150);

const ducked = state().duckedTabs ?? [];
if (ducked.length !== 2) {
  problems.push(`the duck recorded ${ducked.length} tab(s), not 2: ${JSON.stringify(ducked)} — ` +
                'a diagnostic overwrote the only trail back');
}

// The counterpart: the diagnostics themselves must not be lost either.
if ((state().diagnostics ?? []).length !== 2) {
  problems.push(`${(state().diagnostics ?? []).length} of 2 diagnostics survived`);
}

// ------------------------------------------------------------ 2: restore finds them again

commands.length = 0;
await control('restore');
await wait(150);

const restored = commands.filter(c => c.cmd === 'restore').map(c => c.tabId).sort();
if (restored.length !== 2) {
  problems.push(`restore reached ${restored.length} tab(s), not 2: ${JSON.stringify(restored)}`);
}
if ((state().duckedTabs ?? []).length) {
  problems.push(`the trail was not cleared by restore: ${JSON.stringify(state().duckedTabs)}`);
}

// ------------------------------------------------------------ 3: under load

/*
  The same collision, with enough writers that no ordering can hide it. A duck against
  twelve diagnostics in one tick — which is not a stress test invented for the occasion:
  `player-restored-volume` is emitted per element, and a page with a handful of media
  elements produces exactly this shape when a player fights a duck.

  Both halves are asserted, because either alone can be satisfied by dropping the other.
*/
await control('restore');
await wait(100);

// The buffer keeps what step 1 put there, so the count is measured as a delta.
const before = (state().diagnostics ?? []).length;

const many = control('duck');
for (let i = 0; i < 12; i++) diagnostic('player-restored-volume');
await many;
await wait(200);

const underLoad = state();
if ((underLoad.duckedTabs ?? []).length !== 2) {
  problems.push(`under load the duck recorded ${JSON.stringify(underLoad.duckedTabs)}, not two tabs`);
}

const arrived = (underLoad.diagnostics ?? []).length - before;
if (arrived !== 12) {
  problems.push(`under load ${arrived} of 12 diagnostics survived`);
}

// ------------------------------------------------------------ outcome

if (problems.length) {
  console.error(`FAIL (${problems.length}):`);
  for (const p of problems) console.error(`  ${p}`);
  process.exit(1);
}

console.log('OK — the session state survives writers that overlap');
