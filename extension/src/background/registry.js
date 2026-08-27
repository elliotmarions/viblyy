/**
 * Flow — the provider registry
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

const CACHE_KEY = 'flow/registry-cache';
const URL_KEY = 'flow/registry-url';
const ALARM_NAME = 'flow/registry-refresh';
const REFRESH_MINUTES = 12 * 60;

const DEFAULT_URL = 'https://elliotmarions.github.io/flow-registry/providers.json';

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
  if (!Array.isArray(data.ai) || !Array.isArray(data.music)) return 'ai or music is not a list';
  if (!data.ai.length) return 'no AI providers';

  // The field may be absent — an older remote file doesn't know about it, and then
  // "not available" applies. But if it is present it must be a real boolean, for
  // the same reason as reassertWhileDucked below: the string "false" is truthy, and
  // then we offer pairing against an app that can't be downloaded yet.
  if (data.desktop != null) {
    if (typeof data.desktop !== 'object' || Array.isArray(data.desktop)) return 'desktop is not an object';
    if (typeof data.desktop.available !== 'boolean') return 'desktop.available is not a boolean';
  }

  for (const p of [...data.ai, ...data.music]) {
    if (typeof p?.id !== 'string' || !p.id) return 'a provider is missing an id';
    if (!Array.isArray(p.match) || !p.match.length) return `${p.id} has no match patterns`;
    for (const pattern of [...(p.match ?? []), ...(p.network ?? []), ...(p.abort ?? [])]) {
      if (typeof pattern !== 'string') return `${p.id} has a pattern that is not a string`;
      // A pattern without a scheme matches more broadly than intended.
      if (!/^(\*|https?):\/\//.test(pattern)) return `${p.id} has the pattern ${pattern} without a scheme`;
    }
    // The flag may only be a real boolean. If it arrives as the string "false" it
    // is truthy in the tap, and then Flow starts taking the volume back on a player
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
  const escaped = pattern
    .replace(/[.+^${}()|[\]\\]/g, '\\$&')
    .replace(/\*/g, '.*')
    .replace(/\?/g, '\\?');
  return new RegExp(`^${escaped}$`);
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

/**
 * May pairing with Flow Desktop be offered, and may the extension connect?
 *
 * Lives in the registry rather than as a constant in the code so it can be turned
 * on the day the app is downloadable, without a new store submission. See
 * `architecture.md#distribution-lives-in-the-extension`.
 *
 * Strict `=== true`: if the field is missing — an older remote file doesn't know
 * about it — the answer is no. Guessing the other way would mean offering an app
 * that doesn't exist.
 */
export async function desktopAvailable() {
  const registry = await getRegistry();
  return registry.desktop?.available === true;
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
 * `source` is a machine code, not prose: the settings page compares against it.
 * It used to be Swedish text, which invites the next person to reword it and
 * breaks the comparison silently.
 */
export async function getRegistry() {
  if (memo) return memo;

  const bundled = await loadBundled();
  const stored = (await chrome.storage.local.get(CACHE_KEY))[CACHE_KEY];

  if (stored?.data && stored.data.version > bundled.version) {
    memo = { ...stored.data, source: 'remote', fetchedAt: stored.fetchedAt };
  } else {
    memo = { ...bundled, source: 'bundled', fetchedAt: null };
  }
  return memo;
}

export async function getRegistryUrl() {
  return (await chrome.storage.local.get(URL_KEY))[URL_KEY] ?? DEFAULT_URL;
}

export async function setRegistryUrl(url) {
  await chrome.storage.local.set({ [URL_KEY]: url || DEFAULT_URL });
}

// ------------------------------------------------------------ fetching

/**
 * Always returns a result object instead of throwing. A failed attempt must never
 * make anything worse — the old version stays in place.
 */
export async function refreshNow() {
  const url = await getRegistryUrl();

  let data;
  try {
    const res = await fetch(url, { cache: 'no-store' });
    if (!res.ok) return { ok: false, reason: `the server answered ${res.status}` };
    data = await res.json();
  } catch (e) {
    return { ok: false, reason: `could not be fetched: ${e?.message ?? e}` };
  }

  const problem = validate(data);
  if (problem) {
    log('the remote registry was rejected:', problem);
    return { ok: false, reason: `the file looked wrong: ${problem}` };
  }

  const current = await getRegistry();
  if (data.version <= current.version) {
    return { ok: true, changed: false, version: current.version };
  }

  await chrome.storage.local.set({ [CACHE_KEY]: { data, fetchedAt: Date.now() } });
  memo = null;
  log(`registry updated: version ${current.version} → ${data.version}`);
  return { ok: true, changed: true, version: data.version, from: current.version };
}

/**
 * chrome.alarms, not setTimeout. Twelve hours does not survive a service worker
 * that falls asleep after thirty seconds.
 */
export function initRegistryUpdates() {
  chrome.alarms.create(ALARM_NAME, { periodInMinutes: REFRESH_MINUTES });
  chrome.alarms.onAlarm.addListener(alarm => {
    if (alarm.name !== ALARM_NAME) return;

    /*
      The scheduled round is the only one nobody watches. `refreshNow` never throws and
      never makes anything worse, so a failure here is invisible by design — and that is
      exactly the failure that explains a service which stopped being detected three
      weeks ago. It goes in the support log, where the reason is a short phrase from
      `refreshNow` itself: a status code or "the file looked wrong", never the file.

      The URL is not recorded. It is a setting the user can read on the page, and a
      report is for what happened, not for what is configured.
    */
    refreshNow().then(res => {
      if (!res?.ok) note('registry-update-failed', res?.reason ?? 'unknown');
    });
  });
}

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
      // `*://claude.ai/code?*` → `claude.ai`. Everything from the first slash after the
      // scheme is path, and path is precisely what may not appear in a report.
      const host = String(pattern).replace(/^[^:]*:\/\//, '').split('/')[0];
      if (!host || host.includes('*')) continue;
      if (!out.has(host)) out.set(host, { host, label: p.label ?? p.id, ids: [] });
      out.get(host).ids.push(p.id);
      break;
    }
  }
  return [...out.values()];
}

export async function registryInfo() {
  const [registry, url] = await Promise.all([getRegistry(), getRegistryUrl()]);
  return {
    version: registry.version,
    source: registry.source,
    fetchedAt: registry.fetchedAt,
    url,
    updated: registry.updated ?? null,
    ai: (registry.ai ?? []).map(p => ({ id: p.id, label: p.label })),
    music: (registry.music ?? []).map(p => ({ id: p.id, label: p.label })),
  };
}

function log(...a) { console.log('[Flow/registry]', ...a); }
