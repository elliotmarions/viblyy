/**
 * Runs the real service worker against a stubbed chrome.* and checks the way back from
 * Viblyy Desktop: music in a tab follows Claude Desktop and Claude Code.
 *
 * The app cannot reach the extension, so the extension keeps a port open to it
 * (desktop.js, `listenToDesktop`), and what comes down the port is the app's decision.
 * Four things are measured:
 *
 *   1. the port is opened at start, and asks to listen
 *   2. `duck` and `restore` from the app move the tabs, and are not told back to the
 *      app — a decision told back would come round again as the app's own. The duck
 *      names the tab it moved (`music`), which is not a decision
 *   3. `gone` (the app quit) brings back what the app put down in the tabs
 *   4. `gone` leaves alone what an AI tab put down — quitting the app is not a send
 *   5. the popup's on/off switch is told to the app (`switch`), after `listen` and when turned
 *
 *   node tools/verify-desktop-listen.mjs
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
    async set(items) { for (const [k, v] of Object.entries(items)) store.set(k, v); },
    async remove(key) { for (const k of [].concat(key)) store.delete(k); },
    onChanged: { addListener() {} },
  };
}

/** The same flat stub as in verify-release-on-disable.mjs. */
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

/** The worker's `vibly/control` listener, for asking it what the popup asks. */
const messageListeners = [];

/** What the worker asked the tabs for, and what it told the app. */
const sent = [];
const toApp = [];

/** The port as Chrome would hand it over: the test plays the relay behind it. */
const ports = [];
function openPort(host) {
  const port = {
    host,
    posted: [],
    messageListeners: [],
    disconnectListeners: [],
    postMessage(m) { port.posted.push(m); },
    disconnect() {},
    onMessage: { addListener: l => port.messageListeners.push(l) },
    onDisconnect: { addListener: l => port.disconnectListeners.push(l) },
    say(m) { for (const l of port.messageListeners) l(m); },
  };
  ports.push(port);
  return port;
}

const TAB = { id: MUSIC_TAB, url: 'https://open.spotify.com/', audible: true, muted: false };

globalThis.chrome = new Proxy({
  storage: ns('storage', { local: area(local), session: area(session) }),
  runtime: ns('runtime', {
    id: 'vibly-test',
    getURL: p => `chrome-extension://vibly-test/${p}`,
    getManifest: () => manifest,
    onMessage: { addListener: l => messageListeners.push(l) },
    lastError: null,
    connectNative: openPort,
    sendNativeMessage: async (host, message) => { toApp.push(message); return { ok: true }; },
  }),
  permissions: ns('permissions', {
    getAll: async () => ({ origins: ['https://open.spotify.com/*'], permissions: ['nativeMessaging'] }),
    contains: async () => true,
  }),
  alarms: ns('alarms', {
    create() {},
    clear: async () => true,
    onAlarm: { addListener() {} },
  }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    executeScript: async () => [{ result: true }],
  }),
  tabs: ns('tabs', {
    query: async q => (q?.audible ? [TAB] : [TAB]),
    get: async id => (id === MUSIC_TAB ? TAB : (() => { throw new Error('no such tab'); })()),
    sendMessage: async (tabId, payload) => {
      if (payload?.cmd) sent.push({ tabId, ...payload });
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

local.set('vibly/settings', { enabled: true, mode: 'duck', duckVolume: 0.15 });

await import('../extension/src/background/index.js');

// Past rule 3's debounce, and long enough for the fire-and-forget handlers to land.
const settle = () => new Promise(r => setTimeout(r, 400));
const state = () => session.get(SESSION_KEY) ?? {};
const problems = [];

await settle();

// ---------------------------------------------------------------- 1. the port
const port = ports[0];
if (!port) {
  console.error('FAIL: no port was opened to Viblyy Desktop — the test measures nothing');
  process.exit(1);
}
if (port.host !== 'com.viblyy.desktop') problems.push(`the port went to ${port.host}`);
if (!port.posted.some(m => m.event === 'listen')) problems.push('the port never asked to listen');

// ---------------------------------------------------------------- 2. duck and restore
{
  sent.length = 0;
  toApp.length = 0;
  port.say({ v: 1, event: 'duck', from: 'claude-desktop' });
  await settle();

  if (!sent.some(m => m.cmd === 'duck' && m.tabId === MUSIC_TAB)) {
    problems.push('a duck from the app did not reach the music tab');
  }
  if (state().duckedBy !== 'desktop') {
    problems.push(`duckedBy was ${JSON.stringify(state().duckedBy)} after the app's duck, not "desktop"`);
  }

  port.say({ v: 1, event: 'restore', from: 'claude-desktop' });
  await settle();

  if (!sent.some(m => m.cmd === 'restore' && m.tabId === MUSIC_TAB)) {
    problems.push('a restore from the app did not reach the music tab');
  }
  if (state().duckedBy != null) problems.push('duckedBy outlived the restore');
  // `music` is not a decision: it names what the duck moved in the tabs, for the app's
  // window, and is sent for the app's ducks too (desktop.js, `tellDesktopMusic`).
  const decisions = toApp.filter(m => m.event !== 'music');
  if (decisions.length) {
    problems.push(`the app's own decisions were told back to it: ${JSON.stringify(decisions)}`);
  }
  // The registry is not fetched here, so the tab is named by its host.
  const music = toApp.filter(m => m.event === 'music');
  if (music.length !== 1 || JSON.stringify(music[0].names) !== '["open.spotify.com"]') {
    problems.push(`the app's duck did not name the tab it moved, once: ${JSON.stringify(music)}`);
  }
}

// ---------------------------------------------------------------- 2b. the app's own "What to do"
// Pause chosen in the app, with the extension's own setting on "Turn down": the tab is
// paused, and the restore plays it again. Measured the other way on 2026-09-25 — the app
// said pause and the tab only went down.
{
  sent.length = 0;
  port.say({ v: 1, event: 'duck', from: 'claude-code', mode: 'pause' });
  await settle();

  if (!sent.some(m => m.cmd === 'pause' && m.tabId === MUSIC_TAB)) {
    problems.push(`a duck with mode "pause" did not pause the tab: ${JSON.stringify(sent)}`);
  }
  if (sent.some(m => m.cmd === 'duck')) problems.push('a duck with mode "pause" turned the tab down as well');

  sent.length = 0;
  port.say({ v: 1, event: 'restore', from: 'claude-code' });
  await settle();

  if (!sent.some(m => m.cmd === 'resume' && m.tabId === MUSIC_TAB)) {
    problems.push('the restore after the app\'s pause did not play the tab again');
  }
  if ((state().pausedTabs ?? []).length) problems.push('the paused tab outlived the restore');

  // And "duck" from the app turns down even with the extension set to pause.
  local.set('vibly/settings', { enabled: true, mode: 'pause', duckVolume: 0.15 });
  sent.length = 0;
  port.say({ v: 1, event: 'duck', from: 'claude-code', mode: 'duck' });
  await settle();
  if (!sent.some(m => m.cmd === 'duck' && m.tabId === MUSIC_TAB)) {
    problems.push('a duck with mode "duck" did not turn the tab down with the extension set to pause');
  }
  port.say({ v: 1, event: 'restore', from: 'claude-code' });
  await settle();
  local.set('vibly/settings', { enabled: true, mode: 'duck', duckVolume: 0.15 });
  await settle();
}

// ---------------------------------------------------------------- 2c. what the app is doing
// For the popup: "Viblyy Desktop: working on the answer." rather than "No AI tab is open
// yet" for someone working in Claude Code. Only the known words get through.
{
  sent.length = 0;
  port.say({ v: 1, event: 'connected' });
  port.say({ v: 1, event: 'state', surface: 'claude-code', phase: 'working', ducked: false, paused: false });
  await settle();

  const shown = session.get('vibly/desktop-state');
  if (shown?.surface !== 'claude-code' || shown?.phase !== 'working') {
    problems.push(`the app's state was not kept for the popup: ${JSON.stringify(shown)}`);
  }
  if (sent.some(m => m.cmd)) problems.push('a state from the app moved the music');

  port.say({ v: 1, event: 'state', surface: '<img src=x>', phase: 'deleting', ducked: 'yes', paused: 1 });
  await settle();
  const odd = session.get('vibly/desktop-state');
  if (odd?.surface !== null || odd?.phase !== null || odd?.ducked !== false || odd?.paused !== false) {
    problems.push(`unknown words from the app reached the popup: ${JSON.stringify(odd)}`);
  }

  // The ChatGPT app and the Codex CLI, since 2026-09-28.
  for (const surface of ['chatgpt', 'codex']) {
    port.say({ v: 1, event: 'state', surface, phase: 'working', ducked: false, paused: false });
    await settle();
    if (session.get('vibly/desktop-state')?.surface !== surface) problems.push(`the surface ${surface} was not kept for the popup`);
  }

  port.say({ v: 1, event: 'state', surface: 'claude-desktop', phase: 'answered', ducked: true, paused: false });
  await settle();
}

// ---------------------------------------------------------------- 2d. the app sets the music up
// While linked, "What to do", "Turn down to" and duckAt are the app's: the worker uses them
// for every duck, the popup is told they are the app's, and a save from the popup cannot
// change them. The extension's own choices come back when the app goes.
{
  const ask = (cmd, extra = {}) => new Promise((resolve, reject) => {
    const timer = setTimeout(() => reject(new Error(`no answer to ${cmd}`)), 4000);
    for (const l of messageListeners) {
      l({ channel: 'vibly/control', cmd, ...extra }, { id: 'vibly-test', url: 'chrome-extension://vibly-test/src/ui/popup.html' },
        value => { clearTimeout(timer); resolve(value); });
    }
  });

  port.say({ v: 1, event: 'state', surface: 'claude-code', phase: 'working', ducked: false, paused: false,
    mode: 'duck', level: 30, duckAt: 'on-response-start' });
  await settle();

  const status = await ask('status');
  if (!status?.desktop?.owns) problems.push(`linked with settings, the popup was not told the app owns them: ${JSON.stringify(status?.desktop)}`);
  if (status?.settings?.duckVolume !== 0.3 || status?.settings?.duckAt !== 'on-response-start') {
    problems.push(`the settings in force are not the app's: ${JSON.stringify(status?.settings)}`);
  }

  sent.length = 0;
  port.say({ v: 1, event: 'duck', from: 'claude-code' });
  await settle();
  const duck = sent.find(m => m.cmd === 'duck');
  if (duck?.volume !== 0.3) problems.push(`the tab went down to ${duck?.volume}, not the app's 30 %`);
  port.say({ v: 1, event: 'restore', from: 'claude-code' });
  await settle();

  // Every value here differs from the app's (duck, 30 %, on-response-start).
  const saved = await ask('settings', { patch: { mode: 'pause', duckVolume: 0.05, duckAt: 'on-response-end', theme: 'dark' } });
  const own = local.get('vibly/settings') ?? {};
  if (own.mode === 'pause' || own.duckVolume === 0.05 || own.duckAt === 'on-response-end') {
    problems.push(`a save from the popup changed what the app owns: ${JSON.stringify(own)}`);
  }
  if (own.theme !== 'dark') problems.push('a save from the popup lost what the extension still owns (the theme)');
  // The music is set up once for both products: the app's choices are kept as the
  // extension's own, so they hold after the app closes.
  if (own.duckVolume !== 0.3) problems.push(`the app's level was not kept as the extension's own: ${own.duckVolume}`);
  if (own.duckAt !== 'on-response-start') problems.push(`the app's "When the music goes down" was not kept as the extension's own: ${own.duckAt}`);
  if (saved?.mode !== 'duck' || saved?.duckVolume !== 0.3) {
    problems.push(`the save answered with something other than the settings in force: ${JSON.stringify(saved)}`);
  }

  // Pause chosen in the app is kept too, and Turn down again after it.
  port.say({ v: 1, event: 'state', surface: 'claude-code', phase: 'working', ducked: false, paused: false,
    mode: 'pause', level: 30, duckAt: 'on-response-start' });
  await settle();
  if (local.get('vibly/settings')?.mode !== 'pause') {
    problems.push(`Pause chosen in the app was not kept as the extension's own: ${JSON.stringify(local.get('vibly/settings'))}`);
  }
  port.say({ v: 1, event: 'state', surface: 'claude-code', phase: 'working', ducked: false, paused: false,
    mode: 'duck', level: 30, duckAt: 'on-response-start' });
  await settle();
  if (local.get('vibly/settings')?.mode !== 'duck') problems.push('Turn down chosen in the app after Pause was not kept');

  // The hand-off panel's button: the app is asked to open its window.
  toApp.length = 0;
  const opened = await ask('open-desktop');
  if (!opened?.ok || !toApp.some(m => m.event === 'open')) {
    problems.push(`"Open Viblyy Desktop" did not reach the app: ${JSON.stringify({ opened, toApp })}`);
  }
}

// ---------------------------------------------------------------- 3. the app goes
{
  port.say({ v: 1, event: 'duck', from: 'claude-code' });
  await settle();
  sent.length = 0;

  port.say({ v: 1, event: 'gone' });
  await settle();

  if (!sent.some(m => m.cmd === 'restore' && m.tabId === MUSIC_TAB)) {
    problems.push('the app quit with the tabs down, and they stayed down');
  }
  if (session.has('vibly/desktop-state')) {
    problems.push('the app quit and the popup would still say what it was doing');
  }

  // The app gone, the extension runs on its own — at the app's level, which it kept.
  sent.length = 0;
  port.say({ v: 1, event: 'connected' });
  await settle();
  await new Promise(r => setTimeout(r, 900));   // past rule 3's debounce on `duck`
  port.say({ v: 1, event: 'duck', from: 'claude-code' });
  await settle();
  const own = sent.find(m => m.cmd === 'duck');
  if (own?.volume !== 0.3) problems.push(`with the app gone the tab went down to ${own?.volume}, not the 30 % the app left it at`);
  port.say({ v: 1, event: 'restore', from: 'claude-code' });
  await settle();
}

// ---------------------------------------------------------------- 4. not the app's to undo
{
  session.set(SESSION_KEY, { ...state(), duckedTabs: [MUSIC_TAB], pausedTabs: [], duckedBy: 'claude' });
  sent.length = 0;

  port.say({ v: 1, event: 'gone' });
  await settle();

  if (sent.some(m => m.cmd === 'restore' || m.cmd === 'resume')) {
    problems.push('the app quitting brought back music that claude.ai had put down');
  }
  if (state().duckedBy !== 'claude') problems.push('the app quitting cleared claude.ai\'s duck');
}

// ---------------------------------------------------------------- 5. the popup's switch
// The port is a link, but an extension switched off ignores every duck: the app must hear
// the switch, or its window says "Linked" over a link that does nothing (2026-10-14).
{
  const switches = () => port.posted.filter(m => m.event === 'switch').map(m => m.on);
  const listenAt = port.posted.findIndex(m => m.event === 'listen');
  const firstSwitchAt = port.posted.findIndex(m => m.event === 'switch');
  if (firstSwitchAt < listenAt || switches()[0] !== true) {
    problems.push(`the switch was not told, on, after listen: ${JSON.stringify(port.posted)}`);
  }

  const ask = (cmd, extra = {}) => new Promise((resolve, reject) => {
    const timer = setTimeout(() => reject(new Error(`no answer to ${cmd}`)), 4000);
    for (const l of messageListeners) {
      l({ channel: 'vibly/control', cmd, ...extra }, { id: 'vibly-test', url: 'chrome-extension://vibly-test/src/ui/popup.html' },
        value => { clearTimeout(timer); resolve(value); });
    }
  });

  await ask('settings', { patch: { enabled: false } });
  await settle();
  if (switches().at(-1) !== false) problems.push(`turned off in the popup, the app was not told: ${JSON.stringify(switches())}`);

  await ask('settings', { patch: { enabled: true } });
  await settle();
  if (switches().at(-1) !== true) problems.push(`turned on again, the app was not told: ${JSON.stringify(switches())}`);
}

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — music in the tabs follows Viblyy Desktop');
console.log('     the port asks to listen; duck and restore reach the tab and are not told back');
console.log('     the app\'s own "What to do" wins for its turns: pause pauses the tab, and back');
console.log('     what the app is doing is kept for the popup, in known words only, and forgotten when it goes');
console.log('     while linked the app\'s mode, level and duckAt are in force, and a save cannot change them');
console.log('     the app\'s level, Turn down / Pause and "When the music goes down" are kept, so they hold after the app closes');
console.log('     the app quitting brings back its own duck, and only its own');
console.log('     the popup\'s switch is told to the app after listen, and at every turn of it');
