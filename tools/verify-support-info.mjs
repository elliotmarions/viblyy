/**
 * Runs the real service worker and checks what a support report is allowed to contain.
 *
 * The report is the one thing in Viblyy that is built to leave the machine. Everything
 * else — the diagnostics it replaces, the console lines, the session state — stayed
 * local, and a mistake in it cost a confusing interface at worst. A mistake here is a
 * tab title in a stranger's inbox, and it is invisible from the inside: the blob still
 * looks tidy to whoever pastes it, and the person it names is not in the conversation.
 *
 * So the promise printed next to the button is measured rather than trusted. The tabs
 * below carry exactly what must never travel — titles that read like private documents,
 * URLs with a path and a query — and the payload is searched for them afterwards. It is
 * a substring search on the whole serialised payload, not a check of named fields: the
 * failure being guarded against is a future field carrying it along, and a field-by-field
 * test is blind to precisely that.
 *
 * The second half is the ring buffer. Twenty entries, oldest out, and it has to hold
 * under concurrent writes — a duck and a closing tab land in the same millisecond, and
 * a read-modify-write without a queue loses one of them. That loss is invisible until
 * someone reads a report months later and finds a gap where the explanation was.
 *
 *   node tools/verify-support-info.mjs
 */

import { readFileSync } from 'node:fs';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));

const problems = [];

/*
  The poison. Every string here is something a person would be dismayed to find in a
  mail they sent to a stranger: what they were reading, what they were asking, and a
  query parameter that in a real address is as good as an identifier.
*/
const SECRETS = [
  'Kvartalsrapport Q3 — ej offentlig',
  'my resignation letter — Claude',
  'session=SECRET-TOKEN',
  '/chat/9f3a-private',
  'playlist/37i9dQ',
];

const AI_TAB = {
  id: 11,
  url: 'https://claude.ai/chat/9f3a-private?session=SECRET-TOKEN',
  title: 'my resignation letter — Claude',
  active: true,
};
const MUSIC_TAB = {
  id: 33,
  url: 'https://open.spotify.com/playlist/37i9dQ?si=abc',
  title: 'Kvartalsrapport Q3 — ej offentlig',
  audible: true,
  active: false,
};

let openTabs = [AI_TAB, MUSIC_TAB];

// ------------------------------------------------------------ the service worker

const stores = { local: new Map(), session: new Map() };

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
const removedListeners = [];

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

const readJson = u => JSON.parse(readFileSync(new URL(u), 'utf8'));

globalThis.chrome = new Proxy({
  storage: ns('storage', { local: area(stores.local), session: area(stores.session) }),
  runtime: ns('runtime', {
    id: 'vibly-test',
    getURL: p => url(`../extension/${p}`).href,
    getManifest: () => manifest,
    onMessage: { addListener: l => messageListeners.push(l) },
    lastError: null,
  }),
  permissions: ns('permissions', {
    getAll: async () => ({ origins: manifest.host_permissions, permissions: [] }),
    contains: async () => false,
  }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    executeScript: async () => [],
  }),
  tabs: ns('tabs', {
    query: async q => {
      let out = [...openTabs];
      if (q?.audible) out = out.filter(t => t.audible);
      if (q?.active) out = out.filter(t => t.active);
      return out;
    },
    get: async id => {
      const tab = openTabs.find(t => t.id === id);
      if (!tab) throw new Error('no such tab');
      return tab;
    },
    sendMessage: async () => ({ ok: true, affected: 1, elements: [] }),
    onRemoved: { addListener: l => removedListeners.push(l) },
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  if (!String(u).startsWith('file:')) throw new Error('network disabled in the test');
  return { ok: true, json: async () => readJson(u) };
};

await import('../extension/src/background/index.js');
const events = await import('../extension/src/background/events.js');
const { EVENT_CODES } = events;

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
const settle = () => new Promise(r => setTimeout(r, 50));

// ------------------------------------------------- 1: a duck is counted and recorded

await control('duck');
await settle();

const afterDuck = await control('support-info');

if (afterDuck.ducks?.total !== 1) problems.push(`a duck left the total at ${afterDuck.ducks?.total}`);
if (afterDuck.ducks?.today !== 1) problems.push(`a duck left today's count at ${afterDuck.ducks?.today}`);
if (!afterDuck.ducks?.lastAt) problems.push('a duck left no timestamp behind');
if (!afterDuck.events?.some(e => e.code === 'duck')) {
  problems.push(`no duck in the log: ${JSON.stringify(afterDuck.events)}`);
}

await control('restore');
await settle();

const afterRestore = await control('support-info');
if (!afterRestore.events?.some(e => e.code === 'restore')) {
  problems.push('a restore left nothing in the log — a duck without one is the whole bug report');
}

// ------------------------------------------------- 2: the payload carries domains only

/*
  The report is generated with both tabs open, so every field that could reach for a
  title or a url has something to reach for.
*/
const info = await control('support-info');
const serialised = JSON.stringify(info);

for (const secret of SECRETS) {
  if (serialised.includes(secret)) {
    problems.push(`the payload carries "${secret}" — a report may contain domains, never titles or addresses`);
  }
}

// Not one full URL, whatever it points at. The check is deliberately blunt: a path is
// the thing that turns a domain into a record of what someone did.
const urls = serialised.match(/https?:\/\/[^"]+/g) ?? [];
if (urls.length) problems.push(`the payload contains ${urls.length} URL(s): ${urls.slice(0, 3).join(', ')}`);

// The music tab is named by its service and its host, which is the whole point of
// including it: "Spotify (open.spotify.com) — controllable" is actionable, a title is not.
const music = (info.music ?? [])[0];
if (!music) {
  problems.push('an audible tab we have permission for was not reported at all');
} else {
  if (music.host !== 'open.spotify.com') problems.push(`the music tab reported host "${music.host}"`);
  if (!music.controllable) problems.push('a tab we hold permission for was reported as not controllable');
  if ('title' in music || 'url' in music) {
    problems.push('the music entry carries a title or url field, which is one refactor away from being printed');
  }
}

// The AI tab is a label and nothing more — `listAiTabs()` hands out titles, and this is
// the seam where they have to be dropped.
if (!(info.aiTabs ?? []).includes('Claude')) {
  problems.push(`the open AI tab was not reported: ${JSON.stringify(info.aiTabs)}`);
}
if ((info.aiTabs ?? []).some(t => typeof t !== 'string')) {
  problems.push('an AI tab was reported as an object, which is how a title travels');
}

// Permissions as hosts, not as match patterns.
if ((info.granted ?? []).some(g => g.includes('*') || g.includes('/'))) {
  problems.push(`granted permissions were reported as patterns: ${info.granted.slice(0, 3).join(', ')}`);
}
if (!(info.granted ?? []).includes('claude.ai')) {
  problems.push('the granted list does not name a permission from the manifest');
}

// Detection reports observation, and must distinguish it from capability: the registry
// lists services this machine has never seen answer.
const claude = (info.detection ?? []).find(d => d.host === 'claude.ai');
const unseen = (info.detection ?? []).find(d => d.lastSeen == null);
if (!claude) problems.push('claude.ai is missing from the detection section');
if (!unseen) problems.push('every service claimed to have been seen — the section reports capability, not observation');
if ((info.detection ?? []).some(d => d.host.includes('/'))) {
  problems.push('a detection row carries a path, so a match pattern was printed rather than a domain');
}

/*
  The registry's three numbers. This payload is the only place any of them appear now
  that the settings page says nothing about the registry — so if they are wrong or
  missing, a stalled update is invisible everywhere.
*/
/*
  Read from the shipped file, not written here as 15. A literal turned this into a test
  of the registry's version number rather than of the report — it broke on the 2026-08-28
  bump for no reason, and the tempting fix is to edit the number, which teaches the next
  person that this assertion is noise. What is being claimed is that the report CARRIES
  the bundled version, and with no remote applied that the active one equals it.
*/
const BUNDLED_VERSION = JSON.parse(
  readFileSync(url('../extension/src/registry/providers.json'), 'utf8')).version;

if (info.registry?.bundled !== BUNDLED_VERSION) {
  problems.push(`the bundled registry is v${BUNDLED_VERSION} and the report says ${info.registry?.bundled}`);
}
if (info.registry?.active !== BUNDLED_VERSION) {
  problems.push(`no remote was applied, so the active version should be v${BUNDLED_VERSION}, ` +
                `not ${info.registry?.active}`);
}
if ('url' in (info.registry ?? {})) {
  problems.push('the report carries the registry URL; it is a constant in the source, not state worth reporting');
}

// ------------------------------------------------- 3: a closed tab explains itself later

removedListeners.forEach(l => l(MUSIC_TAB.id));
await control('duck');           // so the tab is on the ducked list when it goes
await settle();
openTabs = [AI_TAB];
for (const l of removedListeners) await l(MUSIC_TAB.id);
await settle();

const afterClose = await control('support-info');
if (!afterClose.events?.some(e => e.code === 'music-tab-lost')) {
  problems.push('closing a ducked music tab left nothing in the log');
}
if (afterClose.events?.some(e => String(e.detail).includes('/'))) {
  problems.push('an event detail carries a path');
}

/*
  Every code that appeared came from the documented vocabulary. The list in events.js is
  the answer to "what can turn up in a report", and a code invented at a call site would
  make that list a lie — quietly, since an unfamiliar word in a blob looks like data.
*/
for (const e of afterClose.events ?? []) {
  if (!EVENT_CODES.includes(e.code)) {
    problems.push(`the log carries "${e.code}", which EVENT_CODES does not document`);
  }
}

// ------------------------------------------------- 4: twenty, and the oldest falls out

/*
  Written straight at the module rather than through the worker: what is measured is the
  buffer, and twenty-five ducks would measure the duck path a fourth time. They are fired
  without awaiting on purpose — that is how the worker calls it, and the queue inside
  `note()` is the thing under test.
*/
const before = (await events.readEvents()).length;
for (let i = 0; i < 25; i++) events.note('duck', `probe-${i}`);
await settle();

const log = await events.readEvents();
if (log.length !== 20) problems.push(`the ring buffer holds ${log.length} entries, not 20`);
if (log.some(e => e.detail === 'probe-4')) {
  problems.push('an entry that should have fallen out of the window is still there');
}
if (log[log.length - 1]?.detail !== 'probe-24') {
  problems.push(`the newest entry is "${log[log.length - 1]?.detail}", so writes are being lost or reordered`);
}
if (before && log.some(e => e.detail === 'tab closed')) {
  problems.push('the oldest entries survived 25 newer ones');
}

// A detail long enough to be a sentence is cut: the cap is what keeps a future caller's
// mistake from turning into a leak.
events.note('duck', 'x'.repeat(500));
await settle();
const long = (await events.readEvents()).at(-1);
if ((long?.detail ?? '').length > 60) problems.push(`a detail of ${long.detail.length} characters was stored uncut`);

// ------------------------------------------------------------ outcome

if (problems.length) {
  console.error(`FAIL (${problems.length}):`);
  for (const p of problems) console.error(`  ${p}`);
  process.exit(1);
}

console.log('OK — the report carries domains only, and the log holds the last 20');
