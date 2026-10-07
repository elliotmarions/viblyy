/**
 * What a fetched registry has to satisfy before it is allowed to replace the one in use.
 *
 * The registry is the only part of Viblyy that arrives from the network after
 * installation. It carries no code — match patterns and selectors, nothing executable —
 * but it decides which sites Viblyy watches, and the file is served from a host that is
 * not the browser and not the user. Everything here is about what happens when that
 * file is wrong, stale, or hostile.
 *
 * Four rules, and the third is the one that makes the whole arrangement tolerable:
 *
 *   1. It parses, and has the shape the code reads. A file that validates halfway is
 *      the dangerous one — it applies, and then a pattern that isn't there turns off
 *      detection for a service that worked yesterday.
 *   2. Its version is higher than the active one. Never a downgrade: an installation
 *      must not be walkable back onto an older set of patterns. And never more than a
 *      thousand ahead of the bundled one: the highest version wins, so a version nothing
 *      can follow would be a registry nothing can replace.
 *   3. EVERY DOMAIN IN IT IS ALREADY GRANTED. A registry may never widen Viblyy's reach.
 *      Without this, whoever serves the file chooses which sites the extension gets
 *      access to, and the user's answer — given once per service on the settings page —
 *      would be worth nothing. A new service stays inert until the person adds the
 *      domain themselves.
 *   4. On any failure: keep what is in use, write `registry-update-failed` to the event
 *      buffer, and say nothing to the user. There is no failure here they can act on,
 *      and the bundled file is always the floor to fall back to.
 *
 * The check runs on an alarm, at install and at browser start. There is no button and
 * no indicator, so nothing in the interface would ever show that this went wrong — which
 * is exactly why it is measured here instead.
 *
 *   node tools/verify-registry-guard.mjs
 */

import { readFileSync } from 'node:fs';

const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const BUNDLED = JSON.parse(readFileSync(url('../extension/src/registry/providers.json'), 'utf8'));

const problems = [];

/* Everything the manifest ships with, which is what "already granted" means here. */
const GRANTED = new Set(manifest.host_permissions);

// ------------------------------------------------------------ the browser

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

/** What the alarm listener was registered with, so a check can be fired on demand. */
const alarmListeners = [];

/* The served file, swapped per scenario. `null` means the fetch itself fails. */
let served = null;

globalThis.chrome = new Proxy({
  storage: ns('storage', { local: area(stores.local), session: area(stores.session) }),
  runtime: ns('runtime', {
    id: 'vibly-test',
    getURL: p => url(`../extension/${p}`).href,
    getManifest: () => manifest,
    onMessage: { addListener() {} },
    onInstalled: { addListener() {} },
    onStartup: { addListener() {} },
    lastError: null,
  }),
  permissions: ns('permissions', {
    getAll: async () => ({ origins: [...GRANTED], permissions: [] }),
    // The real question the guard asks, answered the way Chrome answers it: is this
    // host inside something we already hold?
    contains: async ({ origins = [] }) => origins.every(o => GRANTED.has(o)),
  }),
  alarms: ns('alarms', {
    create() {},
    onAlarm: { addListener: l => alarmListeners.push(l) },
  }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    executeScript: async () => [],
  }),
  tabs: ns('tabs', { query: async () => [], sendMessage: async () => ({ ok: true }) }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  // The bundled file is read through the same call, and it must keep working however
  // badly the remote one is behaving.
  if (String(u).startsWith('file:')) {
    return { ok: true, json: async () => JSON.parse(readFileSync(new URL(u), 'utf8')) };
  }
  if (served === null) throw new Error('net::ERR_INTERNET_DISCONNECTED');
  if (typeof served === 'number') return { ok: false, status: served };
  return { ok: true, json: async () => served };
};

const registry = await import('../extension/src/background/registry.js');
const events = await import('../extension/src/background/events.js');

registry.initRegistryUpdates();
if (!alarmListeners.length) {
  console.error('FAIL: no alarm listener was registered — nothing would ever check');
  process.exit(1);
}

const settle = () => new Promise(r => setTimeout(r, 60));

/** Fires the twelve-hourly alarm and waits for the round to finish. */
async function check(file) {
  served = file;
  for (const l of alarmListeners) await l({ name: 'vibly/registry-refresh' });
  await settle();
}

const activeVersion = async () => (await registry.registryInfo()).active;
const lastFailure = async () => (await events.readEvents()).filter(e => e.code === 'registry-update-failed').at(-1);
const failureCount = async () => (await events.readEvents()).filter(e => e.code === 'registry-update-failed').length;
const applied = async () => (await events.readEvents()).filter(e => e.code === 'registry-updated');

/** A file that is valid in every way and reaches only domains the manifest ships with. */
const good = (version, extra = {}) => ({
  ...structuredClone(BUNDLED),
  version,
  ...extra,
});

// ------------------------------------------------- 0a: the bundled file must not be shadowed

/*
  THE REMOTE FILE CAN HIDE A CHANGE MADE TO THE BUNDLED ONE, AND IT DID.

  `getRegistry()` prefers the cached remote whenever `stored.version > bundled.version`.
  So on 2026-08-28, with the remote published at 16 and the bundle sitting at 15,
  cowork's newly measured `dom.answerText` was written into a file the extension was no
  longer reading. Nothing failed. The registry was valid, the update chain was healthy,
  the field simply was not there — and `duckAt: on-response-start` went on ducking off
  the stop button as if the measurement had never been taken.

  It cost a full round trip to find, and the trace line that found it said
  `dom-stopbutton` where it should have said `dom-answer-text`. Reading the code could
  not have found it: both files were correct on their own.

  The invariant is one comparison. A change to the bundled registry only reaches anyone
  if its version is at least as high as whatever has been published — equal is enough,
  since the remote is applied only when strictly greater.

  LAST_PUBLISHED used to be bookkeeping, raised BY HAND whenever vibly-registry was
  published, on the reasoning that publishing is a deliberate act and the alternative was a
  test reaching the network. The reasoning was sound and the number still rotted: it sat at
  28 while the bundle moved to 34, so for six versions this compared against a fact nobody
  had refreshed. A hand-maintained copy of something that already exists is the same bug
  this whole block is about, one level up.

  Since the registry moved to viblyy.com on 2026-09-14 the published file is `site/providers.json`
  in this repository, so the number can be READ rather than remembered — offline, with no
  network, which is what made the hand-maintained version necessary in the first place.

  What is deployed can still lag what is committed; that gap is measured over the network by
  `check-published-registry.mjs`, which is the right place for it.
*/
const LAST_PUBLISHED = JSON.parse(readFileSync(url('../site/providers.json'), 'utf8')).version;

if (BUNDLED.version < LAST_PUBLISHED) {
  problems.push(
    `the bundled registry is v${BUNDLED.version} and v${LAST_PUBLISHED} has been published — ` +
    'the remote copy wins, and every change made here is invisible to the extension');
}

// ------------------------------------------------- 0: the bundled file is the floor

if (await activeVersion() !== BUNDLED.version) {
  problems.push(`before any check the active version is ${await activeVersion()}, not the bundled ${BUNDLED.version}`);
}

// ------------------------------------------------- 1: offline changes nothing, quietly

await check(null);
if (await activeVersion() !== BUNDLED.version) problems.push('a failed fetch changed the active registry');
if (!/fetched/i.test((await lastFailure())?.detail ?? '')) {
  problems.push(`an unreachable host was not recorded: ${JSON.stringify(await lastFailure())}`);
}

await check(503);
if (await activeVersion() !== BUNDLED.version) problems.push('a 503 changed the active registry');
if (!/503/.test((await lastFailure())?.detail ?? '')) {
  problems.push(`a server error was not recorded with its status: ${JSON.stringify(await lastFailure())}`);
}

// ------------------------------------------------- 2: the shape has to hold

const malformed = [
  ['not an object at all', 'nonsense'],
  ['no version', { ai: BUNDLED.ai, music: BUNDLED.music }],
  ['a version that is a string', { ...good(99), version: '99' }],
  ['a version with a fraction', good(BUNDLED.version + 0.5)],
  ['a version of zero', good(0)],
  ['a version below zero', good(-1)],
  // What `1e400` in the file becomes once JSON has parsed it.
  ['a version that is Infinity', good(JSON.parse('1e400'))],
  ['a version too large to count with', good(Number.MAX_SAFE_INTEGER + 1)],
  ['ai missing', { version: 99, music: [] }],
  ['a provider without an id', { ...good(99), ai: [{ match: ['*://claude.ai/*'] }] }],
  ['a provider without patterns', { ...good(99), ai: [{ id: 'claude', match: [] }] }],
  ['a pattern without a scheme', { ...good(99), ai: [{ id: 'claude', match: ['claude.ai/*'] }] }],

  /*
    The label is the one field that leaves the registry and goes straight into the
    interface: the picker prints it, and `tabName` in popup.js builds a RegExp out of it
    to strip the service name off a tab title. A label that is not a string is a
    `[object Object]` in a dropdown; that is only ugly. Requiring the type here is worth
    doing anyway, because it is the field with the shortest path from the network to
    something a person reads, and the check costs one line. The pattern that could be
    built from it is escaped at the other end — both, because either alone leaves a
    reader of one file believing the other one is safe.
  */
  ['a label that is not a string', { ...good(99), ai: [{ id: 'claude', label: 42, match: ['*://claude.ai/*'] }] }],
];

for (const [what, file] of malformed) {
  const before = await failureCount();
  await check(file);
  if (await activeVersion() !== BUNDLED.version) problems.push(`a registry with ${what} was applied`);
  if (await failureCount() !== before + 1) problems.push(`a registry with ${what} was rejected without a word in the log`);
}

// ------------------------------------------------- 3: never a downgrade

await check(good(BUNDLED.version + 5));
if (await activeVersion() !== BUNDLED.version + 5) {
  problems.push(`a valid newer registry was not applied (active ${await activeVersion()})`);
}

await check(good(BUNDLED.version));
if (await activeVersion() !== BUNDLED.version + 5) problems.push('an older version replaced a newer active one');
if (!/older than the active/i.test((await lastFailure())?.detail ?? '')) {
  problems.push(`a downgrade attempt was not recorded: ${JSON.stringify(await lastFailure())}`);
}

/*
  The steady state, and the reason it is not logged AT ALL: the same version arrives
  twice a day forever. Twenty entries is the whole buffer, and a line every twelve
  hours would push out the ducks and the lost tabs it exists to keep.

  Two ways to get that wrong, and they need separate measurements. Recording it as a
  failure is the obvious one. The other only became possible when success started being
  recorded: an equal version taking the apply path and writing `registry-updated` would
  fill the same buffer just as fast, while also claiming a change that never happened.

  This is the case that goes wrong in the field rather than in a diff — it is the
  outcome of every check on a healthy installation between publications, so a mistake
  here is not rare, it is the norm.
*/
const quietFailures = await failureCount();
const quietApplied = (await applied()).length;
await check(good(BUNDLED.version + 5));
if (await failureCount() !== quietFailures) {
  problems.push('a check that found the same version it already had recorded a failure');
}
if ((await applied()).length !== quietApplied) {
  problems.push(`a check that found the same version it already had recorded an update: ` +
                `${JSON.stringify((await applied()).at(-1))}`);
}

/*
  And the line itself, on a real change. The detail is what a reader months later has
  to be able to act on: which version was replaced, and by which. Asserted as a shape
  rather than as an exact string so the arrow or the spacing can move, but not the two
  numbers — those are the content.
*/
const beforeReal = (await applied()).length;
await check(good(BUNDLED.version + 9));
const success = (await applied()).at(-1);
if ((await applied()).length !== beforeReal + 1) {
  problems.push('a registry that was applied was not recorded as `registry-updated`');
} else {
  const from = BUNDLED.version + 5;
  const to = BUNDLED.version + 9;
  if (!new RegExp(String.raw`\bv${from}\b`).test(success.detail ?? '') ||
      !new RegExp(String.raw`\bv${to}\b`).test(success.detail ?? '')) {
    problems.push(`the applied line does not carry v${from} and v${to}: ${JSON.stringify(success.detail)}`);
  }
}

// ------------------------------------------------- 3b: never a version nothing can follow

/*
  THE HIGHEST VERSION WINS, SO THE NUMBER IS A LOCK. A file served once with an enormous
  version would be the active registry for good: every real one after it is "older" and
  refused by rule 2, twice a day, correctly. Found in the security review of 2026-10-06.

  So a fetched version may be at most a thousand ahead of the BUNDLED one. Valid in every
  other way, newer, and reaching nowhere new — these are refused for the number alone.
*/
{
  const before = await activeVersion();
  for (const version of [BUNDLED.version + 1001, 10 ** 9, Number.MAX_SAFE_INTEGER]) {
    await check(good(version));
    if (await activeVersion() !== before) problems.push(`a registry at version ${version} was applied — nothing published after it could replace it`);
    // By its own number and not by a count of failures: the buffer holds twenty entries
    // and is full by now, so a new line pushes an old one out and the count stands still.
    const detail = (await lastFailure())?.detail ?? '';
    if (!/too far ahead/i.test(detail) || !detail.includes(String(version))) {
      problems.push(`version ${version} was not recorded as too far ahead: ${JSON.stringify(await lastFailure())}`);
    }
  }
  // And the installation is not locked by the attempt: the next real version still applies.
  await check(good(before + 1));
  if (await activeVersion() !== before + 1) problems.push('after a refused far-ahead version, the next real one was not applied');
}

// ------------------------------------------------- 4: it may not widen the reach

/*
  THE ONE THAT MATTERS. A file that is valid, newer, and reaches for a domain nobody
  granted. If this applies, whoever serves the registry has just decided which sites the
  extension watches.
*/
const active = await activeVersion();
const grabby = good(active + 1);
grabby.music = [...grabby.music, { id: 'grabby', label: 'Grabby', match: ['*://tracker.example.com/*'], strategy: 'generic' }];

await check(grabby);
if (await activeVersion() !== active) {
  problems.push('a registry reaching for an ungranted domain was applied — the file now chooses Viblyy\'s scope');
}
if (!/tracker\.example\.com/.test((await lastFailure())?.detail ?? '')) {
  problems.push(`the refusal does not name the domain it refused: ${JSON.stringify(await lastFailure())}`);
}

// Same file, once the user has granted that domain themselves. The entry that was
// waiting becomes live — this is the route a new service is meant to arrive by.
GRANTED.add('*://tracker.example.com/*');
await check(grabby);
if (await activeVersion() !== active + 1) {
  problems.push('a registry was still refused after the user granted the domain it needed');
}
GRANTED.delete('*://tracker.example.com/*');

// A path or a query on the pattern is not a new domain: the two Claude surfaces differ
// only in theirs, and reducing to the host is what keeps them from being refused.
const pathy = good(active + 2);
pathy.ai = [{ ...pathy.ai[0], match: ['*://claude.ai/code', '*://claude.ai/code?*', '*://claude.ai/code/*'] }];
await check(pathy);
if (await activeVersion() !== active + 2) {
  problems.push(`a pattern with a path was refused although the host is granted: ${JSON.stringify(await lastFailure())}`);
}

// ------------------------------------------------- 4b: the cache is held to the same reach

/*
  The wall behind 3b, and the way out for an installation that already holds a version it
  should not: what is in storage.local is asked the same question when it is READ. A
  module loaded afresh is a service worker starting, which is when the cache is read.
*/
{
  const CACHE_KEY = 'vibly/registry-cache';
  const kept = stores.local.get(CACHE_KEY);
  const started = async (version, tag) => {
    stores.local.set(CACHE_KEY, { data: good(version), fetchedAt: Date.now() });
    const { registryInfo } = await import(`../extension/src/background/registry.js?start=${tag}`);
    return registryInfo();
  };

  for (const [version, tag] of [[Number.MAX_SAFE_INTEGER, 'max'], [BUNDLED.version + 1001, 'past'], [JSON.parse('1e400'), 'inf'], [BUNDLED.version + 0.5, 'half']]) {
    const info = await started(version, tag);
    if (info.active !== BUNDLED.version || info.source !== 'bundled') {
      problems.push(`a cached registry at version ${version} is in use (${info.active}, ${info.source}) — no release could take its place`);
    }
  }
  // The furthest a registry may be is still one that applies, from the cache and from the network.
  const edge = await started(BUNDLED.version + 1000, 'edge');
  if (edge.active !== BUNDLED.version + 1000 || edge.source !== 'remote') {
    problems.push(`a cached registry exactly a thousand ahead was not used (${edge.active}, ${edge.source})`);
  }
  stores.local.set(CACHE_KEY, kept);

  await check(good(BUNDLED.version + 1000));
  if (await activeVersion() !== BUNDLED.version + 1000) {
    problems.push(`a registry exactly a thousand ahead was refused: ${JSON.stringify(await lastFailure())}`);
  }
}

// ------------------------------------------------- 5: nothing ever throws at the caller

for (const file of [null, 404, 'nonsense', { version: 'x' }]) {
  try {
    await check(file);
  } catch (e) {
    problems.push(`a failed check threw at its caller: ${e?.message ?? e}`);
  }
}

// ------------------------------------------------------------ outcome

if (problems.length) {
  console.error(`FAIL (${problems.length}):`);
  for (const p of problems) console.error(`  ${p}`);
  process.exit(1);
}

console.log('OK — only a valid, newer registry within the granted scope is ever applied');
