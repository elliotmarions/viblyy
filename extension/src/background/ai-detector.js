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

import { getRegistry } from './registry.js';
import { LOOPBACK_ORIGIN } from './desktop-link.js';

const STATE_KEY = 'flow/ai-state';

/**
 * Andrum innan ett tomt request-set räknas som "svaret är klart".
 *
 * Var 300 ms, vilket är för kort. En tur kan bestå av flera strömmar efter
 * varandra — verktygsanrop, artifacts — och mellan dem hinner vi annars dämpa
 * och genast återuppta. Det är exakt det flimmer regel 3 handlar om, och
 * debouncen fångar det inte eftersom riktningarna växlar.
 *
 * Kostnaden är att dämpningen kommer en sekund senare. Den ligger i slutet av
 * ett svar man ändå ska läsa, så den är omärklig — till skillnad från flimret.
 */
const GRACE_MS = 1200;

/**
 * Hur länge ett registrerat skick får bekräftas av stopp-knappen innan det räknas
 * som glömt. Se `noteDomGenerating` — fönstret ska rymma en trög sessionsstart
 * (uppmätt 3639 ms) men aldrig sträcka sig in i nästa tur.
 */
const SEND_CONFIRM_WINDOW_MS = 15000;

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
  const registry = await getRegistry();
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

/**
 * Ett avbrott är entydigt: användaren tryckte stopp, turen är slut. Då ska
 * grace-perioden hoppas över helt — den finns bara för att skydda mot att en tur
 * består av flera strömmar, vilket inte kan hända efter ett avbrott.
 */
export async function noteAborted(tabId, source) {
  const state = await readState();
  const key = String(tabId);
  const providerId = state.tabs[key]?.providerId ?? 'okänd';

  // Töm mängden pågående requests. Den avbrutna strömmens onErrorOccurred kommer
  // strax efter och hittar då inget att ta bort, så vi dämpar inte två gånger.
  if (!state.tabs[key]?.pending?.length && source === 'network') return;
  state.tabs[key] = { providerId, pending: [] };
  delete state.pendingSend?.[key];
  await writeState(state);

  log(`${providerId}: AVBRUTET av användaren (${source}) — dämpar utan andrum`);
  handlers.onIdle({ providerId, tabId, signal: `abort-${source}` });
}

async function onRequestStart(details) {
  // Avbrottsmönstret måste testas före completion-matchningen, för det ligger
  // under samma prefix och är också POST.
  const registry = await getRegistry();
  for (const p of registry.ai ?? []) {
    if (p.abort?.length && matches(details.url, p.abort)) {
      await noteAborted(details.tabId, 'network');
      return;
    }
  }

  const provider = await providerFor(details.url);
  if (!provider) return;

  const state = await readState();
  const key = String(details.tabId);
  const pending = new Set(state.tabs[key]?.pending ?? []);
  const wasIdle = pending.size === 0;

  pending.add(details.requestId);
  state.tabs[key] = { providerId: provider.id, pending: [...pending] };

  // Bara en flik som användaren faktiskt tittar på får ta över styrningen.
  // Tidigare sattes den här av varje request, vilket lät en bakgrundsflik som
  // råkade generera rycka kontrollen från fliken man satt i.
  if (await isTabActive(details.tabId)) state.activeAiTabId = details.tabId;

  // Requesten kom — den väntande ångerknappen från DOM-sensorn behövs inte.
  delete state.pendingSend?.[key];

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
      log(`${provider.id}: klart i flik ${details.tabId}, men styrande flik är ` +
          `${latest.activeAiTabId} — ignoreras (regel 5)`);
      return;
    }
    log(`${provider.id}: klart i flik ${details.tabId}, styrande flik är ` +
        `${latest.activeAiTabId} — agerar`);

    log(`${provider.id}: KLART (flik ${details.tabId})`);
    handlers.onIdle({ providerId: provider.id, tabId: details.tabId, signal: 'network' });
  }, GRACE_MS);
}

// ------------------------------------------------------------ fokus (regel 5)

async function isTabActive(tabId) {
  try {
    const tab = await chrome.tabs.get(tabId);
    return !!tab?.active;
  } catch {
    return false;
  }
}

/**
 * Regel 5: bara den aktiva eller senast använda AI-fliken styr musiken.
 *
 * "Senast använd" måste betyda senast tittad på, inte senast begärd. Att kräva
 * att fliken är i fokus just när svaret blir klart vore fel åt andra hållet —
 * då hade man aldrig fått tystnad, eftersom man typiskt hunnit byta till editorn.
 */
async function noteFocusedTab(tabId) {
  let tab;
  try { tab = await chrome.tabs.get(tabId); } catch { return; }
  if (!tab?.url) return;

  const registry = await getRegistry();
  const isAi = (registry.ai ?? []).some(p => matches(tab.url, p.match));
  if (!isAi) return;

  const state = await readState();
  if (state.activeAiTabId === tabId) return;
  log(`styrande AI-flik: ${state.activeAiTabId} → ${tabId}`);
  state.activeAiTabId = tabId;
  await writeState(state);
}

function initFocusTracking() {
  chrome.tabs.onActivated.addListener(({ tabId }) => { noteFocusedTab(tabId); });

  chrome.windows.onFocusChanged.addListener(async windowId => {
    if (windowId === chrome.windows.WINDOW_ID_NONE) return;
    try {
      const [tab] = await chrome.tabs.query({ active: true, windowId });
      if (tab?.id != null) noteFocusedTab(tab.id);
    } catch { /* fönstret hann stängas */ }
  });
}

// ------------------------------------------------------------ DOM-send (regel: återuppta i tid)

/**
 * Uppmätt tid från Enter till att completion-requesten går ut: 71, 80, 71 —
 * och 4081 ms. Väntar vi på requesten sitter användaren med dämpad musik i fyra
 * sekunder efter att ha tryckt Enter i det fjärde fallet.
 *
 * Därför återupptas musiken på DOM-signalen, och requesten får bekräfta i
 * efterhand. Kommer ingen request var det inget riktigt skick, och vi dämpar igen.
 */
export async function noteUserSent(tabId, confirmWithinMs = 10000) {
  const state = await readState();
  const key = String(tabId);

  state.activeAiTabId = tabId;
  state.pendingSend = { ...(state.pendingSend ?? {}), [key]: Date.now() };
  await writeState(state);

  handlers.onGenerating({ providerId: state.tabs[key]?.providerId ?? 'okänd', tabId, signal: 'dom-send' });

  // confirmWithinMs 0 betyder att providern inte har någon request som kan
  // bekräfta skicket. Claude Code strömmar över WebSocket, som webRequest inte
  // ser, och ångerknappen nedan hade då alltid löst ut — tio sekunder in i ett
  // svar som fortfarande skrevs.
  if (!confirmWithinMs) return;

  setTimeout(async () => {
    const latest = await readState();
    if (!latest.pendingSend?.[key]) return;              // requesten kom, allt väl
    if ((latest.tabs[key]?.pending ?? []).length > 0) return;

    delete latest.pendingSend[key];
    await writeState(latest);
    log(`ingen request efter ${confirmWithinMs} ms — det var inget skick, dämpar igen`);
    handlers.onIdle({ providerId: 'okänd', tabId, signal: 'dom-send-rollback' });
  }, confirmWithinMs);
}

/**
 * Vilken provider gäller för en given flik? Används av DOM-sensorn.
 *
 * Första träffen vinner, så ordningen i registret är betydelsebärande: den mer
 * specifika posten måste ligga först. `claude-code` före `claude`, eftersom
 * claudes `*://claude.ai/*` matchar även `/code/`.
 */
export async function providerForTabUrl(url) {
  const registry = await getRegistry();
  return (registry.ai ?? []).find(p => matches(url, p.match)) ?? null;
}

/**
 * Tier 2: stopp-knappen dök upp. Bara för providers utan nätverkssignal — se
 * `completion: "dom"` i registret.
 */
export async function noteDomGenerating(tabId, providerId) {
  const state = await readState();
  const key = String(tabId);

  // Fanns ett färskt skick bekräftar stopp-knappen samma tur, den startar ingen ny.
  // Utan den här grenen annonseras turen två gånger och musiken återupptas två
  // gånger. Debouncen i act() räcker inte: den är 250 ms, och knappen är uppmätt
  // till 261–262 ms efter Enter. Och i det uppmätta fallet där miljön provisioneras
  // dröjde den 3639 ms — ingen tidsgräns fångar det. Idempotensen hör till turen.
  //
  // Fönstret finns ändå, för providers med confirmWithinMs 0 har ingen ångertimer
  // som städar pendingSend. En post som blir liggande skulle annars svälja nästa
  // turs signal, och musiken kom aldrig tillbaka — värre än den dubblering vi
  // rättar. Tilltaget i förhållande till 3639 ms, snålt mot en hel session.
  const sentAt = state.pendingSend?.[key];
  const bekräftarSkick = typeof sentAt === 'number' && Date.now() - sentAt < SEND_CONFIRM_WINDOW_MS;

  state.tabs[key] = { providerId, pending: ['dom'] };
  delete state.pendingSend?.[key];
  if (await isTabActive(tabId)) state.activeAiTabId = tabId;
  await writeState(state);

  if (bekräftarSkick) {
    log(`${providerId}: stopp-knappen bekräftar skicket (flik ${tabId})`);
    return;
  }

  log(`${providerId}: GENERERAR (flik ${tabId}, stopp-knappen)`);
  handlers.onGenerating({ providerId, tabId, signal: 'dom-stopbutton' });
}

/** Tier 2: stopp-knappen försvann — turen är slut. */
export async function noteDomIdle(tabId, providerId) {
  const state = await readState();
  const key = String(tabId);

  // Försvann den utan att ha synts har vi ingen tur att avsluta. Kan hända vid
  // sidladdning, och ska inte dämpa musiken av sig självt.
  if (!(state.tabs[key]?.pending ?? []).length) return;

  state.tabs[key] = { providerId, pending: [] };
  delete state.pendingSend?.[key];
  await writeState(state);

  if (state.activeAiTabId !== tabId) {
    log(`${providerId}: klart i flik ${tabId}, men styrande flik är ` +
        `${state.activeAiTabId} — ignoreras (regel 5)`);
    return;
  }

  // Inget extra andrum här. Det finns för att en tur kan bestå av två strömmar i
  // följd; stopp-knappen känner inte till strömmar, den känner till turen — och
  // sensorn har redan väntat ut sitt eget stabiliseringsfönster.
  log(`${providerId}: KLART (flik ${tabId}, stopp-knappen)`);
  handlers.onIdle({ providerId, tabId, signal: 'dom-stopbutton' });
}

// ------------------------------------------------------------ registrering

function addListeners(urls) {
  if (!urls.length) return;
  const filter = { urls, types: ['xmlhttprequest', 'other'] };
  chrome.webRequest.onBeforeRequest.addListener(d => { onRequestStart(d); }, filter);
  chrome.webRequest.onCompleted.addListener(d => { onRequestEnd(d); }, filter);
  chrome.webRequest.onErrorOccurred.addListener(d => { onRequestEnd(d); }, filter);
}

/**
 * Lyssnarna måste registreras synkront när workern startar. Den kan somna när
 * som helst, och ett filter som sätts efter ett await hinner missa events.
 *
 * Därför filtret från manifestets host_permissions, som går att läsa synkront.
 * `<all_urls>` fungerar tekniskt men får Chrome att varna — med rätta: att be om
 * att se all trafik när man bara har rätt till tretton domäner är att begära mer
 * än man behöver, och det syns i en butiksgranskning.
 *
 * Origins användaren lagt till själv registreras strax efter. De kan i värsta
 * fall missa ett event under den första bråkdelen av en workerstart; nästa tur
 * fångas.
 */
export function initAiDetection(callbacks) {
  handlers = { ...handlers, ...callbacks };

  if (!chrome.webRequest) {
    log('webRequest-behörighet saknas — AI-detektionen är av');
    return false;
  }

  const fromManifest = chrome.runtime.getManifest().host_permissions ?? [];
  addListeners(fromManifest);

  // Loopback är beviljad för att nå desktop-appen, inte för att observeras. Utan
  // filtret sitter detektionen och tittar på trafik mot användarens egen maskin —
  // ofarligt, men i strid med det enda löftet som gör behörighetsmodellen värd
  // något: Flow ser aldrig adresser till tjänster du inte valt.
  const observable = origins => (origins ?? [])
    .filter(o => !fromManifest.includes(o) && o !== LOOPBACK_ORIGIN);

  chrome.permissions.getAll().then(({ origins }) => {
    const extra = observable(origins);
    if (extra.length) {
      addListeners(extra);
      log(`lyssnar även på ${extra.length} tillagd(a) origin(s)`);
    }
  }).catch(() => { /* tyst */ });

  chrome.permissions.onAdded.addListener(({ origins }) => {
    addListeners(observable(origins));
  });

  initFocusTracking();

  log(`AI-detektion aktiv (${fromManifest.length} domäner)`);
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
  const [state, registry] = await Promise.all([readState(), getRegistry()]);
  return {
    hasWebRequest: !!chrome.webRequest,
    registryVersion: registry.version,
    activeAiTabId: state.activeAiTabId,
    tabs: state.tabs,
    providers: (registry.ai ?? []).map(p => ({ id: p.id, label: p.label, signal: 'network' })),
  };
}

function log(...a) { console.log('[Flow/ai]', ...a); }
