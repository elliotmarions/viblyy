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

import { getRegistry, matchesPatterns as matches } from './registry.js';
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

// Matchningen ligger i registry.js. Vi matchar själva i stället för att låta
// webRequest filtrera, eftersom lyssnaren måste registreras synkront vid start —
// innan registret hunnit läsas in.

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
  return stored[STATE_KEY] ?? { tabs: {}, activeAiTabId: null, pinnedAiTabId: null, lastTransition: 0 };
}

async function writeState(state) {
  await chrome.storage.session.set({ [STATE_KEY]: state });
}

// ------------------------------------------------------------ regel 5: vem styr

/**
 * Vilken flik får röra musiken just nu?
 *
 * En låsning slår alltid fokus. `?? null` för att ett tillstånd som skrevs innan
 * fältet fanns har `undefined` där, och `undefined !== tabId` hade sett ut som en
 * låsning till ingenting — alltså tystnad i stället för automatik.
 */
function controllingTab(state) {
  return state.pinnedAiTabId ?? state.activeAiTabId ?? null;
}

/**
 * Ingen styrande flik alls — slå upp den användaren faktiskt tittar på.
 *
 * Läget uppstår vid webbläsarstart och efter att den styrande fliken stängts:
 * varken `onActivated` eller `onFocusChanged` fyrar för ett tillstånd som inte
 * ändrat sig, så sitter man redan i en AI-flik när Flow vaknar vet Flow det inte.
 *
 * Frestelsen är att låta den första signalen ta kontrollen i stället. Det ser ut att
 * fungera och gör fel sak precis när det spelar roll: den första signalen kommer
 * lika gärna från bakgrundsfliken som skriver för sig själv, och då är kontrollen
 * given till fliken man inte tittar på. Här slås fokus upp i stället för att gissas.
 */
async function adoptFocusedAiTab(state) {
  try {
    const [tab] = await chrome.tabs.query({ active: true, lastFocusedWindow: true });
    if (tab?.id == null || !tab.url) return;
    const registry = await getRegistry();
    if (!(registry.ai ?? []).some(p => matches(tab.url, p.match))) return;
    state.activeAiTabId = tab.id;
    log(`ingen styrande flik — tar den fokuserade AI-fliken ${tab.id}`);
  } catch { /* regel 4 */ }
}

/**
 * Låt en flik ta över styrningen, om den får.
 *
 * Har användaren låst en flik tar ingen över, punkt. Annars krävs att fliken
 * faktiskt är den man tittar på — en bakgrundsflik som råkar generera ska inte
 * rycka kontrollen från fliken man sitter i.
 *
 * Att ingen tar över är ett giltigt utfall. Är ingen AI-flik fokuserad heller rör
 * Flow inte musiken den turen, och det är rätt: hellre en utebliven dämpning än en
 * dämpning som kommer ur en flik användaren inte ens tittar på. Nästa tur i en
 * fokuserad flik sätter styrningen.
 */
async function claimControl(state, tabId) {
  if ((state.pinnedAiTabId ?? null) !== null) return;
  if (await isTabActive(tabId)) { state.activeAiTabId = tabId; return; }
  if (state.activeAiTabId == null) await adoptFocusedAiTab(state);
}

/**
 * Får den här fliken agera, eller ska signalen bara bokföras?
 *
 * Bokföringen sker alltid — turen pågår oavsett vem som tittar, och tappar vi den
 * står fliken kvar som genererande för alltid. Det är bara musiken som är
 * förbehållen den styrande fliken.
 */
function mayAct(state, tabId, providerId, what) {
  const styrande = controllingTab(state);
  if (styrande === tabId) return true;
  log(`${providerId}: ${what} i flik ${tabId}, men styrande flik är ${styrande} — ` +
      `musiken rörs inte (regel 5${(state.pinnedAiTabId ?? null) !== null ? ', låst' : ''})`);
  return false;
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

  // Bokföringen ovan gäller oavsett vem som styr — turen är slut i den fliken. Men
  // ett avbrott i en flik som inte styr musiken är inte heller ett skäl att dämpa.
  if (!mayAct(state, tabId, providerId, 'avbrutet')) return;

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
  await claimControl(state, details.tabId);

  // Requesten kom — den väntande ångerknappen från DOM-sensorn behövs inte.
  delete state.pendingSend?.[key];

  await writeState(state);

  if (!wasIdle) return;

  // Regel 5 gäller åt BÅDA hållen, sedan 2026-08-14. Den satt bara på dämpningen
  // förr, och asymmetrin var det som förstörde flowet med två AI-flikar öppna: en
  // bakgrundsflik som började skriva tog tillbaka musiken mitt i ditt läsande, och
  // när samma flik blev klar stoppades dämpningen av regeln — så musiken låg kvar
  // uppe till nästa gång DIN flik gjorde en hel tur.
  if (!mayAct(state, details.tabId, provider.id, 'genererar')) return;

  log(`${provider.id}: GENERERAR (flik ${details.tabId})`);
  handlers.onGenerating({ providerId: provider.id, tabId: details.tabId, signal: 'network' });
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

    // Regel 5: bara den styrande AI-fliken rör musiken. En bakgrundsflik som blir
    // klar med ett gammalt svar får inte dämpa medan du jobbar i en annan.
    if (!mayAct(latest, details.tabId, provider.id, 'klart')) return;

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

  // Låsningen är hela poängen: att titta på en annan AI-flik ska inte flytta
  // styrningen. Utan den här raden hade valet i popupen släppt så fort man
  // klickade sig över för att läsa vad den andra fliken kommit fram till.
  if ((state.pinnedAiTabId ?? null) !== null) return;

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

  // Ett skick är den starkaste viljeyttringen som finns — användaren skrev i den
  // här fliken, just nu — och tar därför över styrningen utan att fliken behöver
  // vara `active`. Utom när en annan flik är låst: då är valet redan gjort, och
  // det ska inte gå att köra runt genom att skriva någon annanstans.
  const pinned = state.pinnedAiTabId ?? null;
  if (pinned !== null && pinned !== tabId) {
    log(`skick i flik ${tabId}, men flik ${pinned} är låst — musiken rörs inte`);
    return;
  }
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

    // Tio sekunder är gott om tid för att byta flik eller låsa en annan. Ångrar vi
    // ett skick som inte längre styr musiken dämpar vi något som inte är vårt.
    if (!mayAct(latest, tabId, 'okänd', 'ånger')) return;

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
  await claimControl(state, tabId);
  await writeState(state);

  if (bekräftarSkick) {
    log(`${providerId}: stopp-knappen bekräftar skicket (flik ${tabId})`);
    return;
  }

  if (!mayAct(state, tabId, providerId, 'genererar')) return;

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

  if (!mayAct(state, tabId, providerId, 'klart')) return;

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

  // En låsning till en stängd flik är värre än ingen låsning: `controllingTab`
  // svarar med ett id som aldrig kan matcha, och då rör Flow aldrig musiken igen.
  // Tyst, och utan något i gränssnittet som förklarar varför.
  if ((state.pinnedAiTabId ?? null) === tabId) {
    state.pinnedAiTabId = null;
    log(`den låsta fliken ${tabId} stängdes — styrningen följer fokus igen`);
  }
  await writeState(state);
}

// ------------------------------------------------------------ välj styrande flik

/**
 * Öppna AI-flikar, för väljaren i popupen.
 *
 * `chrome.tabs.query({})` räknar upp allt, men `url` och `title` fylls bara i för
 * origins vi har host permission till — samma regel som i `findAudibleTabs`. Vi
 * filtrerar dessutom på att fliken matchar en provider, så det som lämnar den här
 * funktionen är aldrig något annat än AI-flikar.
 *
 * Titeln följer med för att den är det enda som skiljer två flikar på samma tjänst
 * åt. "Claude" och "Claude" är obrukbart när valet är hela poängen.
 */
export async function listAiTabs() {
  const [registry, state] = await Promise.all([getRegistry(), readState()]);

  let tabs = [];
  try { tabs = await chrome.tabs.query({}); } catch { /* regel 4 */ }

  const out = [];
  for (const tab of tabs) {
    if (tab.id == null || !tab.url) continue;
    const provider = (registry.ai ?? []).find(p => matches(tab.url, p.match));
    if (!provider) continue;
    out.push({
      id: tab.id,
      providerId: provider.id,
      label: provider.label ?? provider.id,
      title: tab.title ?? '',
      active: !!tab.active,
    });
  }

  return {
    tabs: out,
    pinnedTabId: state.pinnedAiTabId ?? null,
    controllingTabId: controllingTab(state),
  };
}

/**
 * Lås styrningen till en flik, eller släpp den med `null`.
 *
 * Ligger i `storage.session` och inte i `storage.local` med flit. Ett flik-id
 * betyder ingenting efter en omstart av webbläsaren — det pekar då på någon annans
 * flik, eller på ingen — och en låsning som överlever sitt eget föremål är exakt
 * den sortens tysta fel som är svårast att förstå.
 */
export async function setPinnedAiTab(tabId) {
  const state = await readState();
  state.pinnedAiTabId = tabId ?? null;

  // Låsningen sätter också fokusspåret. Släpper man den efteråt ska styrningen
  // ligga kvar där man valde, inte hoppa tillbaka till någon flik man råkade
  // titta på för en halvtimme sedan.
  if (tabId != null) state.activeAiTabId = tabId;

  await writeState(state);
  log(tabId == null
    ? 'låsningen släppt — styrningen följer den flik du senast använde'
    : `flik ${tabId} styr musiken tills låsningen släpps`);
  return listAiTabs();
}

/** Används av popupen för att visa vilken signal som faktiskt bär just nu. */
export async function detectionStatus() {
  const [state, registry] = await Promise.all([readState(), getRegistry()]);
  return {
    hasWebRequest: !!chrome.webRequest,
    registryVersion: registry.version,
    activeAiTabId: state.activeAiTabId,
    pinnedAiTabId: state.pinnedAiTabId ?? null,
    controllingTabId: controllingTab(state),
    tabs: state.tabs,
    providers: (registry.ai ?? []).map(p => ({ id: p.id, label: p.label, signal: 'network' })),
  };
}

function log(...a) { console.log('[Flow/ai]', ...a); }
