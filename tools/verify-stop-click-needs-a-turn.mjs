/**
 * Viblyy — a click on a stop button ends a turn only where a turn is running.
 *
 * The sensor reports `vibly/ai-stopped` for a click on any button whose label, test id or
 * title holds the word stop, stoppa, avbryt or cancel (ai-sensor.js, `onClick`). That is
 * the stop button — and every "Cancel" in every dialog on the same site: renaming a
 * conversation, deleting one, closing settings, abandoning an upload.
 *
 * `noteAborted` asked whether a turn was running only for the NETWORK's abort; the click
 * was taken at its word. So a Cancel in a dialog, hours after the last answer, was carried
 * out as "the user pressed stop": the music went down with no grace period and stayed
 * down until the next send. The sensor's own comment describes exactly this for the music
 * sites ("they are in every other dialog") and closed it there by asking whether the tab
 * is an AI tab at all; on the AI tabs themselves it was still open. Found reading the
 * code, 2026-10-07, and reproduced before the fix.
 *
 * A turn is running when a request or the stop button is in the tab's books, or when a
 * send was just reported and nothing has confirmed it yet — the stop pressed in the first
 * second, before the request has left. Each is measured, with the click that has neither.
 *
 *   node tools/verify-stop-click-needs-a-turn.mjs
 */

import { readFileSync } from 'node:fs';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const registryText = readFileSync(url('../extension/src/registry/providers.json'), 'utf8');

const TAB = 1;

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

const TABS = { [TAB]: { id: TAB, url: 'https://claude.ai/code/session', title: 'Code', active: true } };

globalThis.chrome = new Proxy({
  storage: ns('storage', { local: area(local), session: area(session) }),
  runtime: ns('runtime', {
    id: 'vibly-test',
    getURL: p => `chrome-extension://vibly-test/${p}`,
    getManifest: () => manifest,
    lastError: null,
  }),
  permissions: ns('permissions', {
    getAll: async () => ({ origins: manifest.host_permissions, permissions: [] }),
    contains: async () => true,
  }),
  tabs: ns('tabs', {
    query: async q => Object.values(TABS).filter(t => (q?.active ? t.active : true)),
    get: async id => TABS[id] ?? (() => { throw new Error('no such tab'); })(),
  }),
}, {
  get(target, prop) {
    if (prop in target) return target[prop];
    return autoStub(String(prop));
  },
});

globalThis.fetch = async address => {
  if (String(address).endsWith('src/registry/providers.json')) {
    return { ok: true, json: async () => JSON.parse(registryText) };
  }
  throw new Error('network disabled in the test');
};

const log = console.log;
console.log = () => {};

const detector = await import('../extension/src/background/ai-detector.js');

let idles = [];
detector.initAiDetection({ onIdle: e => { idles.push(e.signal); } });

function arrange() {
  session.clear();
  idles = [];
}

const stopped = () => idles.includes('abort-dom');
const problems = [];

// ------------------------------------------------------------ no turn at all
{
  arrange();
  // The tab has to control the music, or rule 5 refuses the stop before the question
  // this measures is ever asked, and the test would pass against any code.
  await detector.setPinnedAiTab(TAB);
  await detector.noteAborted(TAB, 'dom', 'claude-code');
  if (stopped()) {
    problems.push('a click on a stop/cancel button with no turn running was carried out as a stop — the music goes down');
  }
}

// ------------------------------------------------------------ a turn that has already ended
{
  arrange();
  await detector.noteDomGenerating(TAB, 'claude-code');
  await detector.noteDomIdle(TAB, 'claude-code');
  idles = [];

  await detector.noteAborted(TAB, 'dom', 'claude-code');
  if (stopped()) problems.push('a click after the turn had ended was carried out as a stop');
}

// ------------------------------------------------------------ the stop button, mid-turn
{
  arrange();
  await detector.noteDomGenerating(TAB, 'claude-code');

  await detector.noteAborted(TAB, 'dom', 'claude-code');
  if (!stopped()) problems.push('the stop button pressed while the turn was running did not end the turn');
}

// ------------------------------------------------------------ the stop button, before anything confirmed the send
{
  arrange();
  await detector.noteUserSent(TAB, 0, 'claude-code');

  await detector.noteAborted(TAB, 'dom', 'claude-code');
  if (!stopped()) problems.push('the stop button pressed right after a send, before the turn was confirmed, did not end it');
}

// ------------------------------------------------------------ one stop, one duck
{
  arrange();
  await detector.noteDomGenerating(TAB, 'claude-code');
  await detector.noteAborted(TAB, 'dom', 'claude-code');
  await detector.noteAborted(TAB, 'dom', 'claude-code');
  if (idles.filter(s => s === 'abort-dom').length !== 1) {
    problems.push(`two clicks on the stop button ended the turn ${idles.filter(s => s === 'abort-dom').length} times`);
  }
}

console.log = log;

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}

console.log('OK — a stop click ends a turn that is running, and nothing else');
console.log('     no turn and an ended turn are left alone; mid-turn and just-sent both stop, once');
