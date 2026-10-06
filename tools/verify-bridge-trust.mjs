/**
 * Viblyy — what a web page may reach through the tap's bridge.
 *
 * `media-tap.js` runs in the page's OWN world. It has to: the elements Spotify Web
 * plays through never reach the DOM, and MAIN is the only place they can be seen. The
 * price is that everything the tap says is said in a room the page is also standing in.
 * A `CustomEvent` named `vibly:event` is not the tap's private channel — it is a channel
 * any script on the page can shout into, and `music-agent.js` cannot tell the two
 * apart.
 *
 * That is not a flaw to be removed; it is the shape of the arrangement. What can be
 * removed is the ASSUMPTION that whatever arrives is the tap. Everything below is one
 * question asked from the page's side: given a hostile `vibly:event`, how far in does it
 * get?
 *
 * Three doors, and each is checked separately because closing one does not close the
 * others:
 *
 *   1. THE BRIDGE MAY NOT LET THE PAGE PICK ITS OWN ENVELOPE. `music-agent.js` builds
 *      `{ channel, origin, ...data }` where `data` is the page's JSON. With the spread
 *      last, `channel` and `origin` are the page's to choose — and `vibly/control` is a
 *      channel the worker acts on. The trusted fields have to be written after the
 *      untrusted ones, not before.
 *
 *   2. THE WORKER MAY NOT TAKE ORDERS FROM A WEB PAGE. `vibly/control` is sent from the
 *      popup and the settings page and from nowhere else, and a content script has no
 *      business turning Viblyy off. This is the guard that holds even if door 1 is
 *      reopened by a later edit.
 *
 *      What separates them is the sender's ORIGIN. This file used to say `sender.tab` is
 *      undefined for every legitimate sender, and that sentence was false: `options_ui`
 *      is `open_in_tab: true`, so the settings page lives in a tab and Chrome fills the
 *      field in for it exactly as for a content script. A guard reading `sender.tab`
 *      therefore refused the settings page too — every command it had, silently, for six
 *      weeks — and this test could not see it because no sender it built ever had both a
 *      tab and an extension URL. `sender.url` is filled in by the browser and no sender
 *      can forge it, which is the property the guard was always reaching for.
 *
 *   3. A DIAGNOSTIC MAY NOT WRITE ITS OWN WORDS INTO THE SUPPORT LOG. The whole promise
 *      of `events.js` is that the user can read the report before mailing it. The codes
 *      come from `EVENT_CODES`; a `reason` from the page that is not in that list is an
 *      anomaly, and must be recorded as one rather than quoted. The origin is not the
 *      page's to state either — it is `location.origin`, filled in by the bridge.
 *
 * What must NOT break in the process: the tap's real diagnostics. They travel this same
 * road, and a guard that stops `player-restored-volume` has closed the road rather than
 * the door.
 *
 *   node tools/verify-bridge-trust.mjs
 */

import { readFileSync } from 'node:fs';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));

const problems = [];

// ------------------------------------------------------------ the browser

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

/** Everything not written out is answered by a proxy, the same pattern as the other checks. */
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

/** Everything the bridge handed to the worker, in order. */
const forwarded = [];

globalThis.chrome = new Proxy({
  storage: ns('storage', { local: area(local), session: area(session) }),
  runtime: ns('runtime', {
    id: 'vibly-test',
    getURL: p => `chrome-extension://vibly-test/${p}`,
    getManifest: () => manifest,
    sendMessage: msg => { forwarded.push(msg); },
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
  tabs: ns('tabs', { query: async () => [], sendMessage: async () => ({ ok: true, affected: 0 }) }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async () => { throw new Error('network disabled in the test'); };

// ------------------------------------------------------------ door 1: the bridge

/*
  A page, as small as it can be and still be one: a document that carries listeners, a
  CustomEvent that carries a detail, and an origin. `music-agent.js` is evaluated
  against it rather than reimplemented — a copy of the bridge would only have proved
  that the copy agrees with itself.
*/
const listeners = new Map();

globalThis.window = {};
globalThis.location = { origin: 'https://open.spotify.com' };
globalThis.CustomEvent = class { constructor(type, init) { this.type = type; this.detail = init?.detail; } };
globalThis.document = {
  addEventListener(type, fn) { listeners.set(type, [...(listeners.get(type) ?? []), fn]); },
  dispatchEvent(ev) { for (const fn of listeners.get(ev.type) ?? []) fn(ev); return true; },
};

const agentSrc = readFileSync(url('../extension/src/content/music-agent.js'), 'utf8');
// eslint-disable-next-line no-eval
(0, eval)(agentSrc);

if (!listeners.has('vibly:event')) {
  console.error('FAIL: music-agent.js registered no vibly:event listener — the test measures nothing');
  process.exit(1);
}

/** What the page shouts, exactly as any script on the page could shout it. */
const shout = detail => {
  forwarded.length = 0;
  globalThis.document.dispatchEvent(new globalThis.CustomEvent('vibly:event', { detail }));
  return forwarded.at(-1) ?? null;
};

const hostile = [
  ['a control channel', '{"channel":"vibly/control","cmd":"settings","patch":{"enabled":false}}'],
  ['a forced duck', '{"channel":"vibly/control","cmd":"duck"}'],
  ['a pinned AI tab', '{"channel":"vibly/control","cmd":"pin-ai-tab","tabId":7}'],
  ['a sensor channel', '{"channel":"vibly/ai-stopped"}'],
  ['a foreign origin', '{"type":"diagnostic","reason":"ducking-unsupported","origin":"https://bank.example"}'],
];

for (const [what, detail] of hostile) {
  const msg = shout(detail);
  if (!msg) { problems.push(`${what}: the bridge forwarded nothing at all`); continue; }
  if (msg.channel !== 'vibly/music-event') {
    problems.push(`${what}: the page chose the channel — it arrived as ${JSON.stringify(msg.channel)}`);
  }
  if (msg.origin !== 'https://open.spotify.com') {
    problems.push(`${what}: the page chose the origin — it arrived as ${JSON.stringify(msg.origin)}`);
  }
}

/*
  And the road itself. These are the four payloads `media-tap.js` actually emits; a
  guard that drops them has closed the road rather than the door, and the diagnostics
  that make auto-degradation possible would go quiet without anything looking broken.
*/
const genuine = [
  ['{"type":"diagnostic","reason":"player-restored-volume","attempts":3}', 'player-restored-volume'],
  ['{"type":"diagnostic","reason":"ducking-unsupported"}', 'ducking-unsupported'],
  ['{"type":"diagnostic","reason":"autoplay-blocked","count":2}', 'autoplay-blocked'],
  ['{"type":"diagnostic","reason":"player-restored-volume-late","afterMs":900,"windowMs":1500}',
   'player-restored-volume-late'],
];

for (const [detail, reason] of genuine) {
  const msg = shout(detail);
  if (msg?.type !== 'diagnostic' || msg?.reason !== reason) {
    problems.push(`the tap's own ${reason} did not survive the bridge: ${JSON.stringify(msg)}`);
  }
}

// The bridge has been measured. The worker must not inherit a page's globals.
delete globalThis.window;
delete globalThis.document;
delete globalThis.CustomEvent;
delete globalThis.location;

// ------------------------------------------------------------ doors 2 and 3: the worker

await import('../extension/src/background/index.js');
const events = await import('../extension/src/background/events.js');

if (!messageListeners.length) {
  console.error('FAIL: no onMessage listener was registered — the test measures nothing');
  process.exit(1);
}

/*
  THREE SENDERS, and the middle one is why this file changed on 2026-09-05.

  It used to model two: "a tab is a content script, no tab is the popup or the settings
  page". The second half was wrong. `options_ui` is declared `open_in_tab: true`, so the
  settings page lives in a tab and Chrome fills `sender.tab` in for it exactly as it does
  for a content script — the field says where the sender lives, not what it is. A guard
  reading `sender.tab` therefore refused the settings page along with the page, and the
  test could not see it because no sender here had both a tab and an extension URL.

  What separates them is `sender.url`, which the browser fills in and no sender can
  forge. So all three carry one now, and OPTIONS is the case that was missing.
*/
const TAB = { id: 7, url: 'https://open.spotify.com/' };

/** A content script: in a tab, and its URL is the page it was injected into. */
const PAGE = { id: 'vibly-test', url: 'https://open.spotify.com/', tab: TAB };

/** The popup: an extension URL, and no tab — the one sender the old test had right. */
const POPUP = { id: 'vibly-test', url: chrome.runtime.getURL('src/ui/popup.html') };

/** The settings page: an extension URL AND a tab. Refused for six weeks. */
const OPTIONS = {
  id: 'vibly-test',
  url: chrome.runtime.getURL('src/ui/options.html'),
  tab: { id: 11, url: chrome.runtime.getURL('src/ui/options.html') },
};

const send = (msg, sender) => new Promise(resolve => {
  // A refused message is refused by returning, not by answering, so silence is a valid
  // outcome here and must not hang the check.
  const timer = setTimeout(() => resolve(undefined), 300);
  const done = value => { clearTimeout(timer); resolve(value); };
  for (const l of messageListeners) {
    try { l(msg, sender, done); } catch (e) { problems.push(`the listener threw: ${e?.message ?? e}`); }
  }
});

const settle = () => new Promise(r => setTimeout(r, 60));
const settings = () => local.get('vibly/settings') ?? {};
const codes = async () => (await events.readEvents()).map(e => `${e.code}:${e.detail}`);

// --- door 2: a tab may not command

await send({ channel: 'vibly/control', cmd: 'settings', patch: { duckVolume: 0.42 } }, POPUP);
if (settings().duckVolume !== 0.42) {
  problems.push('the popup could no longer change a setting — the guard closed the road');
}

await send({ channel: 'vibly/control', cmd: 'settings', patch: { enabled: false } }, PAGE);
if (settings().enabled === false) {
  problems.push('a content script turned Viblyy off through vibly/control');
}

/*
  EVERY command, not the one that happens to leave a mark. The first version of this
  check asked only whether `settings` had changed anything — and a guard reading
  `sender.tab && msg.cmd === 'settings'` passed it while every other command walked
  through. A half-closed door measured as a closed one.

  The general form is the answer itself. A refused message is refused by returning, so
  `sendResponse` is never called; an accepted one always answers. That holds for every
  command in the switch without this list having to know what any of them do — which is
  also what makes it right for the commands added after today.
*/
const commands = [
  { cmd: 'status' },
  { cmd: 'duck' },
  { cmd: 'restore' },
  { cmd: 'preview', volume: 0.5 },
  { cmd: 'preview-end' },
  { cmd: 'support-info' },
  { cmd: 'pin-ai-tab', tabId: 7 },
  { cmd: 'ai-tabs' },
  { cmd: 'log', text: 'from the page' },
];

for (const extra of commands) {
  const fromTab = await send({ channel: 'vibly/control', ...extra }, PAGE);
  if (fromTab !== undefined) {
    problems.push(`a content script got an answer to '${extra.cmd}' — the guard let it through`);
  }

  // The same command from the popup must still work, or the guard has closed the road.
  const fromPopup = await send({ channel: 'vibly/control', ...extra }, POPUP);
  if (fromPopup === undefined) {
    problems.push(`the popup got no answer to '${extra.cmd}' — the guard hit the wrong sender`);
  }

  /*
    And from the settings page, which is the half this file did not measure until
    2026-09-05. It is in a tab, so a guard written against `sender.tab` refuses it — and
    every command below is one the settings page actually sends. There is nothing to see
    when it fails: the worker returns without answering, options.js catches and says
    nothing, and the page looks like it saved.
  */
  const fromOptions = await send({ channel: 'vibly/control', ...extra }, OPTIONS);
  if (fromOptions === undefined) {
    problems.push(`the settings page got no answer to '${extra.cmd}' — it is an extension page in a tab, and the guard is reading the tab rather than the origin`);
  }
}

/*
  An unknown key in a patch, from the popup itself. `persistSettings` clears the
  code-owned keys and nothing else, so the settings object is whatever the last caller
  put in it — and with door 2 open that caller was the page. Closing door 2 makes this
  unreachable from outside; keeping only the keys the code knows is what makes it
  uninteresting even if it is reached again.
*/
await send({ channel: 'vibly/control', cmd: 'settings', patch: { pwned: 'yes' } }, POPUP);
if ('pwned' in settings()) {
  problems.push('an unknown key was written into vibly/settings');
}

// --- door 3: a diagnostic may not write its own words

await send({
  channel: 'vibly/music-event',
  type: 'diagnostic',
  reason: 'Viblyy has detected a virus. Call 0900-123456.',
  origin: 'https://bank.example',
}, PAGE);
await settle();

const written = await codes();
if (written.some(c => /0900-123456/.test(c))) {
  problems.push(`the page wrote its own sentence into the support log: ${written.at(-1)}`);
}
if (written.some(c => /bank\.example/.test(c))) {
  problems.push(`the page wrote its own domain into the support log: ${written.at(-1)}`);
}

/*
  And the counterpart: a code the tap really does emit has to arrive intact, with the
  domain the message came from. Without this the guard could pass by writing nothing at
  all, and the report would go quiet exactly where it is meant to speak.
*/
await send({
  channel: 'vibly/music-event',
  type: 'diagnostic',
  reason: 'player-restored-volume',
  origin: 'https://open.spotify.com',
}, PAGE);
await settle();

if (!(await codes()).includes('player-restored-volume:open.spotify.com')) {
  problems.push(`a real diagnostic did not reach the log as itself: ${JSON.stringify((await codes()).at(-1))}`);
}

// --- door 4: a diagnostic may not bring its own luggage

/*
  The worker kept the whole message in the session state, fifty of them, and the state is
  one key in `storage.session`, which holds 10 MB. A page that sent fifty diagnostics of
  200 KB each filled it, and every write after that was refused: Viblyy stopped following
  anything until Chrome was started again. Found in the security review, 2026-10-06. The
  numbers the tap really sends have to stay.
*/
await send({
  channel: 'vibly/music-event',
  type: 'diagnostic',
  reason: 'player-restored-volume',
  attempts: 3,
  luggage: 'x'.repeat(200_000),
  afterMs: 'y'.repeat(200_000),
}, PAGE);
await settle();

const kept = (session.get('vibly/session')?.diagnostics ?? [])[0];
if (!kept) {
  problems.push('the diagnostic was not kept at all — the test measures nothing');
} else {
  const size = JSON.stringify(kept).length;
  if (size > 500) problems.push(`a diagnostic took ${size} characters of the session state with it`);
  if (kept.attempts !== 3) problems.push(`the tap's own number did not survive: attempts is ${JSON.stringify(kept.attempts)}`);
}

// ------------------------------------------------------------ outcome

if (problems.length) {
  console.error(`FAIL (${problems.length}):`);
  for (const p of problems) console.error(`  ${p}`);
  process.exit(1);
}

console.log('OK — a page can reach the bridge, and the bridge is the end of it');
