/**
 * Flow — service worker
 *
 * I steg 1 gör den bara en sak: hittar flikar som spelar ljud, injicerar
 * music-agent och skickar kommandon till den. AI-detektionen kopplas på i steg 2.
 *
 * MV3-workern somnar när som helst. Ingenting viktigt får bo i en modulvariabel —
 * allt som ska överleva ligger i chrome.storage.session.
 */

import {
  initAiDetection, forgetTab, detectionStatus, noteUserSent, noteAborted, providerForTabUrl,
  noteDomGenerating, noteDomIdle, listAiTabs, setPinnedAiTab,
} from './ai-detector.js';
import {
  initRegistryUpdates, refreshNow, registryInfo, setRegistryUrl, musicProviderFor,
} from './registry.js';
import {
  initDesktopLink, desktopDuck, desktopRestore, desktopPause, desktopResume,
  desktopInfo, desktopConnected, enableDesktop, disableDesktop, LOOPBACK_ORIGIN,
} from './desktop-link.js';

const SESSION_KEY = 'flow/session';

/**
 * Reglaget "dämpa till" går inte till 0, och det är ett produktbeslut lika mycket som
 * ett tekniskt: 0 är inte en dämpning utan tystnad, och tystnad har Flow redan en
 * kontroll för — pausläget, som dessutom gör det spelaren förväntar sig i stället för
 * att låta den spela vidare för döva öron.
 *
 * Tekniskt tar golvet bort den enda väg genom gränssnittet som leder in i nollfällan:
 * `chrome.tabs.query({ audible: true })` slutar räkna fliken först vid EXAKT noll —
 * uppmätt i riktig Chromium 2026-08-20 är 0.004 fortfarande ljudande — och tappens
 * `isPlaying` kräver också bara volym över noll. 1 % av en normal volym landar på
 * ~0.008 och håller sig därmed på rätt sida om båda.
 *
 * Fällan är rättad i sig (`heldByPreview` i tappen, `alsoTabs` i `preview`), och de
 * rättelserna står kvar: golvet stänger vägen dit, de tar bort klassen. Ett värde kan
 * fortfarande nå 0 den vägen som inte går genom reglaget — `duck()` med en sparad
 * nolla från en äldre version, till exempel — och därför golvas värdet vid inläsning
 * och inte bara i popupen.
 */
const MIN_DUCK_VOLUME = 0.01;

const floorDuck = s => (
  typeof s.duckVolume === 'number' && s.duckVolume < MIN_DUCK_VOLUME
    ? { ...s, duckVolume: MIN_DUCK_VOLUME }
    : s
);

const DEFAULTS = {
  enabled: true,
  mode: 'duck',              // 'duck' | 'pause'

  // Andel av den volym som spelar, inte en nivå att sänka till: 0.15 betyder
  // "dämpa till 15 % av nuvarande volym". Se `duck()` i media-tap.js om varför ett
  // absolut golv inte fungerar mot spelare med perceptuellt volymreglage.
  duckVolume: 0.15,

  // Asymmetriskt med flit, men mindre än förr. Ner i tystnad är något man sjunker
  // in i, så den får ta tid. Tillbaka upp sker för att du precis skickat ett
  // meddelande och vill ha musiken igen — men 450 ms lät som ett påslag och inte
  // som en fade, särskilt bredvid nedgången på 900. Uppgången är den man hör
  // tydligast: örat märker att ljud kommer långt före att ljud försvinner.
  fadeOutMs: 900,
  fadeInMs: 800,
  resumeMode: 'respect-manual',   // 'respect-manual' | 'always'
  target: 'all',             // 'all' | 'active-only'

  // Gränssnittets ljusläge. 'system' stämplar ingenting på <html> och låter
  // prefers-color-scheme råda — se theme-init.js. Ligger bland inställningarna och
  // inte i en egen nyckel för att få persistens och meddelandevägen gratis; workern
  // själv bryr sig inte om värdet.
  theme: 'system',           // 'system' | 'light' | 'dark'
};

// ------------------------------------------------------------ state

async function getState() {
  const stored = await chrome.storage.session.get(SESSION_KEY);
  return { ...DEFAULTS, diagnostics: [], ...(stored[SESSION_KEY] ?? {}) };
}

async function setState(patch) {
  const next = { ...(await getState()), ...patch };
  await chrome.storage.session.set({ [SESSION_KEY]: next });
  return next;
}

/**
 * Nycklar som koden äger och som inget gränssnitt kan ställa in.
 *
 * De hamnade i lagret ändå: `settings`-patchen skriver tillbaka hela det
 * DEFAULTS-fyllda objektet, så första gången någon rörde en knapp i popupen
 * frös en kopia av rampernas längd i chrome.storage.local. Efter det vinner
 * kopian över DEFAULTS för alltid, och en ändring här hade inte hörts — ett
 * tyst nollanrop av samma sort som `Math.min`-dämpningen 2026-08-12.
 *
 * De rensas därför både vid läsning (så gamla installationer tinar) och före
 * skrivning (så nya inte fryser igen).
 */
const CODE_OWNED = ['fadeOutMs', 'fadeInMs'];

async function readStoredSettings() {
  const stored = await chrome.storage.local.get('flow/settings');
  const settings = { ...(stored['flow/settings'] ?? {}) };
  for (const key of CODE_OWNED) delete settings[key];
  return settings;
}

async function persistSettings(next) {
  const clean = floorDuck({ ...next });
  for (const key of CODE_OWNED) delete clean[key];
  await chrome.storage.local.set({ 'flow/settings': clean });
  return { ...DEFAULTS, ...clean };
}

async function getSettings() {
  return floorDuck({ ...DEFAULTS, ...(await readStoredSettings()) });
}

// ------------------------------------------------------------ musikflikar

/**
 * Hittar flikar som faktiskt spelar ljud just nu.
 *
 * `audible` är inte ett känsligt fält och kräver därför inte "tabs"-permissionen,
 * som hade gett installationsvarningen "Läs din webbhistorik". `url` fylls däremot
 * bara i för origins användaren redan gett oss host permission för — vilket
 * passar bra: vi ser aldrig adresser till tjänster användaren inte valt.
 */
async function findAudibleTabs() {
  let tabs = [];
  try {
    tabs = await chrome.tabs.query({ audible: true, muted: false });
  } catch (e) {
    log('kunde inte lista flikar', e);
    return { granted: [], blocked: [] };
  }

  // Saknas host permission för en flik döljer Chrome dess url. Det är skillnaden
  // mellan "inget spelar" och "något spelar men vi får inte röra det" — och de två
  // fallen får inte se likadana ut. Annars läser användaren "ingen musik hittad"
  // och får aldrig veta att det bara handlar om åtkomst.
  const granted = [], blocked = [];
  for (const t of tabs) {
    if (t.id == null) continue;
    if (t.url && /^https?:/.test(t.url)) granted.push(t);
    else blocked.push(t);
  }
  return { granted, blocked };
}

/**
 * Injicerar agenten. Idempotent — agenten själv nekar dubbelinstallation, så det
 * är ofarligt att kalla den vid varje kommando i stället för att bokföra vilka
 * flikar som redan har den. Bokföring hade inte överlevt att workern somnar ändå.
 */
async function ensureAgent(tabId) {
  try {
    // Tappen först: den måste finnas innan bron börjar skicka kommandon.
    await chrome.scripting.executeScript({
      target: { tabId, allFrames: true },
      files: ['src/content/media-tap.js'],
      world: 'MAIN',
    });
    await chrome.scripting.executeScript({
      target: { tabId, allFrames: true },
      files: ['src/content/music-agent.js'],
    });
    return true;
  } catch (e) {
    // Saknad host permission, chrome://-sida, eller flik som just stängts.
    // Regel 4: logga tyst, gör ingenting.
    log(`kunde inte injicera i flik ${tabId}`, e?.message ?? e);
    return false;
  }
}

const TAP_ID = 'flow-media-tap';
const BRIDGE_ID = 'flow-music-agent';
const SENSOR_ID = 'flow-ai-sensor';

/**
 * Registrerar tappen att köra vid document_start på alla insläppta origins.
 *
 * Injicering i efterhand räcker inte: patchar vi prototyperna först när sidan
 * redan skapat sitt ljudelement fångar vi det inte förrän sidan råkar röra det
 * igen. Vid document_start finns vi på plats före allt sidan gör.
 *
 * Serialiserad. Funktionen anropas från fem håll — workerstart, onInstalled,
 * onStartup och båda permissions-händelserna — och minst två av dem sammanfaller
 * regelmässigt, eftersom att bevilja en origin väcker workern. Två samtidiga varv
 * läser samma tomma lista och registrerar båda, varpå det andra dör på "Duplicate
 * script ID". Kön gör att det inte kan hända. `catch` före `then` så att ett
 * misslyckat varv inte blockerar kön för alltid.
 */
let queue = Promise.resolve();

function syncRegisteredScripts() {
  queue = queue.catch(() => {}).then(syncNow);
  return queue;
}

async function syncNow() {
  const { origins } = await chrome.permissions.getAll();

  // Loopback är beviljad för att nå desktop-appen, inte för att injiceras i. Utan
  // filtret hade varje lokal utvecklingsserver på 127.0.0.1 fått våra content
  // scripts — och det är inte vad användaren sa ja till.
  const matches = (origins ?? []).filter(o => o !== LOOPBACK_ORIGIN);

  // Avregistrera bara det som faktiskt finns.
  //
  // unregisterContentScripts är atomisk: listar man ett ID som inte existerar
  // kastar den och tar bort ingenting. Då kraschar den efterföljande
  // registreringen på dubbletter, båda felen sväljs, och de gamla skripten blir
  // kvar. Nettoeffekten är att varje NY content script-fil aldrig registreras —
  // tyst, och likadant för alla framtida filer.
  try {
    const existing = await chrome.scripting.getRegisteredContentScripts();
    const ours = existing.filter(s => [TAP_ID, BRIDGE_ID, SENSOR_ID].includes(s.id)).map(s => s.id);
    if (ours.length) await chrome.scripting.unregisterContentScripts({ ids: ours });
  } catch (e) {
    log('kunde inte avregistrera tidigare content scripts', e?.message ?? e);
  }

  if (!matches.length) return;

  try {
    await chrome.scripting.registerContentScripts([
      {
        id: TAP_ID,
        matches,
        js: ['src/content/media-tap.js'],
        runAt: 'document_start',
        world: 'MAIN',
        allFrames: true,
        persistAcrossSessions: true,
      },
      {
        id: BRIDGE_ID,
        matches,
        js: ['src/content/music-agent.js'],
        runAt: 'document_start',
        allFrames: true,
        persistAcrossSessions: true,
      },
      {
        id: SENSOR_ID,
        matches,
        js: ['src/content/ai-sensor.js'],
        // document_idle: kompositionsfältet finns inte vid document_start, och
        // sensorn behöver bara vara på plats innan användaren hinner skriva.
        runAt: 'document_idle',
        allFrames: false,
        persistAcrossSessions: true,
      },
    ]);
    log(`content scripts registrerade för ${matches.length} origin(s)`);
  } catch (e) {
    log('kunde inte registrera content scripts', e?.message ?? e);
  }
}

chrome.runtime.onInstalled.addListener(syncRegisteredScripts);
chrome.runtime.onStartup.addListener(syncRegisteredScripts);
chrome.permissions.onAdded.addListener(syncRegisteredScripts);
chrome.permissions.onRemoved.addListener(syncRegisteredScripts);

async function command(tabId, payload) {
  try {
    return await chrome.tabs.sendMessage(tabId, { channel: 'flow/music-cmd', ...payload });
  } catch (e) {
    trace(`kommandot nådde inte flik ${tabId}: ${e?.message ?? e}`);
    return null;
  }
}

/**
 * Kör ett kommando mot alla ljudande flikar och samlar svaren.
 *
 * Försöker alltid prata först och injicera sedan. Tidigare kördes executeScript
 * två gånger per flik före varje kommando, vilket var slöseri i normalfallet
 * — content scripten registreras numera vid document_start — och direkt kännbart
 * när volymreglaget skickar dussintals kommandon i sekunden.
 */
/**
 * En pausad flik låter inte, och `audible: true` hittar den därför aldrig igen.
 * Pausläget blir en enkelriktad väg om vi bara frågar Chrome vad som spelar just nu:
 * musiken stannar när svaret är klart och kommer aldrig tillbaka, eftersom `resume`
 * skickas till en lista som pausen själv gjorde tom. Dämpningen slipper det bara
 * för att en nedskruvad flik fortfarande låter.
 *
 * Pausläget bär därför med sig sina egna flikar. De slås upp på nytt i stället för
 * att vi litar på det vi sparade: en flik kan ha hunnit stängas, och `url` fylls i
 * bara för origins vi har host permission till — samma regel som i findAudibleTabs.
 */
async function withPausedTabs(granted, ids) {
  if (!ids.length) return granted;

  const tabs = [...granted];
  const seen = new Set(granted.map(t => t.id));
  for (const id of ids) {
    if (seen.has(id)) continue;
    try {
      const tab = await chrome.tabs.get(id);
      if (tab?.url && /^https?:/.test(tab.url)) { tabs.push(tab); seen.add(id); }
    } catch { /* fliken finns inte längre — regel 4 */ }
  }
  return tabs;
}

async function broadcast(payload, alsoTabs = []) {
  const { granted, blocked } = await findAudibleTabs();
  const results = [];
  for (const tab of await withPausedTabs(granted, alsoTabs)) {
    const forTab = await withProviderOptions(payload, tab);
    let res = await command(tab.id, forTab);
    if (res === null && await ensureAgent(tab.id)) {
      res = await command(tab.id, forTab);
    }
    if (res) results.push({ tabId: tab.id, origin: safeOrigin(tab.url), ...res });
  }

  // En statusförfrågan är en fråga, inte en handling. Att den loggade "ingen flik
  // spelar ljud" gjorde en avläsning oskiljbar från en misslyckad dämpning — och
  // eftersom `flowStatus()` går genom samma väg såg felsökningen av något helt annat
  // ut som ett musikfel. Tystnaden här är alltså inte kosmetik: raden påstod något
  // om ett kommando som aldrig gavs.
  if (!results.length && payload.cmd !== 'status') {
    if (blocked.length) {
      log(`${blocked.length} flik(ar) spelar ljud men Flow saknar åtkomst till dem. ` +
          `Öppna inställningarna och släpp in tjänsten: chrome-extension://${chrome.runtime.id}/src/ui/options.html`);
    } else if (desktopConnected()) {
      // Utan den här grenen loggar Flow "ingen flik spelar ljud" i samma stund som
      // den dämpar Spotifys skrivbordsapp. Webblagret vet inte om desktop-lagret,
      // och den okunskapen får inte läcka ut som ett påstående om att inget hände.
      log('ingen flik spelar ljud — kommandot gick till desktop-appen');
    } else {
      log('ingen flik spelar ljud');
    }
  }
  return results;
}

/**
 * Lägger provider-specifika värden till ett kommando.
 *
 * Kunskapen om enskilda spelare hör hemma i registret, inte som konstanter i
 * tappen. `reassertWhileDucked` finns för att www.youtube.com skriver tillbaka
 * sitt eget sparade volymvärde efter en dämpning — se noten i registerposten —
 * och den spärren får aldrig gälla spelare som beter sig, eftersom den innebär
 * att tappen tar tillbaka volymen utan att titta på vilket värde den landat på.
 *
 * Bara `duck` bär värdet. Det är där tappen börjar bevaka elementet, och att
 * skicka med det på restore hade satt en flagga som inget kommer att använda.
 */
async function withProviderOptions(payload, tab) {
  if (payload.cmd !== 'duck') return payload;
  try {
    const provider = await musicProviderFor(tab.url);
    if (provider?.reassertWhileDucked !== true) return payload;
    return { ...payload, reassertWhileDucked: true };
  } catch (e) {
    // Regel 4: registret får aldrig kunna stoppa en dämpning.
    log('kunde inte läsa provider-inställningar', e?.message ?? e);
    return payload;
  }
}

function safeOrigin(url) {
  try { return new URL(url).origin; } catch { return null; }
}

// ------------------------------------------------------------ publika operationer

/**
 * Desktop-appen får samma order som flikarna, men aldrig väntan.
 *
 * Den styr en annan uppsättning källor — program, inte flikar — så de två lagren
 * krockar inte. Att inte await:a är avsiktligt: en app som startats om och håller
 * på att svara får inte fördröja dämpningen av musiken i webbläsaren.
 *
 * Läget gäller nu båda lagren lika. Tidigare dämpade appen även när läget var
 * "pausa", eftersom SMTC inte fanns.
 */
async function duck() {
  const s = await getSettings();
  if (!s.enabled) return [];

  if (s.mode === 'pause') {
    desktopPause();
    const results = await broadcast({ cmd: 'pause' });

    // Enda spåret tillbaka till flikarna — se withPausedTabs. Bara de som faktiskt
    // hade något att pausa: en flik som redan stod stilla är inte vår att starta.
    await setState({ pausedTabs: results.filter(r => r.affected > 0).map(r => r.tabId) });
    return results;
  }

  // Lagren tolkar samma tal olika sedan 2026-08-12. Webblagret läser det som en
  // andel av nuvarande volym; appens `DuckAsync` läser det fortfarande som ett
  // absolut golv och returnerar utan åtgärd när processen redan ligger under det.
  // Följden är att en nedskruvad skrivbordsspelare inte dämpas — samma tysta
  // nollanrop som webblagret just lämnat. Att skicka två olika tal härifrån vore
  // att gömma skillnaden på fel sida av protokollet; den hör hemma i appen.
  desktopDuck({ volume: s.duckVolume, fadeMs: s.fadeOutMs });
  const results = await broadcast({ cmd: 'duck', volume: s.duckVolume, fadeMs: s.fadeOutMs });

  // Samma fälla som pausen och previewen, och den enda av de tre som var oupptäckt:
  // en flik vi dämpat kan falla under Chromes tröskel för `audible`, och då hittar
  // `restore` den inte igen. Risken växer med hur djupt användaren dämpar — vid
  // duckVolume 0 är den säker. Flikarna bokförs därför när vi dämpar dem.
  await setState({ duckedTabs: results.filter(r => r.affected > 0).map(r => r.tabId) });
  return results;
}

/**
 * Live preview från reglaget i popupen.
 *
 * Egna funktioner och inte inlinat i meddelandelyssnaren, av samma skäl som
 * `flowDuck` och `flowRestore` finns: previewvägen måste gå att köra från workerns
 * konsol utan popupen. Annars går "reglaget gör fel" inte att skilja från "popupen
 * skickar inget", och den skillnaden kostade fyra felsökningsrundor 2026-08-15.
 */
let previewsSinceRelease = 0;
let previewsMissed = 0;

async function preview(volume) {
  previewsSinceRelease++;

  // Previewen förstör sin egen sökning: en flik som dragits under Chromes tröskel är
  // inte längre `audible`. Bokföringen fanns för släppets skull, men fällan slår till
  // redan mitt i dragningen — nästa preview i samma drag letar i en lista dragningen
  // just tömt, och musiken följer inte med tillbaka upp.
  //
  // Uppmätt i riktig Chromium 2026-08-20: flaggan hänger kvar drygt en sekund efter
  // att volymen nått noll och slår sedan om. En dragning som stannar till i botten
  // passerar den gränsen med god marginal, och `broadcast` svarar då med tom lista.
  const { previewTabs = [] } = await getState();
  const results = await broadcast({ cmd: 'preview', volume }, previewTabs);

  // En rad per preview hade dränkt loggen — de kommer en per animationsruta. Att någon
  // av dem inte hittade en mottagare är däremot precis vad släppets rad behöver veta.
  if (!results.length) previewsMissed++;

  const ids = [...new Set([...previewTabs, ...results.map(r => r.tabId)])];
  if (ids.length !== previewTabs.length) await setState({ previewTabs: ids });
  return results;
}

/**
 * Reglaget släpptes. Går inte genom `restore()`: den frågar efter läge och
 * resumeMode, och en avslutad preview är varken en dämpning som tas tillbaka eller
 * en paus som släpps. Den lämnar bara tillbaka det den lånade, per element.
 */
async function previewEnd() {
  const s = await getSettings();
  const { previewTabs = [] } = await getState();
  const results = await broadcast({ cmd: 'preview-end', fadeMs: s.fadeInMs }, previewTabs);

  // En rad per släpp, och den svarar på hela beslutsträdet. Uteblir raden helt kom
  // släppet aldrig fram — då dog popupen innan den hann skicka. Står det 0 flik(ar)
  // hittade broadcast ingen mottagare. Står det 0 element nådde kommandot fram och
  // tappen valde att inte göra något. Tre olika fel som ser likadana ut för örat.
  const elements = results.reduce((n, r) => n + (r.affected ?? 0), 0);
  trace(`släpp efter ${previewsSinceRelease} preview(ar)` +
        `${previewsMissed ? ` (${previewsMissed} utan mottagare)` : ''}: ` +
        `${results.length} flik(ar), ${elements} element återställda`);
  previewsSinceRelease = 0;
  previewsMissed = 0;

  // Rensas oavsett utfall, av samma skäl som pausedTabs: en preview vi inte kunde
  // avsluta ska inte ligga kvar som en skuld vi betalar för evigt.
  if (previewTabs.length) await setState({ previewTabs: [] });
  return results;
}

/**
 * Flow stängs av: lämna tillbaka det vi håller, rör inte det användaren äger.
 *
 * Utan den här vägen blir en pågående dämpning kvar när Flow slås av. `restore()`
 * börjar med `if (!s.enabled) return []`, och ingenting lyssnar på att inställningen
 * ändras — svepet som hade räddat den körs bara vid laddning. Musiken stod alltså
 * kvar på dämpningsnivån tills användaren slog på Flow igen och skickade ett
 * meddelande, eller skruvade upp volymen för hand.
 *
 * Varför inte återanvända `restore()`: den frågar efter `resumeMode`, och `always`
 * hade tagit tillbaka även musik användaren pausat själv. Att stänga av Flow är
 * städning av vårt eget, inte en handling Flow utför på användarens musik — samma
 * skäl som `sweepStrandedTabs` har för att hårdkoda `respect-manual`. Båda
 * kommandona skickas av samma anledning som i `restore()`: en dämpning kan ha
 * slutat som en paus när spelaren vägrade sänkas, och volymvägen når inte dit.
 */
async function releaseAll() {
  const s = await getSettings();

  desktopRestore({ fadeMs: s.fadeInMs });
  desktopResume();

  const { duckedTabs = [], pausedTabs = [] } = await getState();
  const held = [...new Set([...duckedTabs, ...pausedTabs])];

  let affected = 0;
  for (const payload of [
    { cmd: 'restore', fadeMs: s.fadeInMs, mode: 'respect-manual' },
    { cmd: 'resume', mode: 'respect-manual' },
  ]) {
    const results = await broadcast(payload, held);
    affected += results.reduce((n, r) => n + (r.affected ?? 0), 0);
  }

  // Rensas oavsett utfall, av samma skäl som i `restore()`: en dämpning vi inte kunde
  // ta tillbaka ska inte ligga kvar som en skuld vi försöker betala för evigt.
  if (held.length) await setState({ duckedTabs: [], pausedTabs: [] });

  trace(`Flow av: ${affected} element tillbaka i ${held.length} bokförd(a) flik(ar)`);
  return { affected, held: held.length };
}

async function restore() {
  const s = await getSettings();
  if (!s.enabled) return [];

  if (s.mode === 'pause') {
    desktopResume();

    const { pausedTabs = [] } = await getState();
    const results = await broadcast({ cmd: 'resume', mode: s.resumeMode }, pausedTabs);

    // Rensas oavsett utfall, av samma skäl som appens `_pausedByUs`: en paus vi inte
    // kunde ta tillbaka ska inte ligga kvar som en skuld vi försöker betala för evigt.
    if (pausedTabs.length) await setState({ pausedTabs: [] });
    return results;
  }

  desktopRestore({ fadeMs: s.fadeInMs });
  const { duckedTabs = [] } = await getState();
  const results = await broadcast({ cmd: 'restore', fadeMs: s.fadeInMs, mode: s.resumeMode }, duckedTabs);
  if (duckedTabs.length) await setState({ duckedTabs: [] });

  // En flik kan ha pausats trots dämpningsläget: fallbacken nedan tar till pausen när
  // spelaren vägrar sänkas. Volymrampen ovan når inte dit — ett pausat element har
  // rätt volym och spelar ändå inte.
  const { pausedTabs = [] } = await getState();
  if (pausedTabs.length) {
    await broadcast({ cmd: 'resume', mode: s.resumeMode }, pausedTabs);
    await setState({ pausedTabs: [] });
  }
  return results;
}

// ------------------------------------------------------------ efter en omladdning

/**
 * Tar tillbaka dämpningar som stod kvar när tillägget laddades om.
 *
 * Att ladda om ett okompakterat tillägg kopplar bort de content scripts som redan
 * ligger i öppna flikar, och workern startar med tomt minne. Ingen tur tar därför
 * slut, ingen `restore` skickas, och en dämpning som pågick blir stående — musiken
 * strandar där den står tills användaren själv drar upp spelarens reglage.
 *
 * Uppmätt i riktig Chromium 2026-08-20 med `tools/probe-extension-reload.mjs`:
 *
 *   före omladdning:  volym 0.12, volumeBeforeDuck 0.80, duckedByUs true
 *   efter omladdning: den gamla bron svarar `Could not establish connection`, men
 *                     tappen i MAIN world lever kvar med exakt samma tre värden —
 *                     och en `restore` efter ny injicering tar musiken till 0.80
 *
 * Det motsäger det README påstod fram till i dag ("den nya tappen är tom"). MAIN
 * world är sidans egen värld och har ingen extension-kontext att ogiltigförklara,
 * så tappen överlever omladdningen med hela sitt minne. Den blir bara oåtkomlig
 * tills bron injiceras om. Värdet att gå tillbaka till fanns alltså hela tiden —
 * det saknades någon som bad om det.
 *
 * Varför sveper vi i stället för att låta nästa `duck` reda ut det: nästa dämpning
 * kommer först när användaren skickar nästa meddelande, och `duck()` hoppar över
 * element som redan är dämpade. Fram till dess låter musiken fel, och det var den
 * upplevelsen som kostade flera felsökningsrundor 2026-08-15 — varje försök
 * började med musiken nere från förra försöket.
 *
 * `respect-manual` i båda kommandona: tappen rör då bara element den själv dämpat
 * respektive pausat. Element användaren äger lämnas i fred, även när svepet råkar
 * gå över deras flik. Av samma skäl frågar svepet inte efter `enabled` — det är
 * städning av vårt eget, inte en handling Flow utför på användarens musik.
 */
async function sweepStrandedTabs() {
  let tabs = [];
  try {
    tabs = await chrome.tabs.query({});
  } catch (e) {
    log('kunde inte leta efter strandade dämpningar', e?.message ?? e);
    return { swept: 0, affected: 0 };
  }

  const s = await getSettings();
  let swept = 0, affected = 0;

  for (const tab of tabs) {
    // `url` fylls bara i för origins vi har host permission till — samma regel som i
    // findAudibleTabs, och samma gräns för vad vi får röra. Svepet kan inte gå på
    // `audible`: en flik dämpad till noll låter inte, och en pausad flik låter aldrig.
    if (tab.id == null || !tab.url || !/^https?:/.test(tab.url)) continue;

    // En bortkastad flik har ingen sida kvar som spelar. Att injicera i den hade
    // väckt den till liv för ingenting.
    if (tab.discarded) continue;

    // Injicering först, inte prat först. Efter en omladdning är bron i varje öppen
    // flik föräldralös, så `command` hade svarat null för allihop ändå.
    if (!await ensureAgent(tab.id)) continue;
    swept++;

    for (const payload of [
      { cmd: 'restore', fadeMs: s.fadeInMs, mode: 'respect-manual' },
      // En dämpning kan ha slutat som en paus: fallbacken pausar fliken när spelaren
      // vägrar sänkas. Volymvägen ovan når inte dit — ett pausat element har rätt
      // volym och spelar ändå inte. Samma par som i `restore()`.
      { cmd: 'resume', mode: 'respect-manual' },
    ]) {
      const res = await command(tab.id, payload);
      affected += res?.affected ?? 0;
    }
  }

  // En rad per laddning, alltid — även noll. Den svarar på hela beslutsträdet: uteblir
  // raden kom svepet aldrig igång, står det 0 flik(ar) fick vi inte röra någon, och
  // står det 0 element nådde kommandot fram och tappen hade inget att lämna tillbaka.
  // Samma lärdom som loggraden i `previewEnd`: tre olika fel som låter likadant.
  trace(`svep efter omladdning: ${affected} element tillbaka i ${swept} flik(ar)`);
  return { swept, affected };
}

/**
 * Svepet ska ske en gång per laddning av tillägget, inte varje gång workern vaknar.
 *
 * Markören ligger i `chrome.storage.session`, för det är den enda lagringen som har
 * exakt den livslängden: uppmätt 2026-08-20 i samma prov som ovan är
 * `chrome.storage.session` tömd efter en omladdning, medan `chrome.storage.local`
 * står kvar. Sömn tömmer den inte — hela `duckedTabs`-bokföringen vilar redan på det.
 *
 * `chrome.runtime.onInstalled` vore det uppenbara alternativet och fyrade mycket
 * riktigt med `reason: "update"` i provet. Men den fyrar inte vid webbläsarstart, och
 * skälet att svepa är inte att ett installationsskäl inträffat utan att minnet är
 * tomt medan sidorna fortsatte spela. Markören säger exakt det, och säger det utan
 * att vi behöver lita på vilket skäl Chrome väljer att kalla en omladdning för.
 */
const BOOT_KEY = 'flow/booted';

async function recoverAfterReload() {
  const stored = await chrome.storage.session.get(BOOT_KEY);
  if (stored[BOOT_KEY]) return { swept: 0, affected: 0 };

  // Skrivs före svepet, inte efter: två vändor får aldrig svepa samtidigt.
  await chrome.storage.session.set({ [BOOT_KEY]: Date.now() });
  return sweepStrandedTabs();
}

async function status() {
  const { granted, blocked } = await findAudibleTabs();
  const perTab = await broadcast({ cmd: 'status' });
  return {
    settings: await getSettings(),
    session: await getState(),
    audibleTabs: granted.map(t => ({ id: t.id, origin: safeOrigin(t.url), active: t.active })),
    // Flikar som låter men som vi inte fått åtkomst till. Origin är okänt just
    // därför att åtkomsten saknas — vi kan bara räkna dem.
    blockedTabs: blocked.map(t => ({ id: t.id, needsPermission: true })),
    grantedOrigins: (await chrome.permissions.getAll()).origins ?? [],
    detection: await detectionStatus(),
    // Samma lista som väljaren i popupen ritas ur. Ligger här för att `flowStatus()`
    // i workerns konsol ska kunna svara på "vilka flikar ser Flow?" — utan den går
    // en tom väljare inte att skilja från en trasig.
    aiTabs: await listAiTabs(),
    desktop: await desktopInfo(),
    agents: perTab,
  };
}

// ------------------------------------------------------------ AI → musik

const DEBOUNCE_MS = 250;

/**
 * Regel 3: flera snabba meddelanden får inte få volymen att flimra. Vi struntar
 * i en åtgärd som upprepar den föregående inom debounce-fönstret, men släpper
 * alltid igenom en riktning som skiljer sig från den senaste.
 */
async function act(direction, fn) {
  const state = await getState();
  const now = Date.now();
  if (state.lastDirection === direction && now - (state.lastActionAt ?? 0) < DEBOUNCE_MS) return;

  await setState({ lastDirection: direction, lastActionAt: now });
  await fn();
}

initAiDetection({
  // Svar påbörjat → musiken tillbaka. Att den startar här och inte vid
  // DOM-send är en förenkling som steg 6 rättar till: uppmätt kan det dröja
  // upp till 4 s från Enter till att requesten går ut.
  onGenerating: ({ providerId, signal }) => act('restore', async () => {
    trace(`${providerId} → musik tillbaka (signal: ${signal})`);
    await restore();
  }),

  onIdle: ({ providerId, signal }) => act('duck', async () => {
    trace(`${providerId} → dämpar (signal: ${signal})`);
    await duck();
  }),
});

chrome.tabs.onRemoved.addListener(tabId => forgetTab(tabId));

/**
 * claude.ai är en SPA: `/chat` och `/code` är två providers på samma origin, och
 * bytet mellan dem sker utan sidladdning. Content scripts injiceras bara vid
 * laddning, så sensorn satt kvar med fel identitet resten av flikens liv — den
 * kunde varken börja lyssna på stopp-knappen eller sluta.
 *
 * `changeInfo.url` kommer bara för flikar vi har host permission till. Sajter du
 * inte släppt in ser vi alltså fortfarande inte adressen till, vilket är hela
 * poängen med behörighetsmodellen.
 *
 * Uppmätt 2026-07-31: på claude.ai fyrar det här aldrig. Varje URL-byte vi kan nå
 * bär `status: "loading"`, även att byta session inuti Code — sidan laddas om, och
 * injektionen sköter identiteten. Lyssnaren står kvar för att asymmetrin den täcker
 * är verklig: sensorn hämtar sin konfiguration en gång, bakgrunden slår upp per
 * meddelande. Den dagen claude.ai börjar routa på klientsidan går de isär utan den.
 */
chrome.tabs.onUpdated.addListener((tabId, changeInfo) => {
  if (!changeInfo.url) return;

  // Bara klientsidesnavigering. En riktig sidladdning bar med sig `status` och fyrar
  // dessutom flera gånger under vägen — bland annat på mellanliggande adresser som
  // https://claude.ai/ innan /code är på plats. Utan den här raden slog vi upp
  // providern på mellansteget och knuffade ut `claude` ovanpå den korrekta
  // konfiguration content scriptet just hämtat. Sidladdningar behöver ingen push:
  // injektionen frågar själv, och den frågar med rätt URL.
  if (changeInfo.status) return;

  providerForTabUrl(changeInfo.url).then(async provider => {
    // Turen som pågick tillhörde den gamla providern. Låg bokföringen kvar skulle
    // dess ångerknapp lösa ut mitt i nästa providers tur.
    await forgetTab(tabId);

    const config = provider
      ? { id: provider.id, dom: provider.dom, completion: provider.completion ?? 'network' }
      : null;

    chrome.tabs.sendMessage(tabId, { channel: 'flow/ai-config-changed', config })
      .catch(() => { /* ingen sensor i fliken än — normalt vid full sidladdning */ });
  });
});

// ------------------------------------------------------------ diagnostik

/**
 * Agenten rapporterar när en spelare motarbetar oss eller när autoplay blockerar
 * play(). Det är underlaget för auto-degraderingen: "den här tjänsten behöver en
 * adapter". Ingen telemetri lämnar maskinen — det här är bara lokalt.
 */
async function recordDiagnostic(entry, tabId) {
  const state = await getState();
  const diagnostics = [{ ...entry, tabId, at: Date.now() }, ...(state.diagnostics ?? [])].slice(0, 50);
  await setState({ diagnostics });

  if (entry.reason === 'ducking-unsupported' && tabId != null) await fallbackToPause(tabId);
}

/**
 * Spelaren skriver tillbaka sin egen volym, och tappen har gett upp efter tre försök.
 * Då är volymvägen stängd för den fliken, och det enda som återstår är att pausa —
 * trubbigare, men det sviker aldrig. Samma steg som appen tar för en process den inte
 * kan sänka; det här är webblagrets halva av samma fallback.
 *
 * Fliken bokförs som pausad, för annars finns ingen väg tillbaka till den: en pausad
 * flik är inte `audible`. Att `restore` numera tar hand om listan är vad som gör den
 * här raden ofarlig i dämpningsläge.
 */
async function fallbackToPause(tabId) {
  const s = await getSettings();

  // I pausläge är fliken redan pausad, och i avstängt läge ska vi inte röra något.
  if (!s.enabled || s.mode === 'pause') return;

  const res = await command(tabId, { cmd: 'pause' });
  if (!res?.affected) return;

  const { pausedTabs = [] } = await getState();
  if (!pausedTabs.includes(tabId)) await setState({ pausedTabs: [...pausedTabs, tabId] });
  trace(`dämpningen bet inte i flik ${tabId} — pausade i stället`);
}

chrome.runtime.onMessage.addListener((msg, sender, sendResponse) => {
  if (msg?.channel === 'flow/music-event') {
    if (msg.type === 'diagnostic') recordDiagnostic(msg, sender.tab?.id);
    return;
  }

  // DOM-sensorn frågar vilken provider den sitter på och vilka selektorer som gäller.
  if (msg?.channel === 'flow/ai-config') {
    providerForTabUrl(sender.tab?.url ?? msg.origin ?? '')
      .then(p => sendResponse(p ? { id: p.id, dom: p.dom, completion: p.completion ?? 'network' } : null));
    return true;
  }

  // Tier 2. Sensorn skickar bara de här för providers vars completion-signal är
  // DOM, så en provider med nätverkssignal kan aldrig få två bud om samma tur.
  if (msg?.channel === 'flow/ai-generating' || msg?.channel === 'flow/ai-idle') {
    const tabId = sender.tab?.id;
    if (tabId != null) {
      providerForTabUrl(sender.tab?.url ?? '').then(p => {
        if (p?.completion !== 'dom') return;
        if (msg.channel === 'flow/ai-generating') noteDomGenerating(tabId, p.id);
        else noteDomIdle(tabId, p.id);
      });
    }
    return;
  }

  // Bägge de här kommer från `ai-sensor.js`, som körs på varje insläppt origin och
  // inte bara på AI-tjänsterna. Provideruppslaget är därför inte till för att hämta
  // `confirmWithinMs` — det är spärren: `null` betyder att fliken inte är någon
  // känd AI-tjänst, och då har den ingenting med musiken att göra. Sensorn har
  // samma spärr sedan samma dag; den här är den som håller även om ett content
  // script blir kvar från en äldre version efter en uppdatering.
  if (msg?.channel === 'flow/ai-stopped') {
    const tabId = sender.tab?.id;
    if (tabId != null) {
      providerForTabUrl(sender.tab?.url ?? '').then(p => {
        if (!p) return;
        noteAborted(tabId, 'dom');
      });
    }
    return;
  }

  if (msg?.channel === 'flow/ai-sent') {
    const tabId = sender.tab?.id;
    if (tabId != null) {
      providerForTabUrl(sender.tab?.url ?? '').then(p => {
        if (!p) return;
        noteUserSent(tabId, p.send?.confirmWithinMs ?? 10000);
      });
    }
    return;
  }
  if (msg?.channel !== 'flow/control') return;

  (async () => {
    switch (msg.cmd) {
      case 'duck':     sendResponse(await duck()); break;
      case 'restore':  sendResponse(await restore()); break;
      case 'status':   sendResponse(await status()); break;
      case 'settings': {
        const before = await getSettings();
        const after = await persistSettings({ ...before, ...msg.patch });

        // Övergången på → av är det enda tillfälle någon annan än `restore()` behöver
        // släppa dämpningen. Villkoret läser flanken och inte sluttillståndet: ett
        // sparande som inte rör `enabled` ska inte röra musiken.
        if (before.enabled && !after.enabled) await releaseAll();

        sendResponse(after);
        break;
      }
      // PREVIEWEN FÖRSTÖR SIN EGEN SÖKNING, precis som pausen gjorde. `broadcast`
      // letar upp flikar med `tabs.query({ audible: true })`, och en flik som dragits
      // ner under Chromes tröskel räknas inte som audible — reglaget går till 0. Vid
      // släppet hade preview-end alltså letat i en lista som dragningen just tömt,
      // och musiken blivit kvar där den drogs. Flikarna bokförs därför under
      // dragningen och adresseras uttryckligen efteråt, samma lösning som pausläget.
      // Popupen har ingen konsol som överlever att fönstret rivs. Den skickar därför
      // sina markörer hit, där de hamnar bredvid workerns egna rader.
      case 'log': trace(`[popup] ${msg.text}`); sendResponse({ ok: true }); break;
      case 'preview': sendResponse(await preview(msg.volume)); break;
      case 'preview-end': sendResponse(await previewEnd()); break;
      case 'ai-tabs': sendResponse(await listAiTabs()); break;
      case 'pin-ai-tab': sendResponse(await setPinnedAiTab(msg.tabId ?? null)); break;
      case 'registry-info': sendResponse(await registryInfo()); break;
      case 'registry-refresh': sendResponse(await refreshNow()); break;
      case 'registry-url': await setRegistryUrl(msg.url); sendResponse(await registryInfo()); break;
      case 'desktop-info': sendResponse(await desktopInfo()); break;
      case 'desktop-connect': sendResponse(await enableDesktop(msg.token ?? '')); break;
      case 'desktop-disconnect': sendResponse(await disableDesktop()); break;
      default:         sendResponse({ ok: false, error: 'okänt kommando' });
    }
  })();
  return true;   // svaret kommer asynkront
});

chrome.commands?.onCommand.addListener(async cmd => {
  if (cmd !== 'toggle-enabled') return;
  const s = await getSettings();
  const next = !s.enabled;
  await persistSettings({ ...s, enabled: next });

  // Samma skäl som i `case 'settings'`: kortkommandot är den andra vägen till av,
  // och en dämpning som blir kvar låter likadant oavsett vilken väg som togs dit.
  if (!next) await releaseAll();

  log(`Flow ${next ? 'på' : 'av'}`);
});

// ------------------------------------------------------------ utveckling

function log(...a) { console.log('[Flow/bg]', ...a); }

/**
 * En logg som överlever att workern dör.
 *
 * `console.log` räcker inte för fel som bara händer när ingen tittar. MV3 river workern
 * efter en stunds stillhet och tar konsolen med sig, och att hålla DevTools öppet för
 * att slippa det håller samtidigt workern vaken — mätningen ändrar alltså det som mäts,
 * och just tidsberoende fel är de som blir kvar när de enkla är borta.
 *
 * Raderna hamnar därför också i `storage.session`, som lever så länge webbläsaren gör
 * det. Kör provet med allt stängt, öppna konsolen efteråt och läs av med `flowTrace()`.
 *
 * Skrivningarna kedjas: det är läs-ändra-skriv mot ett delat objekt, och två rader som
 * landar samtidigt hade annars tagit bort varandra — vilket är exakt det en logg inte
 * får göra med raden som förklarar felet.
 */
const TRACE_MAX = 120;
let traceQueue = Promise.resolve();

function trace(text) {
  log(text);
  traceQueue = traceQueue
    .then(async () => {
      const { trace: rows = [] } = await getState();
      await setState({ trace: [...rows, { at: Date.now(), text }].slice(-TRACE_MAX) });
    })
    .catch(() => { /* en förlorad felsökningsrad får aldrig fälla ett kommando */ });
  return traceQueue;
}

/**
 * Exponeras för handtestning i workerns devtools-konsol.
 *
 * `flowTabs` är felsökningsvägen för flikväljaren, och den finns som eget anrop av
 * två skäl. `flowStatus()` pratar med varje musikflik på vägen, så svaret drunknar i
 * annat och frågan "vilka AI-flikar ser Flow?" får ett svar om musik. Och
 * `chrome.runtime.sendMessage` duger inte: ett meddelande från workern levereras
 * aldrig till workerns egen lyssnare, så det anropet ser ut som att tillägget är
 * trasigt när det i själva verket är fel väg att fråga.
 */
Object.assign(globalThis, {
  flowDuck: duck, flowRestore: restore, flowStatus: status, flowTabs: listAiTabs,
  // Reglagets väg, utan reglaget. Fungerar den här men inte i popupen sitter felet
  // i popupen, och tvärtom — en halvering som inte gick att göra förut.
  flowPreview: preview, flowPreviewEnd: previewEnd,
  // Svepet utan startmarkören. `recoverAfterReload` kör en gång per laddning och är
  // därför redan förbrukad när man vill pröva den för hand.
  flowRecover: sweepStrandedTabs,

  /**
   * Skriver ut loggen som överlevde att workern dog.
   *
   * Ordningen är den man läser i: äldst först, med sekunder sedan första raden. Kör
   * `flowTraceClear()` före ett prov, gör provet med allt stängt, öppna konsolen
   * efteråt och kör `flowTrace()`. Det är den enda ordning som inte ändrar det som
   * mäts — DevTools håller workern vaken bara genom att stå öppet.
   */
  flowTrace: async () => {
    const { trace: rows = [] } = await getState();
    if (!rows.length) return log('loggen är tom');
    const t0 = rows[0].at;
    console.log(rows
      .map(r => `+${((r.at - t0) / 1000).toFixed(2).padStart(7)}s  ${r.text}`)
      .join('\n'));
  },
  flowTraceClear: async () => { await setState({ trace: [] }); return log('loggen rensad'); },
});

// Körs varje gång workern vaknar, inte bara vid installation. Registreringen är
// idempotent, och att förlita sig på onInstalled räcker inte — den fyrar inte
// när workern startas om efter att ha somnat.
syncRegisteredScripts();
initRegistryUpdates();
initDesktopLink();

// Den här däremot gör sitt jobb en gång per laddning av tillägget, och sköter
// själv skillnaden mot en worker som bara vaknat ur sömn.
recoverAfterReload();

log('service worker startad');
