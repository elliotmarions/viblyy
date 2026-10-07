/**
 * Viblyy — the provider registry
 *
 * All site-specific knowledge in one place, fetchable without a reinstall. When a
 * service changes its markup or endpoint we push a new JSON instead of a new
 * version of the extension.
 *
 * Three sources, highest version wins:
 *   1. bundled file — always present, works offline
 *   2. cache in storage.local — the most recently fetched remote version
 *   3. remote — fetched every 12 hours
 *
 * The registry contains data only: match patterns and selectors, never code. That
 * is deliberate. A remotely fetched file that could execute something would be a
 * back door into every installation, and that kind of product isn't worth selling.
 */

import { note } from './events.js';

const CACHE_KEY = 'vibly/registry-cache';
const CHECK_KEY = 'vibly/registry-checked';
const ALARM_NAME = 'vibly/registry-refresh';
const REFRESH_MINUTES = 12 * 60;

/**
 * Where the registry comes from. A constant in the source, and deliberately not a
 * setting.
 *
 * It was a field on the settings page with an "Update now" button beside it. Three
 * things were wrong with that. It offered a control for something that has no failure
 * a user can fix — the file is either newer or it isn't, and either way Viblyy works. It
 * put the source of every match pattern in the extension under the control of whoever
 * can type in that box, which is the one place a hijacked registry could get in. And it
 * made the product look half-built: a URL in a text field is a thing that is not
 * finished being configured.
 *
 * As a constant it is also reviewable. The address is in the diff, in git history, and
 * in the packaged folder anyone can read — not in a storage key whose value nobody can
 * see after the fact.
 *
 * It moved here from `elliotmarions.github.io/vibly-registry` on 2026-09-14, with the
 * product's own domain. Two things about the address are worth knowing before changing it
 * again:
 *
 * viblyy.com is NOT in `host_permissions`, and that is on purpose — the thirteen granted
 * domains are the services Viblyy reaches into, and the settings page shows them as the
 * whole of its reach. So this fetch is an ordinary cross-origin request from the service
 * worker, and it works only because the site answers it with
 * `Access-Control-Allow-Origin: *`. GitHub Pages sent that header on everything; Cloudflare
 * does not, so the site's Worker sets it on this one path. Move the file to a host that
 * omits it and every installation silently stops updating — the failure is harmless by
 * design, which is exactly why nothing would say so.
 *
 * An installed copy keeps asking the address compiled into it, so the old one has to go on
 * answering until the version carrying this line has reached everyone.
 */
const REGISTRY_URL = 'https://viblyy.com/providers.json';

/**
 * How far ahead of the bundled file a fetched registry's version may be.
 *
 * The highest version wins and a lower one is refused, so the number is also a lock: a
 * file served once with an enormous version — by a mistake at the source, or by whoever
 * held viblyy.com for an hour — would be the active registry for good, and every real
 * one after it "older". Found in the security review of 2026-10-06.
 *
 * Measured from the BUNDLED version and not from the active one, because the bundled file
 * is the one thing a release can move. A wrong registry can now sit at most this far
 * ahead, and a release whose bundled version is past it takes its place (`getRegistry`
 * prefers the bundle unless the cache is strictly newer) and has the same room ahead of
 * it again. An absolute ceiling would not give that: the release that reached it would be
 * the last registry anyone could publish.
 *
 * A thousand is years: the version moves by one per publication and was at 35 two months
 * after the first.
 */
const VERSIONS_AHEAD = 1000;

/** A fetched or cached version that may stand in for the bundled one: a whole number, newer, and within reach. */
const withinReach = (version, bundled) =>
  Number.isSafeInteger(version) && version > bundled && version <= bundled + VERSIONS_AHEAD;

let memo = null;

// ------------------------------------------------------------ validation

/**
 * Only lets through a remote file that looks like a registry. Without this a
 * broken or hijacked file could empty every pattern and silently turn detection
 * off — a failure much harder to understand than a network error.
 */
function validate(data) {
  if (!data || typeof data !== 'object') return 'not an object';
  if (typeof data.version !== 'number') return 'version is missing or not a number';
  // Versions are counted, one per publication. A fraction or a number too large to count
  // with is not one of them, and `1e400` in a JSON file parses to Infinity.
  if (!Number.isSafeInteger(data.version) || data.version < 1) return 'version is not a whole number from 1 up';
  if (!Array.isArray(data.ai) || !Array.isArray(data.music)) return 'ai or music is not a list';
  if (!data.ai.length) return 'no AI providers';

  // The field may be absent — an older remote file doesn't know about it, and then
  // "not available" applies. But if it is present it must be a real boolean, for
  // the same reason as reassertWhileDucked below: the string "false" is truthy, and
  // then we offer pairing against an app that can't be downloaded yet.
  for (const p of [...data.ai, ...data.music]) {
    if (typeof p?.id !== 'string' || !p.id) return 'a provider is missing an id';

    // The label is the shortest path from this file to something a person reads: the
    // picker prints it, and popup.js builds a RegExp from it to strip the service name
    // off a tab title. That regex escapes what it is given, so this is the second wall
    // and not the only one — but a label that is not a string is `[object Object]` in a
    // dropdown, and there is no reason to let it get that far.
    if (p.label != null && typeof p.label !== 'string') return `${p.id} has a label that is not a string`;

    if (!Array.isArray(p.match) || !p.match.length) return `${p.id} has no match patterns`;
    for (const pattern of [...(p.match ?? []), ...(p.network ?? []), ...(p.abort ?? [])]) {
      if (typeof pattern !== 'string') return `${p.id} has a pattern that is not a string`;
      // A pattern without a scheme matches more broadly than intended.
      if (!/^(\*|https?):\/\//.test(pattern)) return `${p.id} has the pattern ${pattern} without a scheme`;
    }
    // The flag may only be a real boolean. If it arrives as the string "false" it
    // is truthy in the tap, and then Viblyy starts taking the volume back on a player
    // that never asked for it — including while the user is dragging the slider.
    if (p.reassertWhileDucked != null && typeof p.reassertWhileDucked !== 'boolean') {
      return `${p.id} has reassertWhileDucked that is not a boolean`;
    }
  }
  return null;
}

// ------------------------------------------------------------ pattern matching

/**
 * Chrome's match patterns in regex form.
 *
 * Lives here and not with the consumers: the patterns are the registry's format,
 * and two copies of the interpretation could drift apart without any test noticing.
 */
function patternToRegex(pattern) {
  /*
    THE THREE PARTS ARE MATCHED SEPARATELY, because `*` does not mean the same thing in
    each of them. Escaping the whole pattern and turning every `*` into `.*` read as if
    it did, and the leading one — the SCHEME — then matched any amount of anything:
    `*://claude.ai/*` matched `https://evil.example/r?next=https://claude.ai/chat`,
    where the wildcard swallowed the real host and the pattern found its own text in the
    query. The same held for a host wildcard, which could reach across a `/` into a path.

    Chrome's grammar is the measure. `*` in the scheme is http or https and nothing
    else; `*` in the host stands for whole labels and cannot contain a `/`; only in the
    path is it the free wildcard it was being treated as everywhere.

    An unparseable pattern matches nothing rather than everything. `validate()` already
    refuses a remote file carrying one, so this is the second wall behind that — and if
    the two ever disagree, refusing is the failure that can be noticed.
  */
  const parts = /^(\*|https?):\/\/([^/]+)(\/.*)$/.exec(pattern);
  if (!parts) return /(?!)/;

  const [, scheme, host, path] = parts;
  const escape = s => s.replace(/[.+^${}()|[\]\\]/g, '\\$&').replace(/\?/g, '\\?');

  return new RegExp(
    `^${scheme === '*' ? 'https?' : scheme}://`
    + `${escape(host).replace(/\*/g, '[^/]*')}`
    + `${escape(path).replace(/\*/g, '.*')}$`);
}

const regexCache = new Map();

export function matchesPatterns(url, patterns) {
  for (const p of patterns ?? []) {
    let re = regexCache.get(p);
    if (!re) { re = patternToRegex(p); regexCache.set(p, re); }
    if (re.test(url)) return true;
  }
  return false;
}

/**
 * The music provider for a tab URL, or null.
 *
 * Exists so the tap can receive site-specific values with the command instead of
 * carrying constants that only hold for some players. First match wins, just like
 * on the AI side — the order in the registry means something.
 */
export async function musicProviderFor(url) {
  if (!url) return null;
  const registry = await getRegistry();
  return (registry.music ?? []).find(p => matchesPatterns(url, p.match)) ?? null;
}

// ------------------------------------------------------------ reading

async function loadBundled() {
  try {
    return await fetch(chrome.runtime.getURL('src/registry/providers.json')).then(r => r.json());
  } catch (e) {
    log('could not read the bundled file', e?.message ?? e);
    return { version: 0, ai: [], music: [] };
  }
}

/**
 * Bundled or cached — whichever has the higher version.
 *
 * The cache is asked the same question as a fetched file (`withinReach`), and here as
 * well as there: this is the wall behind `checkForUpdate`, and it is what lets a release
 * take the place of a cached registry that should never have been kept.
 *
 * `source` is a machine code, not prose: the settings page compares against it.
 * It used to be Swedish text, which invites the next person to reword it and
 * breaks the comparison silently.
 */
export async function getRegistry() {
  if (memo) return memo;

  const bundled = await loadBundled();
  const stored = (await chrome.storage.local.get(CACHE_KEY))[CACHE_KEY];

  if (stored?.data && withinReach(stored.data.version, bundled.version)) {
    memo = { ...stored.data, source: 'remote', fetchedAt: stored.fetchedAt };
  } else {
    memo = { ...bundled, source: 'bundled', fetchedAt: null };
  }
  return memo;
}

// ------------------------------------------------------------ fetching

/**
 * The host scope a match pattern belongs to: `*://claude.ai/code?*` → `*://claude.ai/*`.
 *
 * The question asked of Chrome is about the DOMAIN, not the path, and the two are not
 * interchangeable here: a registry pattern may carry a path and a query — the two Claude
 * surfaces differ only in theirs — and those are not part of what a host permission
 * grants. Reducing to the host first also keeps us from handing `permissions.contains`
 * a shape it rejects, which would fail closed on a pattern that was perfectly fine.
 */
const hostOf = pattern => String(pattern ?? '').replace(/^[^:]*:\/\//, '').split('/')[0];

const scopeOf = pattern => {
  const host = hostOf(pattern);
  return host ? `*://${host}/*` : null;
};

/**
 * The AI services with one domain each, for the support report.
 *
 * The domain comes out of the match pattern rather than being written a second time:
 * `*://claude.ai/code` and `*://claude.ai/*` are two providers on one host, and a
 * report that listed both would be reporting on the registry's structure instead of on
 * what the user can see. Deduplicated, first label wins.
 */
export async function aiDomains() {
  const registry = await getRegistry();
  const out = new Map();

  for (const p of registry.ai ?? []) {
    for (const pattern of p.match ?? []) {
      const host = hostOf(pattern);
      if (!host || host.includes('*')) continue;
      if (!out.has(host)) out.set(host, { host, label: p.label ?? p.id, ids: [] });
      out.get(host).ids.push(p.id);
      break;
    }
  }
  return [...out.values()];
}

/**
 * THE RULE A REGISTRY MAY NOT BREAK: it can never widen Viblyy's reach.
 *
 * Everything else in `validate` is about a file being malformed. This one is about a
 * file being hostile, and it is the reason a remotely fetched registry is a tolerable
 * idea at all. The file decides which sites Viblyy watches; without this check, whoever
 * serves it decides which sites Viblyy gets access to — and the user's answer to that
 * question, given once per service on the settings page, would be worth nothing.
 *
 * So a new service in the registry does not grant itself. It stays inert until the
 * person adds the domain themselves under "Missing a service?", and only then does the
 * entry that has been waiting for it start to apply.
 *
 * Fails closed: a pattern we cannot ask about is a pattern we do not accept.
 */
async function outsideGrantedScope(data) {
  const patterns = [...(data.ai ?? []), ...(data.music ?? [])].flatMap(p => p.match ?? []);

  for (const scope of new Set(patterns.map(scopeOf))) {
    if (!scope) return 'a pattern with no host';
    try {
      if (!await chrome.permissions.contains({ origins: [scope] })) return scope;
    } catch {
      return scope;
    }
  }
  return null;
}

/**
 * One check. Never throws, never makes anything worse, never says anything to the user.
 *
 * There is no button behind this and no indicator in front of it: it runs on an alarm,
 * at install and at browser start. That is a deliberate absence. A failed check has no
 * action a person could take — they are offline, or the host is down, or the file is
 * newer than their permissions allow — and Viblyy keeps working throughout, on the
 * registry it already has. An error message would offer worry in place of a fix.
 *
 * The failures are not swallowed, though; they go where a failure belongs, which is the
 * support report. `registry-update-failed` with a short reason, readable months later by
 * whoever is asked why a service stopped being detected.
 */
async function checkForUpdate() {
  // Stamped before the work and whatever the outcome: "when did Viblyy last look" is a
  // different question from "when did it last change", and the report answers both.
  await stampCheck();

  let data;
  try {
    const res = await fetch(REGISTRY_URL, { cache: 'no-store' });
    if (!res.ok) return failed(`the server answered ${res.status}`);
    data = await res.json();
  } catch (e) {
    return failed(`could not be fetched: ${e?.message ?? e}`);
  }

  const problem = validate(data);
  if (problem) return failed(`the file looked wrong: ${problem}`);

  const current = await getRegistry();

  /*
    Equal is the ordinary outcome, twice a day, for as long as nothing is published. It
    is not a failure and must not be recorded as one: twenty entries is the whole event
    buffer, and a line every twelve hours would push out the ducks and the lost tabs
    that the buffer exists to keep. A LOWER version is a different matter — that is a
    downgrade, which is either a mistake at the source or an attempt to walk an
    installation back to an older set of patterns, and it goes in the log.
  */
  if (data.version === current.version) return { ok: true, changed: false, version: current.version };
  if (data.version < current.version) {
    return failed(`version ${data.version} is older than the active ${current.version}`);
  }

  // Newer, but by more than a registry may be (VERSIONS_AHEAD): kept out, so it cannot
  // become the version every later file is older than.
  const bundled = await loadBundled();
  if (!withinReach(data.version, bundled.version)) {
    return failed(`version ${data.version} is too far ahead of the bundled ${bundled.version}`);
  }

  const outside = await outsideGrantedScope(data);
  if (outside) return failed(`it reaches for ${outside}, which is not allowed`);

  await chrome.storage.local.set({ [CACHE_KEY]: { data, fetchedAt: Date.now() } });
  memo = null;
  log(`registry updated: version ${current.version} → ${data.version}`);

  /*
    The counterpart to `failed`, and the reason it exists: until this line the buffer
    could only say the update went badly. A report with no registry line at all left
    the reader to guess between "it has never had anything to apply" and "it has been
    failing quietly since install" — two very different answers to why a service
    stopped being detected.

    Only on an actual change. The equal-version case returns above without a word,
    which is what keeps this out of the buffer twice a day forever.
  */
  await note('registry-updated', `v${current.version} → v${data.version}`);
  return { ok: true, changed: true, version: data.version, from: current.version };
}

function failed(reason) {
  log('the remote registry was not applied:', reason);
  note('registry-update-failed', reason);
  return { ok: false, reason };
}

async function stampCheck() {
  try {
    await chrome.storage.local.set({ [CHECK_KEY]: Date.now() });
  } catch { /* rule 4 */ }
}

/**
 * Three triggers, one function, no interface.
 *
 * chrome.alarms and not setTimeout: twelve hours does not survive a service worker that
 * falls asleep after thirty seconds. The other two cover the moments an alarm cannot —
 * a fresh installation has no history to wait on, and a browser that was shut for a
 * week should not run on week-old patterns until the next alarm comes round.
 */
export function initRegistryUpdates() {
  chrome.alarms.create(ALARM_NAME, { periodInMinutes: REFRESH_MINUTES });
  chrome.alarms.onAlarm.addListener(alarm => {
    if (alarm.name === ALARM_NAME) checkForUpdate();
  });

  chrome.runtime.onInstalled.addListener(() => checkForUpdate());
  chrome.runtime.onStartup.addListener(() => checkForUpdate());
}

/**
 * What the support report says about the registry, and the only place any of it is
 * visible. Three numbers that answer three different questions: what shipped, what is
 * actually in use, and whether the checks are still happening at all.
 */
export async function registryInfo() {
  const [registry, bundled, checked] = await Promise.all([
    getRegistry(),
    loadBundled(),
    chrome.storage.local.get(CHECK_KEY).then(s => s[CHECK_KEY] ?? null).catch(() => null),
  ]);

  return {
    active: registry.version,
    bundled: bundled.version,
    source: registry.source,
    fetchedAt: registry.fetchedAt,
    lastCheckedAt: checked,
  };
}

function log(...a) { console.log('[Vibly/registry]', ...a); }
