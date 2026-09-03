/**
 * Vibly — the bridge to the desktop app (step 4).
 *
 * Music played in an *application* — the Spotify desktop app, foobar, VLC — can only
 * be reached by the Windows app. This module is the sensor's end of that transport.
 *
 * The worker falls asleep after 30 seconds without activity, but traffic on a
 * WebSocket has counted as activity since Chrome 116, and the manifest requires
 * exactly 116. The ping every twenty seconds therefore keeps both the connection and
 * the worker alive. If the worker sleeps anyway — which it does as soon as the app
 * isn't running and there is no connection — the alarm picks the thread back up.
 */

import { desktopAvailable } from './registry.js';

const KEY = 'vibly/desktop';

/** The same range, in the same order, as `LinkServer.Ports` in the app. */
const PORTS = [8393, 8394, 8395, 8396, 8397];

/**
 * Covered by the wildcard in `optional_host_permissions` and requested only when the
 * user connects the desktop app. Putting it in the manifest would have produced an
 * install warning for a feature most people never turn on.
 */
export const LOOPBACK_ORIGIN = 'http://127.0.0.1/*';

const PING_MS = 20_000;
const REPLY_TIMEOUT_MS = 5_000;
const RETRY_ALARM = 'vibly/desktop-retry';
const BACKOFF_MS = [1_000, 3_000, 10_000, 30_000, 60_000];

/** How often a retry may sweep the whole range instead of just the remembered port. */
const SWEEP_EVERY = 5;

// Module variables, so gone when the worker sleeps — and that is right here. A dead
// worker has no socket, so there is no state worth saving: everything needed to come
// back lives in storage.
let socket = null;
let activePort = null;
let connecting = false;
let attempts = 0;
let lastError = null;
let nextId = 1;
let pingTimer = null;
let retryTimer = null;
const pending = new Map();

// ------------------------------------------------------------ settings

async function config() {
  const stored = await chrome.storage.local.get(KEY);
  return { enabled: false, token: '', ...(stored[KEY] ?? {}) };
}

async function saveConfig(patch) {
  const next = { ...(await config()), ...patch };
  await chrome.storage.local.set({ [KEY]: next });
  return next;
}

// ------------------------------------------------------------ connection

/**
 * Which ports a retry may try, and in what order.
 *
 * Last working port first. Chrome logs every failed WebSocket as a red error in the
 * console, regardless of us handling it, so a blind sweep through the whole range
 * costs five lines of noise every time the app is down.
 *
 * Remembering the port wasn't enough: it only helps when the app answers. If it is
 * down the range was swept anyway, on every retry, forever — five red lines a minute
 * once the backoff hit its ceiling, in a situation the code itself calls normal. Real
 * errors drown in that. Hence only the remembered port between sweeps: the app takes
 * the lowest free port, so it stays put between runs unless something else claimed it.
 *
 * The price is that a port that *has* moved isn't found until the next sweep, which
 * with the backoff at its ceiling is about five minutes. That applies only to the
 * move — if the app starts on its usual port we connect within a minute as before.
 *
 * Without a remembered port every round sweeps. That is deliberate: with nothing to
 * guess at there is no noise to save, and a fresh installation should find the app
 * straight away.
 *
 * Exported so the cadence can be tested against this code rather than against a copy
 * of it — see `tools/verify-sweep-cadence.mjs`.
 */
export function portOrder(attempts, remembered) {
  if (!remembered) return PORTS;
  const sweep = attempts % SWEEP_EVERY === 0;
  return sweep ? [remembered, ...PORTS.filter(p => p !== remembered)] : [remembered];
}

/**
 * Tries the ports in turn. The server takes the first free port in the same range, so
 * a hit normally comes on the first attempt — but only normally.
 */
async function connect() {
  if (connecting || socket) return;

  // The guard must be set in the same tick it was read. Placed after the await below,
  // two calls both got past it — the worker start and the overdue retry alarm fire in
  // the same moment — and each opened its own socket.
  connecting = true;

  try {
    // The registry turns off the whole transport, not just the interface. Hiding the
    // pairing box but letting connect() run on would be the worst of both worlds:
    // anyone already paired gets the port sweep and five red ERR_CONNECTION_REFUSED
    // per attempt, with no button to turn them off. No scheduleRetry() here — there
    // is nothing to come back to until the field changes, and the next registry fetch
    // wakes the worker anyway.
    if (!await desktopAvailable()) {
      lastError = 'disabled-in-registry';
      return;
    }

    const cfg = await config();
    if (!cfg.enabled) return;
    if (!cfg.token) { lastError = 'no-token'; return; }

    if (!await chrome.permissions.contains({ origins: [LOOPBACK_ORIGIN] })) {
      lastError = 'no-loopback-permission';
      return;
    }

    lastError = null;

    const remembered = Number(cfg.port) || null;

    for (const port of portOrder(attempts, remembered)) {
      if (await tryPort(port, cfg.token)) {
        attempts = 0;
        if (port !== remembered) await saveConfig({ port });
        log(`connected to the app on port ${port}`);
        return;
      }
      // A bad token is an answer, not silence: the app is there and says no. Carrying
      // on through the ports would only have produced the same no five times.
      if (lastError === 'bad-token') break;
    }
    lastError ??= 'no-answer';
    scheduleRetry();
  } finally {
    connecting = false;
  }
}

function tryPort(port, token) {
  return new Promise(resolve => {
    let ws;
    try {
      ws = new WebSocket(`ws://127.0.0.1:${port}/vibly`);
    } catch (e) {
      lastError = String(e?.message ?? e);
      resolve(false);
      return;
    }

    let settled = false;
    const timer = setTimeout(() => finish(false), REPLY_TIMEOUT_MS);

    function finish(ok) {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      if (!ok) close(ws);
      resolve(ok);
    }

    ws.addEventListener('open', () => {
      send(ws, {
        type: 'hello',
        token,
        client: 'chrome-extension',
        version: chrome.runtime.getManifest().version,
      });
    });

    ws.addEventListener('message', event => {
      const msg = parse(event.data);
      if (!msg) return;

      if (settled) { handle(msg); return; }

      if (msg.type === 'welcome') {
        adopt(ws, port);
        finish(true);
      } else if (msg.type === 'error') {
        lastError = msg.code ?? 'unknown-error';
        finish(false);
      }
    });

    // A closed port gives 'error' immediately. That is expected during the port scan
    // and must not sound like a failure in the log.
    ws.addEventListener('error', () => finish(false));

    ws.addEventListener('close', () => {
      if (socket === ws) drop('connection-closed');
      finish(false);
    });
  });
}

function adopt(ws, port) {
  // Belt to the guard's braces. If a second socket does get here, the old one must
  // not stay open at the app — it counts as a connected sensor and shows up in
  // `clients` forever.
  if (socket && socket !== ws) close(socket);

  socket = ws;
  activePort = port;
  lastError = null;

  chrome.alarms.clear(RETRY_ALARM);
  clearInterval(pingTimer);
  pingTimer = setInterval(() => { request({ type: 'ping' }); }, PING_MS);
}

function drop(reason) {
  socket = null;
  activePort = null;
  lastError = reason;

  clearInterval(pingTimer);
  pingTimer = null;

  for (const resolve of pending.values()) resolve(null);
  pending.clear();

  log(`disconnected: ${reason}`);
  scheduleRetry();
}

/** The delay before retry number `attempts`, in milliseconds. */
export function retryDelayMs(attempts) {
  return BACKOFF_MS[Math.min(attempts, BACKOFF_MS.length - 1)];
}

/**
 * Two clocks with different jobs. The timer handles fast cases — the app restarted,
 * the port moved — for as long as the worker lives. The alarm is the backstop: its
 * minimum interval is one minute, but it is the only one that survives the worker
 * falling asleep.
 */
function scheduleRetry() {
  // Post-increment on purpose: the delay is computed from the old value, the alarm
  // below from the new one. Merging them would have shifted the backoff by one step.
  const delay = retryDelayMs(attempts++);

  clearTimeout(retryTimer);
  retryTimer = setTimeout(() => { connect().catch(e => log('reconnect failed', e)); }, delay);

  // The alarm's interval grows with the number of failures, just like the timer's. An
  // enabled connection while the app is off is a normal state — it must not wake the
  // worker every minute for hours. One minute is the floor; you cannot ask for less.
  chrome.alarms.create(RETRY_ALARM, { delayInMinutes: Math.min(5, Math.max(1, attempts - 3)) });
}

function close(ws) {
  try { ws.close(); } catch { /* already closed */ }
}

function send(ws, payload) {
  try {
    ws.send(JSON.stringify(payload));
    return true;
  } catch (e) {
    lastError = String(e?.message ?? e);
    return false;
  }
}

function parse(data) {
  if (typeof data !== 'string') return null;
  try { return JSON.parse(data); } catch { return null; }
}

function handle(msg) {
  const resolve = msg?.id != null ? pending.get(msg.id) : null;
  if (!resolve) return;
  pending.delete(msg.id);
  resolve(msg);
}

/**
 * Sends and waits for the reply carrying the same id. If no reply arrives we resolve
 * null instead of throwing: a desktop app that doesn't answer must never stop the
 * music in the browser from being turned down.
 */
function request(payload) {
  if (!socket) return Promise.resolve(null);

  const id = nextId++;
  if (!send(socket, { ...payload, id })) {
    drop('send-failed');
    return Promise.resolve(null);
  }

  return new Promise(resolve => {
    const timer = setTimeout(() => { pending.delete(id); resolve(null); }, REPLY_TIMEOUT_MS);
    pending.set(id, msg => { clearTimeout(timer); resolve(msg); });
  });
}

// ------------------------------------------------------------ public

export function initDesktopLink() {
  chrome.alarms.onAlarm.addListener(alarm => {
    if (alarm.name === RETRY_ALARM) connect().catch(e => log('reconnect failed', e));
  });

  // If loopback access is removed, we are no longer allowed to hold the connection.
  chrome.permissions.onRemoved.addListener(({ origins }) => {
    if (origins?.includes(LOOPBACK_ORIGIN) && socket) close(socket);
  });

  connect().catch(e => log('could not connect', e));
}

/** Cheap and synchronous — for log lines that would otherwise lie about what Vibly just did. */
export function desktopConnected() {
  return Boolean(socket);
}

export function desktopDuck({ volume, fadeMs }) {
  return request({ type: 'duck', volume, fadeMs });
}

export function desktopRestore({ fadeMs }) {
  return request({ type: 'restore', fadeMs });
}

/**
 * Pause mode on the desktop. No fade — a pause is a pause, and SMTC has no volume to
 * glide with. The app pauses only what was playing when the command arrived, and
 * `resume` only touches what the app paused itself.
 */
export function desktopPause() {
  return request({ type: 'pause' });
}

export function desktopResume() {
  return request({ type: 'resume' });
}

export async function enableDesktop(token) {
  // The interface is hidden when the field is false, so this is the belt to those
  // braces: the command travels over runtime messages and must not be reachable
  // around the UI.
  if (!await desktopAvailable()) {
    lastError = 'disabled-in-registry';
    return desktopInfo();
  }

  await saveConfig({ enabled: true, token: token.trim() });
  attempts = 0;

  /*
    LET GO OF THE OLD SOCKET HERE, not when its close event arrives.

    `close()` calls `ws.close()`, and a WebSocket closes asynchronously — the event comes
    in a later task. So without these two lines `socket` was still set on the next line,
    and `connect()` begins with `if (connecting || socket) return`. It returned having
    done nothing: the new token was saved, no connection was made with it, and the
    `desktopInfo()` below asked `status` over the socket being torn down. The settings
    page was answered about the session it had just replaced.

    First-time pairing was never affected — `socket` is null then — which is why this
    only ever showed up when someone paired again over a live connection.

    Nulling it also stops the old socket's close event from calling `drop()`, since drop
    fires only `if (socket === ws)`. Otherwise a connection we replaced on purpose would
    schedule a retry against itself. `disableDesktop` does exactly this, three lines
    down, and did from the start.
  */
  if (socket) close(socket);
  socket = null;
  activePort = null;

  await connect();
  return desktopInfo();
}

export async function disableDesktop() {
  await saveConfig({ enabled: false });
  clearTimeout(retryTimer);
  chrome.alarms.clear(RETRY_ALARM);
  if (socket) close(socket);
  socket = null;
  activePort = null;
  lastError = null;
  return desktopInfo();
}

export async function desktopInfo() {
  const cfg = await config();
  const status = socket ? await request({ type: 'status' }) : null;

  return {
    // The interface reads the same truth the transport does, through a call it was
    // making anyway. Letting the settings page look up the registry on its own would
    // have given two routes to the same field, and they can drift apart.
    available: await desktopAvailable(),
    enabled: cfg.enabled,
    hasToken: Boolean(cfg.token),
    connected: Boolean(socket),
    port: activePort,
    error: socket ? null : lastError,
    // Only what is actually audible, and never browsers — those we control from
    // inside the page, and listing them here would look like the app intends to
    // touch them.
    sources: (status?.sources ?? []).filter(s => s.playing && !s.browser),
  };
}

function log(...a) { console.log('[Vibly/desktop]', ...a); }
