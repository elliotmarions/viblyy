/**
 * Runs the real service worker against a stubbed chrome.* and checks that Viblyy Desktop is
 * told what plays in the tabs when it starts playing, by the name a person knows it by.
 *
 * Until 2026-10-13 the app heard a tab's name only at a duck (desktop.js,
 * `tellDesktopMusic`): its window named a program the moment it played, and a tab only
 * after the first answer had turned it down. And a site outside the registry was named by
 * its host, `svtplay.se`, where its own page says "SVT Play". Measured here:
 *
 *   1. linked, a tab that plays is named before any duck, by the site's own name
 *      (`og:site_name`), and by its host where the page gives none
 *   2. the same picture is told once: a second word from Chrome about the same tab, and the
 *      duck that follows, say nothing more
 *   3. a tab that stops is taken back, an empty list
 *   4. a tab Viblyy paused is silent to Chrome and still named: it is the music that is
 *      down, not music that stopped
 *   5. a call, and a tab on a site that has not been allowed, are never named
 *   6. a name the page chose is cut to what a window line holds, or left for the host
 *   7. not linked, nothing is said and no page is asked for its name
 *
 *   node tools/verify-tabs-named-at-once.mjs
 */

import { readFileSync } from 'node:fs';

const manifest = JSON.parse(
  readFileSync(new URL('../extension/manifest.json', import.meta.url), 'utf8'));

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

/** The same flat stub as in verify-desktop-listen.mjs. */
function autoStub(name) {
  const fn = () => undefined;
  return new Proxy(fn, {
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

/** What the worker told the app, and which pages it asked for their name. */
const toApp = [];
const asked = [];

const ports = [];
function openPort(host) {
  const port = {
    host,
    posted: [],
    messageListeners: [],
    postMessage(m) { port.posted.push(m); },
    disconnect() {},
    onMessage: { addListener: l => port.messageListeners.push(l) },
    onDisconnect: { addListener() {} },
    say(m) { for (const l of port.messageListeners) l(m); },
  };
  ports.push(port);
  return port;
}

/** The tabs Chrome has, and what each page calls itself. A tab without a url is one Viblyy may not see into. */
const SVT = 5, PLAIN = 6, MEET = 8, BLOCKED = 9, LONG = 10;
const tabs = new Map();
const siteNames = new Map([[SVT, 'SVT Play'], [MEET, 'Google Meet'], [LONG, `  Radio\n\u0007 ${'x'.repeat(80)}`]]);
let linked = true;

const updated = [];
const changed = (tabId, changeInfo) => { for (const l of updated) l(tabId, changeInfo, tabs.get(tabId)); };

globalThis.chrome = new Proxy({
  storage: ns('storage', { local: area(local), session: area(session) }),
  runtime: ns('runtime', {
    id: 'vibly-test',
    getURL: p => `chrome-extension://vibly-test/${p}`,
    getManifest: () => manifest,
    onMessage: { addListener() {} },
    lastError: null,
    connectNative: openPort,
    sendNativeMessage: async (host, message) => { toApp.push(message); return { ok: true }; },
  }),
  permissions: ns('permissions', {
    getAll: async () => ({ origins: ['https://www.svtplay.se/*'], permissions: linked ? ['nativeMessaging'] : [] }),
    contains: async q => (q?.permissions?.includes('nativeMessaging') ? linked : true),
  }),
  alarms: ns('alarms', { create() {}, clear: async () => true, onAlarm: { addListener() {} } }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    // With `func` it is the question to the page; with `files` it is the agent going in.
    executeScript: async ({ target, func }) => {
      if (!func) return [{ result: true }];
      asked.push(target.tabId);
      return [{ result: siteNames.get(target.tabId) ?? null }];
    },
  }),
  tabs: ns('tabs', {
    query: async q => [...tabs.values()].filter(t => (q?.audible ? t.audible && !t.muted : true)),
    get: async id => tabs.get(id) ?? (() => { throw new Error('no such tab'); })(),
    sendMessage: async () => ({ ok: true, affected: 1 }),
    onUpdated: { addListener: l => updated.push(l) },
  }),
}, {
  get(target, prop) {
    if (prop in target) return target[prop];
    return autoStub(String(prop));
  },
});

globalThis.fetch = async () => { throw new Error('network disabled in the test'); };

local.set('vibly/settings', { enabled: true, mode: 'pause', duckVolume: 0.15 });

tabs.set(SVT, { id: SVT, url: 'https://www.svtplay.se/video/abc', audible: true, muted: false });

await import('../extension/src/background/index.js');

const settle = () => new Promise(r => setTimeout(r, 400));
const problems = [];
const music = () => toApp.filter(m => m.event === 'music');
const last = () => JSON.stringify(music().at(-1)?.names ?? null);

await settle();
const port = ports[0];
if (!port) {
  console.error('FAIL: no port was opened to Viblyy Desktop — the test measures nothing');
  process.exit(1);
}

// ---------------------------------------------------------------- 1. named at once, by its own name
port.say({ v: 1, event: 'connected' });
await settle();
if (last() !== '["SVT Play"]') problems.push(`linked with SVT Play playing, the app was told ${last()} before any duck, not ["SVT Play"]`);

// ---------------------------------------------------------------- 2. the same picture, once
{
  const before = music().length;
  changed(SVT, { audible: true });
  await settle();
  port.say({ v: 1, event: 'duck', from: 'claude-code', mode: 'duck' });
  await settle();
  port.say({ v: 1, event: 'restore', from: 'claude-code' });
  await settle();
  if (music().length !== before) problems.push(`the same tab was named ${music().length - before} more time(s) by a second word from Chrome and a duck`);
  if (asked.filter(id => id === SVT).length > 1) problems.push(`the page was asked for its name ${asked.filter(id => id === SVT).length} times`);
}

// ---------------------------------------------------------------- 3. stopped: taken back
tabs.get(SVT).audible = false;
changed(SVT, { audible: false });
await settle();
if (last() !== '[]') problems.push(`the tab stopped, and the app was told ${last()}, not []`);

// The host, where the page names nothing.
tabs.set(PLAIN, { id: PLAIN, url: 'https://www.example.org/radio', audible: true, muted: false });
changed(PLAIN, { audible: true });
await settle();
if (last() !== '["example.org"]') problems.push(`a page with no name of its own was told as ${last()}, not ["example.org"]`);
tabs.delete(PLAIN);
tabs.get(SVT).audible = true;
changed(SVT, { audible: true });
await settle();

// ---------------------------------------------------------------- 4. paused by Viblyy: still named
{
  port.say({ v: 1, event: 'duck', from: 'claude-code', mode: 'pause' });
  await settle();
  // What Chrome says of a paused tab, a moment later.
  tabs.get(SVT).audible = false;
  changed(SVT, { audible: false });
  await settle();
  if (last() !== '["SVT Play"]') problems.push(`paused by Viblyy, the tab was told as ${last()}: the music is down, it has not stopped`);
  port.say({ v: 1, event: 'restore', from: 'claude-code' });
  tabs.get(SVT).audible = true;
  changed(SVT, { audible: true });
  await settle();
}

// ---------------------------------------------------------------- 5. never a call, never a site not allowed
{
  const before = music().length;
  tabs.set(MEET, { id: MEET, url: 'https://meet.google.com/abc-defg-hij', audible: true, muted: false });
  tabs.set(BLOCKED, { id: BLOCKED, audible: true, muted: false });
  changed(MEET, { audible: true });
  changed(BLOCKED, { audible: true });
  await settle();
  if (music().length !== before) problems.push(`a call or a tab on a site not allowed was told to the app: ${last()}`);
  if (asked.includes(MEET) || asked.includes(BLOCKED)) problems.push('a call, or a page Viblyy may not see into, was asked for its name');
  tabs.delete(MEET);
  tabs.delete(BLOCKED);
}

// ---------------------------------------------------------------- 6. a name the page chose
tabs.get(SVT).audible = false;
tabs.set(LONG, { id: LONG, url: 'https://radio.example.com/live', audible: true, muted: false });
changed(LONG, { audible: true });
await settle();
if (last() !== '["radio.example.com"]') problems.push(`a name longer than a window line was told as ${last()}, not left for the host`);
tabs.delete(LONG);
tabs.get(SVT).audible = true;

// ---------------------------------------------------------------- 7. not linked: nothing
{
  linked = false;
  const before = music().length, askedBefore = asked.length;
  tabs.set(PLAIN, { id: PLAIN, url: 'https://www.example.net/', audible: true, muted: false });
  changed(PLAIN, { audible: true });
  await settle();
  if (music().length !== before) problems.push('not linked, a tab was still told to the app');
  if (asked.length !== askedBefore) problems.push('not linked, a page was still asked for its name');
}

if (problems.length) {
  console.error('FAIL: the app is not told what plays in the tabs as it should be\n');
  for (const p of problems) console.error(`  - ${p}`);
  process.exit(1);
}
console.log('OK — Viblyy Desktop is told what plays in the tabs when it starts, by the site\'s own name');
console.log('     once for each change, and a tab Viblyy paused is still named');
console.log('     never a call, never a site not allowed, and nothing at all while not linked');
process.exit(0);
