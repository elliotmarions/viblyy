/**
 * Flow — AI-detektion (SignalStack tier 1: nätverk)
 *
 * Observerar completion-requesten via chrome.webRequest. Uppmätt på claude.ai
 * ligger nätverkssignalen 0,5–8,9 s före stopp-knappen i DOM:en, och försprånget
 * växer med svarets längd. Därför är nätverket primärsignal och DOM bara fallback.
 *
 * webRequest används enbart observerande. Inget webRequestBlocking, ingen
 * modifiering — vi tittar på när strömmen öppnas och stängs, inget annat.
 */

const STATE_KEY = 'flow/ai-state';
const GRACE_MS = 300;

let registryPromise = null;

/** Bundlad registerfil. Fjärrhämtning läggs på i steg 7. */
function loadRegistry() {
  registryPromise ??= fetch(chrome.runtime.getURL('src/registry/providers.json'))
    .then(r => r.json())
    .catch(e => {
      console.log('[Flow/ai] kunde inte läsa registret', e);
      return { ai: [], music: [] };
    });
  return registryPromise;
}

// ------------------------------------------------------------ mönstermatchning

/**
 * Chromes match patterns i regex-form. Vi matchar själva i stället för att låta
 * webRequest filtrera, eftersom lyssnaren måste registreras synkront vid start —
 * innan registret hunnit läsas in.
 */
function patternToRegex(pattern) {
  const escaped = pattern
    .replace(/[.+^${}()|[\]\\]/g, '\\$&')
    .replace(/\*/g, '.*')
    .replace(/\?/g, '\\?');
  return new RegExp(`^${escaped}$`);
}

const regexCache = new Map();
function matches(url, patterns) {
  for (const p of patterns ?? []) {
    let re = regexCache.get(p);
    if (!re) { re = patternToRegex(p); regexCache.set(p, re); }
    if (re.test(url)) return true;
  }
  return false;
}

async function providerFor(url) {
  const registry = await loadRegistry();
  for (const provider of registry.ai ?? []) {
    if (!matches(url, provider.network)) continue;
    // Uteslutningarna finns för att /title och /stop_response ligger under samma
    // prefix som completion och är POST — de skulle annars se ut som svar.
    if (matches(url, provider.networkExclude)) return null;
    return provider;
  }
  return null;
}

// ------------------------------------------------------------ tillstånd

/**
 * MV3-workern somnar mellan webRequest-events, så mängden pågående requests får
 * inte bo i en modulvariabel. Nyckeln är tabId, värdet är request-ID:n.
 *
 * Att räkna requests och inte bara sätta en flagga är nödvändigt: en enda tur
 * kan innehålla flera överlappande anrop, och vi går till IDLE först när den
 * sista faktiskt stängts.
 */
async function readState() {
  const stored = await chrome.storage.session.get(STATE_KEY);
  return stored[STATE_KEY] ?? { tabs: {}, activeAiTabId: null, lastTransition: 0 };
}

async function writeState(state) {
  await chrome.storage.session.set({ [STATE_KEY]: state });
}

// ------------------------------------------------------------ händelser

let handlers = { onGenerating: () => {}, onIdle: () => {} };

async function onRequestStart(details) {
  const provider = await providerFor(details.url);
  if (!provider) return;

  const state = await readState();
  const key = String(details.tabId);
  const pending = new Set(state.tabs[key]?.pending ?? []);
  const wasIdle = pending.size === 0;

  pending.add(details.requestId);
  state.tabs[key] = { providerId: provider.id, pending: [...pending] };
  state.activeAiTabId = details.tabId;
  await writeState(state);

  if (wasIdle) {
    log(`${provider.id}: GENERERAR (flik ${details.tabId})`);
    handlers.onGenerating({ providerId: provider.id, tabId: details.tabId, signal: 'network' });
  }
}

async function onRequestEnd(details) {
  const provider = await providerFor(details.url);
  if (!provider) return;

  const state = await readState();
  const key = String(details.tabId);
  const pending = new Set(state.tabs[key]?.pending ?? []);
  if (!pending.delete(details.requestId)) return;

  state.tabs[key] = { providerId: provider.id, pending: [...pending] };
  await writeState(state);
  if (pending.size > 0) return;

  // Kort andrum innan vi kallar det klart. En tur kan bestå av två strömmar i
  // följd, och ett IDLE mitt emellan hade dämpat musiken i en halv sekund.
  setTimeout(async () => {
    const latest = await readState();
    if ((latest.tabs[key]?.pending ?? []).length > 0) return;

    // Regel 5: bara den senast använda AI-fliken styr musiken. En bakgrundsflik
    // som blir klar med ett gammalt svar får inte dämpa medan du jobbar i en annan.
    if (latest.activeAiTabId !== details.tabId) {
      log(`${provider.id}: klart i bakgrundsflik ${details.tabId} — ignoreras`);
      return;
    }

    log(`${provider.id}: KLART (flik ${details.tabId})`);
    handlers.onIdle({ providerId: provider.id, tabId: details.tabId, signal: 'network' });
  }, GRACE_MS);
}

// ------------------------------------------------------------ registrering

/**
 * Filtret är brett med flit. Lyssnaren måste registreras synkront när workern
 * startar, alltså innan registret lästs in — och webRequest levererar ändå bara
 * events för origins användaren gett oss åtkomst till. Den egentliga matchningen
 * sker i providerFor().
 */
export function initAiDetection(callbacks) {
  handlers = { ...handlers, ...callbacks };

  if (!chrome.webRequest) {
    log('webRequest-behörighet saknas — AI-detektionen är av');
    return false;
  }

  const filter = { urls: ['<all_urls>'], types: ['xmlhttprequest', 'other'] };

  chrome.webRequest.onBeforeRequest.addListener(d => { onRequestStart(d); }, filter);
  chrome.webRequest.onCompleted.addListener(d => { onRequestEnd(d); }, filter);
  chrome.webRequest.onErrorOccurred.addListener(d => { onRequestEnd(d); }, filter);

  log('AI-detektion aktiv');
  return true;
}

/** Rensar bort flikar som stängts, så tillståndet inte växer i all oändlighet. */
export async function forgetTab(tabId) {
  const state = await readState();
  delete state.tabs[String(tabId)];
  if (state.activeAiTabId === tabId) state.activeAiTabId = null;
  await writeState(state);
}

/** Används av popupen för att visa vilken signal som faktiskt bär just nu. */
export async function detectionStatus() {
  const [state, registry] = await Promise.all([readState(), loadRegistry()]);
  return {
    hasWebRequest: !!chrome.webRequest,
    registryVersion: registry.version,
    activeAiTabId: state.activeAiTabId,
    tabs: state.tabs,
    providers: (registry.ai ?? []).map(p => ({ id: p.id, label: p.label, signal: 'network' })),
  };
}

function log(...a) { console.log('[Flow/ai]', ...a); }
