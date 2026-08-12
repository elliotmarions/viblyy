/**
 * Flow — provider-registret
 *
 * All sajtspecifik kunskap på ett ställe, hämtningsbar utan ominstallation.
 * När en tjänst byter markup eller endpoint pushas en ny JSON i stället för en
 * ny version av tillägget.
 *
 * Tre källor, högsta version vinner:
 *   1. bundlad fil — finns alltid, fungerar utan nät
 *   2. cache i storage.local — senast hämtade fjärrversion
 *   3. fjärr — hämtas var 12:e timme
 *
 * Registret innehåller bara data: match-mönster och selektorer, aldrig kod. Det
 * är avsiktligt. En fjärrhämtad fil som kunde köra något vore en bakdörr in i
 * varje installation, och den sortens produkt är inte värd att sälja.
 */

const CACHE_KEY = 'flow/registry-cache';
const URL_KEY = 'flow/registry-url';
const ALARM_NAME = 'flow/registry-refresh';
const REFRESH_MINUTES = 12 * 60;

const DEFAULT_URL = 'https://elliotmarions.github.io/flow-registry/providers.json';

let memo = null;

// ------------------------------------------------------------ validering

/**
 * Släpper bara igenom en fjärrfil som ser ut som ett register. Utan det här
 * skulle en trasig eller kapad fil kunna tömma alla mönster och tyst stänga av
 * detektionen — ett fel som är mycket svårare att förstå än ett nätverksfel.
 */
function validate(data) {
  if (!data || typeof data !== 'object') return 'inte ett objekt';
  if (typeof data.version !== 'number') return 'version saknas eller är inte ett tal';
  if (!Array.isArray(data.ai) || !Array.isArray(data.music)) return 'ai eller music är inte listor';
  if (!data.ai.length) return 'inga AI-providers';

  // Fältet får saknas — en äldre fjärrfil känner inte till det, och då gäller
  // "inte tillgänglig". Men finns det måste det vara en äkta boolean, av samma
  // skäl som reassertWhileDucked nedan: strängen "false" är sann, och då erbjuds
  // en parkoppling mot en app som ännu inte går att ladda ner.
  if (data.desktop != null) {
    if (typeof data.desktop !== 'object' || Array.isArray(data.desktop)) return 'desktop är inte ett objekt';
    if (typeof data.desktop.available !== 'boolean') return 'desktop.available är inte en boolean';
  }

  for (const p of [...data.ai, ...data.music]) {
    if (typeof p?.id !== 'string' || !p.id) return 'en provider saknar id';
    if (!Array.isArray(p.match) || !p.match.length) return `${p.id} saknar match-mönster`;
    for (const pattern of [...(p.match ?? []), ...(p.network ?? []), ...(p.abort ?? [])]) {
      if (typeof pattern !== 'string') return `${p.id} har ett mönster som inte är en sträng`;
      // Ett mönster utan schema matchar bredare än avsett.
      if (!/^(\*|https?):\/\//.test(pattern)) return `${p.id} har mönstret ${pattern} utan schema`;
    }
    // Flaggan får bara vara en äkta boolean. Kommer den in som strängen "false"
    // är den sann i tappen, och då börjar Flow ta tillbaka volymen på en spelare
    // som aldrig bad om det — inklusive när användaren själv drar i reglaget.
    if (p.reassertWhileDucked != null && typeof p.reassertWhileDucked !== 'boolean') {
      return `${p.id} har reassertWhileDucked som inte är en boolean`;
    }
  }
  return null;
}

// ------------------------------------------------------------ mönstermatchning

/**
 * Chromes match patterns i regex-form.
 *
 * Bor här och inte hos konsumenterna: mönstren är registrets format, och två
 * kopior av tolkningen hade kunnat glida isär utan att något test märkte det.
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
 * Musikprovidern för en flik-URL, eller null.
 *
 * Finns för att tappen ska kunna få sajtspecifika värden med i kommandot i
 * stället för att bära konstanter som bara stämmer för vissa spelare. Första
 * träffen vinner, precis som på AI-sidan — ordningen i registret betyder något.
 */
export async function musicProviderFor(url) {
  if (!url) return null;
  const registry = await getRegistry();
  return (registry.music ?? []).find(p => matchesPatterns(url, p.match)) ?? null;
}

/**
 * Får parkopplingen mot Flow Desktop erbjudas, och får tillägget ansluta?
 *
 * Ligger i registret och inte som en konstant i koden för att den ska kunna tändas
 * den dag appen går att ladda ner, utan en ny butiksinlämning. Se
 * `architecture.md#distributionen-ligger-i-tillägget`.
 *
 * Strikt `=== true`: saknas fältet — en äldre fjärrfil känner inte till det — är
 * svaret nej. Att gissa åt andra hållet vore att erbjuda en app som inte finns.
 */
export async function desktopAvailable() {
  const registry = await getRegistry();
  return registry.desktop?.available === true;
}

// ------------------------------------------------------------ läsning

async function loadBundled() {
  try {
    return await fetch(chrome.runtime.getURL('src/registry/providers.json')).then(r => r.json());
  } catch (e) {
    log('kunde inte läsa den bundlade filen', e?.message ?? e);
    return { version: 0, ai: [], music: [] };
  }
}

/** Bundlad eller cachad — den med högst version. */
export async function getRegistry() {
  if (memo) return memo;

  const bundled = await loadBundled();
  const stored = (await chrome.storage.local.get(CACHE_KEY))[CACHE_KEY];

  if (stored?.data && stored.data.version > bundled.version) {
    memo = { ...stored.data, source: 'fjärr', fetchedAt: stored.fetchedAt };
  } else {
    memo = { ...bundled, source: 'bundlad', fetchedAt: null };
  }
  return memo;
}

export async function getRegistryUrl() {
  return (await chrome.storage.local.get(URL_KEY))[URL_KEY] ?? DEFAULT_URL;
}

export async function setRegistryUrl(url) {
  await chrome.storage.local.set({ [URL_KEY]: url || DEFAULT_URL });
}

// ------------------------------------------------------------ hämtning

/**
 * Returnerar alltid ett resultatobjekt i stället för att kasta. Ett misslyckat
 * försök får aldrig försämra något — den gamla versionen ligger kvar.
 */
export async function refreshNow() {
  const url = await getRegistryUrl();

  let data;
  try {
    const res = await fetch(url, { cache: 'no-store' });
    if (!res.ok) return { ok: false, reason: `servern svarade ${res.status}` };
    data = await res.json();
  } catch (e) {
    return { ok: false, reason: `kunde inte hämtas: ${e?.message ?? e}` };
  }

  const problem = validate(data);
  if (problem) {
    log('fjärregistret avvisades:', problem);
    return { ok: false, reason: `filen såg fel ut: ${problem}` };
  }

  const current = await getRegistry();
  if (data.version <= current.version) {
    return { ok: true, changed: false, version: current.version };
  }

  await chrome.storage.local.set({ [CACHE_KEY]: { data, fetchedAt: Date.now() } });
  memo = null;
  log(`registret uppdaterat: version ${current.version} → ${data.version}`);
  return { ok: true, changed: true, version: data.version, from: current.version };
}

/**
 * chrome.alarms, inte setTimeout. Tolv timmar överlever inte en service worker
 * som somnar efter trettio sekunder.
 */
export function initRegistryUpdates() {
  chrome.alarms.create(ALARM_NAME, { periodInMinutes: REFRESH_MINUTES });
  chrome.alarms.onAlarm.addListener(alarm => {
    if (alarm.name === ALARM_NAME) refreshNow();
  });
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
