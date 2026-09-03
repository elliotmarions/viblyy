/**
 * Vibly — pairing again, over a connection that is already up.
 *
 * `enableDesktop` saves the new token, closes the old socket and calls `connect()`.
 * Three lines, and the middle one does not do what the third one assumes:
 *
 *     if (socket) close(socket);
 *     await connect();
 *
 * `close()` calls `ws.close()`, and a WebSocket closes ASYNCHRONOUSLY — the close event
 * arrives in a later task. So `socket` is still set on the very next line, and
 * `connect()` begins with `if (connecting || socket) return;`. It returns without doing
 * anything at all.
 *
 * What the user sees is the settings page answering with the OLD connection: the
 * `desktopInfo()` that `enableDesktop` returns asks `request({type:'status'})` over the
 * socket being torn down, so the page reports connected — about a session that is
 * closing, under the token they just replaced. The new token is picked up a second or
 * more later, by the retry backoff, if the close event's `drop()` gets there.
 *
 * FIRST-TIME PAIRING IS FINE, which is why this survived: `socket` is null then, the
 * close is skipped, and `connect()` runs properly. It bites only when someone pairs
 * again over a live connection — a moved token, a re-paste, a second machine's token
 * entered by mistake and then corrected.
 *
 * `disableDesktop`, three lines further down, does the same close and then writes
 * `socket = null` itself. That is the asymmetry: the same knowledge, applied in one of
 * the two places that need it. Nulling it here also keeps the old socket's close event
 * from calling `drop()` — `drop` fires only `if (socket === ws)` — so no stray retry is
 * scheduled against the connection we replaced on purpose.
 *
 *   node tools/verify-desktop-repair.mjs
 */

import { readFileSync } from 'node:fs';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));

const problems = [];

// ------------------------------------------------------------ a desktop app

/** Every socket the extension opened, in order, with the hello it sent. */
const sockets = [];

class FakeSocket {
  constructor(address) {
    this.address = address;
    this.readyState = 0;
    this.sent = [];
    this.listeners = new Map();
    sockets.push(this);
    // The app answers on the next task, the way a real one would.
    setTimeout(() => {
      this.readyState = 1;
      this.emit('open', {});
    }, 0);
  }

  addEventListener(type, fn) { this.listeners.set(type, [...(this.listeners.get(type) ?? []), fn]); }

  emit(type, ev) { for (const fn of this.listeners.get(type) ?? []) fn(ev); }

  send(raw) {
    const msg = JSON.parse(raw);
    this.sent.push(msg);
    if (msg.type === 'hello') {
      this.token = msg.token;
      setTimeout(() => this.emit('message', { data: JSON.stringify({ type: 'welcome' }) }), 0);
    }
    if (msg.type === 'status') {
      setTimeout(() => this.emit('message', { data: JSON.stringify({ id: msg.id, sources: [] }) }), 0);
    }
  }

  close() {
    if (this.readyState === 3) return;
    this.readyState = 3;
    this.closed = true;
    // Asynchronously, which is the whole point of the measurement.
    setTimeout(() => this.emit('close', {}), 0);
  }
}

globalThis.WebSocket = FakeSocket;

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
    onMessage: { addListener() {} },
    lastError: null,
  }),
  permissions: ns('permissions', {
    getAll: async () => ({ origins: [...manifest.host_permissions], permissions: [] }),
    contains: async () => true,          // loopback is granted
  }),
  alarms: ns('alarms', { create() {}, clear() {}, onAlarm: { addListener() {} } }),
  tabs: ns('tabs', { query: async () => [], sendMessage: async () => ({ ok: true }) }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

/*
  The bundled registry ships with `desktop.available: false` — the app is not downloadable
  yet, and the field is what keeps the transport off. The test turns it on, because what
  is being measured is what happens once it IS on.
*/
globalThis.fetch = async u => {
  if (!String(u).startsWith('file:')) throw new Error('network disabled in the test');
  const data = JSON.parse(readFileSync(new URL(u), 'utf8'));
  if (data.desktop) data.desktop.available = true;
  return { ok: true, json: async () => data };
};

const link = await import('../extension/src/background/desktop-link.js');

const wait = ms => new Promise(r => setTimeout(r, ms));

// ------------------------------------------------------------ 1: the first pairing

const first = await link.enableDesktop('token-one');
await wait(50);

if (!first.connected) {
  problems.push(`the first pairing did not connect: ${JSON.stringify(first)}`);
}
if (sockets.length !== 1) {
  problems.push(`the first pairing opened ${sockets.length} socket(s), expected 1`);
}
if (sockets[0]?.token !== 'token-one') {
  problems.push(`the first socket said hello with ${JSON.stringify(sockets[0]?.token)}`);
}

// ------------------------------------------------------------ 2: pairing again

/*
  The token is replaced while the connection is up. By the time `enableDesktop` returns,
  a socket carrying the NEW token has to exist — not a retry scheduled a second out, and
  not an answer describing the old one.
*/
const opened = sockets.length;
const again = await link.enableDesktop('token-two');

const fresh = sockets.slice(opened);
if (!fresh.length) {
  problems.push('pairing again opened no new socket — connect() returned on the socket it had just closed');
} else if (fresh.at(-1).token !== 'token-two') {
  problems.push(`the new socket said hello with ${JSON.stringify(fresh.at(-1).token)}, not token-two`);
}

if (!sockets[0].closed) {
  problems.push('the old socket was left open');
}

await wait(50);

if (!again.connected) {
  problems.push(`pairing again reported ${JSON.stringify({ connected: again.connected, error: again.error })}`);
}

// ------------------------------------------------------------ 3: and it is the new one

// The reply the old socket would have answered must not be what the page is told about.
const live = await link.desktopInfo();
if (!live.connected) problems.push('the connection was not live after pairing again');

if (sockets.filter(s => !s.closed).length !== 1) {
  problems.push(`${sockets.filter(s => !s.closed).length} sockets are still open, expected exactly 1`);
}

// ------------------------------------------------------------ outcome

/*
  Torn down deliberately, and it is worth a line: a live connection means `adopt` has a
  twenty-second `setInterval` running, and that alone keeps node from exiting. Before the
  fix the socket always ended up closed, so the process fell off the end on its own —
  the tidy-up became necessary at the moment the code started working.
*/
await link.disableDesktop();

if (problems.length) {
  console.error(`FAIL (${problems.length}):`);
  for (const p of problems) console.error(`  ${p}`);
  process.exit(1);
}

console.log('OK — pairing again replaces the connection instead of talking to the old one');
process.exit(0);
