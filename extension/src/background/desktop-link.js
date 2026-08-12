/**
 * Flow — bryggan till desktop-appen (steg 4).
 *
 * Musik som spelas i ett *program* — Spotifys skrivbordsapp, foobar, VLC — kan bara
 * nås av Windows-appen. Den här modulen är sensorns ände av den transporten.
 *
 * Workern somnar efter 30 sekunder utan aktivitet, men trafik på en WebSocket räknas
 * som aktivitet sedan Chrome 116, och manifestet kräver just 116. Pingen var tjugonde
 * sekund håller därför både anslutningen och workern vid liv. Somnar workern ändå —
 * vilket den gör så fort appen inte är igång och det inte finns någon anslutning —
 * tar larmet upp tråden igen.
 */

import { desktopAvailable } from './registry.js';

const KEY = 'flow/desktop';

/** Samma intervall, samma ordning, som `LinkServer.Ports` i appen. */
const PORTS = [8393, 8394, 8395, 8396, 8397];

/**
 * Täcks av jokertecknet i `optional_host_permissions` och begärs först när användaren
 * kopplar på desktop-appen. Att lägga den i manifestet hade gett en
 * installationsvarning för en funktion de flesta aldrig slår på.
 */
export const LOOPBACK_ORIGIN = 'http://127.0.0.1/*';

const PING_MS = 20_000;
const REPLY_TIMEOUT_MS = 5_000;
const RETRY_ALARM = 'flow/desktop-retry';
const BACKOFF_MS = [1_000, 3_000, 10_000, 30_000, 60_000];

/** Hur ofta ett återförsök får svepa hela intervallet i stället för bara den ihågkomna porten. */
const SWEEP_EVERY = 5;

// Modulvariabler, alltså borta när workern somnar — och det är rätt här. En död
// worker har ingen socket, så det finns inget tillstånd värt att spara: allt som
// behövs för att komma tillbaka ligger i storage.
let socket = null;
let activePort = null;
let connecting = false;
let attempts = 0;
let lastError = null;
let nextId = 1;
let pingTimer = null;
let retryTimer = null;
const pending = new Map();

// ------------------------------------------------------------ inställningar

async function config() {
  const stored = await chrome.storage.local.get(KEY);
  return { enabled: false, token: '', ...(stored[KEY] ?? {}) };
}

async function saveConfig(patch) {
  const next = { ...(await config()), ...patch };
  await chrome.storage.local.set({ [KEY]: next });
  return next;
}

// ------------------------------------------------------------ anslutning

/**
 * Vilka portar ett återförsök får prova, och i vilken ordning.
 *
 * Senast fungerande port först. Chrome loggar varje misslyckad WebSocket som ett
 * rött fel i konsolen, oavsett att vi hanterar det, så en blind svep genom hela
 * intervallet kostar fem rader brus varje gång appen är nere.
 *
 * Att komma ihåg porten räckte inte: den hjälper bara när appen svarar. Är den nere
 * sveptes intervallet ändå, varje återförsök, för alltid — fem röda rader i minuten
 * när backoffen nått taket, i ett läge koden själv kallar ett normaltillstånd.
 * Riktiga fel drunknar i det. Därför bara den ihågkomna porten mellan svepen: appen
 * tar lägsta lediga port, så den ligger kvar mellan körningar om inget annat hunnit
 * lägga beslag på den.
 *
 * Priset är att en port som *har* flyttat inte hittas förrän nästa svep, vilket med
 * backoffen på taket är omkring fem minuter. Det gäller bara flytten — startar appen
 * på sin vanliga port ansluter vi inom en minut som förut.
 *
 * Utan ihågkommen port sveper varje runda. Det är avsiktligt: har vi inget att gissa
 * på finns inget brus att spara in, och en ny installation ska hitta appen direkt.
 *
 * Exporterad för att kadensen ska gå att pröva mot den här koden i stället för mot en
 * kopia av den — se `tools/verify-sweep-cadence.mjs`.
 */
export function portOrder(attempts, remembered) {
  if (!remembered) return PORTS;
  const sweep = attempts % SWEEP_EVERY === 0;
  return sweep ? [remembered, ...PORTS.filter(p => p !== remembered)] : [remembered];
}

/**
 * Provar portarna i tur och ordning. Servern tar första lediga porten i samma
 * intervall, så en träff kommer normalt på första försöket — men bara normalt.
 */
async function connect() {
  if (connecting || socket) return;

  // Vakten måste sättas i samma tick som den lästes. Låg den efter await:en nedan
  // hann två anrop passera den båda två — workerstarten och det förfallna
  // återförsökslarmet fyrar i samma ögonblick — och öppnade var sin socket.
  connecting = true;

  try {
    // Registret stänger av hela transporten, inte bara gränssnittet. Att gömma
    // parkopplingen men låta connect() löpa vidare vore det sämsta av två världar:
    // den som redan parkopplat får portsvepet och fem röda ERR_CONNECTION_REFUSED
    // per försök, utan en knapp att stänga av dem med. Ingen scheduleRetry() här —
    // det finns inget att komma tillbaka till förrän fältet ändras, och nästa
    // registerhämtning väcker ändå workern.
    if (!await desktopAvailable()) {
      lastError = 'desktop-kopplingen är avstängd i registret';
      return;
    }

    const cfg = await config();
    if (!cfg.enabled) return;
    if (!cfg.token) { lastError = 'ingen token'; return; }

    if (!await chrome.permissions.contains({ origins: [LOOPBACK_ORIGIN] })) {
      lastError = 'åtkomst till 127.0.0.1 saknas';
      return;
    }

    lastError = null;

    const remembered = Number(cfg.port) || null;

    for (const port of portOrder(attempts, remembered)) {
      if (await tryPort(port, cfg.token)) {
        attempts = 0;
        if (port !== remembered) await saveConfig({ port });
        log(`ansluten till appen på port ${port}`);
        return;
      }
      // Fel token är ett svar, inte tystnad: appen finns och säger nej. Att fortsätta
      // prova portar hade bara gett samma nej fem gånger.
      if (lastError === 'appen avvisade token') break;
    }
    lastError ??= 'appen svarar inte';
    scheduleRetry();
  } finally {
    connecting = false;
  }
}

function tryPort(port, token) {
  return new Promise(resolve => {
    let ws;
    try {
      ws = new WebSocket(`ws://127.0.0.1:${port}/flow`);
    } catch (e) {
      lastError = String(e?.message ?? e);
      resolve(false);
      return;
    }

    let settled = false;
    const timer = setTimeout(() => finish(false), REPLY_TIMEOUT_MS);

    function finish(ok) {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      if (!ok) close(ws);
      resolve(ok);
    }

    ws.addEventListener('open', () => {
      send(ws, {
        type: 'hello',
        token,
        client: 'chrome-extension',
        version: chrome.runtime.getManifest().version,
      });
    });

    ws.addEventListener('message', event => {
      const msg = parse(event.data);
      if (!msg) return;

      if (settled) { handle(msg); return; }

      if (msg.type === 'welcome') {
        adopt(ws, port);
        finish(true);
      } else if (msg.type === 'error') {
        lastError = msg.code === 'bad-token' ? 'appen avvisade token' : (msg.code ?? 'okänt fel');
        finish(false);
      }
    });

    // En stängd port ger 'error' direkt. Det är väntat under portsökningen och
    // ska inte låta som ett fel i loggen.
    ws.addEventListener('error', () => finish(false));

    ws.addEventListener('close', () => {
      if (socket === ws) drop('anslutningen stängdes');
      finish(false);
    });
  });
}

function adopt(ws, port) {
  // Bältet till vaktens hängslen. Skulle en andra socket ändå ta sig hit får den
  // gamla inte bli kvar öppen hos appen — den räknas som en ansluten sensor och
  // syns i `clients` för alltid.
  if (socket && socket !== ws) close(socket);

  socket = ws;
  activePort = port;
  lastError = null;

  chrome.alarms.clear(RETRY_ALARM);
  clearInterval(pingTimer);
  pingTimer = setInterval(() => { request({ type: 'ping' }); }, PING_MS);
}

function drop(reason) {
  socket = null;
  activePort = null;
  lastError = reason;

  clearInterval(pingTimer);
  pingTimer = null;

  for (const resolve of pending.values()) resolve(null);
  pending.clear();

  log(`frånkopplad: ${reason}`);
  scheduleRetry();
}

/** Fördröjningen före återförsök nummer `attempts`, i millisekunder. */
export function retryDelayMs(attempts) {
  return BACKOFF_MS[Math.min(attempts, BACKOFF_MS.length - 1)];
}

/**
 * Två klockor med olika uppgift. Timern tar snabba fall — appen startade om, porten
 * flyttade — så länge workern lever. Larmet är backstoppen: minsta intervall är en
 * minut, men det är det enda som överlever att workern somnar.
 */
function scheduleRetry() {
  // Post-increment med flit: fördröjningen räknas på det gamla värdet, larmet nedan
  // på det nya. Att slå ihop dem hade flyttat backoffen ett steg.
  const delay = retryDelayMs(attempts++);

  clearTimeout(retryTimer);
  retryTimer = setTimeout(() => { connect().catch(e => log('återanslutning misslyckades', e)); }, delay);

  // Larmets intervall växer med antalet misslyckanden, precis som timerns. Påslagen
  // koppling medan appen är avstängd är ett normaltillstånd — den får inte väcka
  // workern varje minut i timmar. En minut är golvet; kortare går inte att be om.
  chrome.alarms.create(RETRY_ALARM, { delayInMinutes: Math.min(5, Math.max(1, attempts - 3)) });
}

function close(ws) {
  try { ws.close(); } catch { /* redan stängd */ }
}

function send(ws, payload) {
  try {
    ws.send(JSON.stringify(payload));
    return true;
  } catch (e) {
    lastError = String(e?.message ?? e);
    return false;
  }
}

function parse(data) {
  if (typeof data !== 'string') return null;
  try { return JSON.parse(data); } catch { return null; }
}

function handle(msg) {
  const resolve = msg?.id != null ? pending.get(msg.id) : null;
  if (!resolve) return;
  pending.delete(msg.id);
  resolve(msg);
}

/**
 * Skickar och väntar på svaret som bär samma id. Uteblir svaret resolvar vi null
 * i stället för att kasta: en desktop-app som inte svarar får aldrig hindra att
 * musiken i webbläsaren dämpas.
 */
function request(payload) {
  if (!socket) return Promise.resolve(null);

  const id = nextId++;
  if (!send(socket, { ...payload, id })) {
    drop('kunde inte skicka');
    return Promise.resolve(null);
  }

  return new Promise(resolve => {
    const timer = setTimeout(() => { pending.delete(id); resolve(null); }, REPLY_TIMEOUT_MS);
    pending.set(id, msg => { clearTimeout(timer); resolve(msg); });
  });
}

// ------------------------------------------------------------ publikt

export function initDesktopLink() {
  chrome.alarms.onAlarm.addListener(alarm => {
    if (alarm.name === RETRY_ALARM) connect().catch(e => log('återanslutning misslyckades', e));
  });

  // Tas åtkomsten till loopback bort är anslutningen inte längre tillåten att ha.
  chrome.permissions.onRemoved.addListener(({ origins }) => {
    if (origins?.includes(LOOPBACK_ORIGIN) && socket) close(socket);
  });

  connect().catch(e => log('kunde inte ansluta', e));
}

/** Billig och synkron — för loggtexter som annars ljuger om vad Flow just gjorde. */
export function desktopConnected() {
  return Boolean(socket);
}

export function desktopDuck({ volume, fadeMs }) {
  return request({ type: 'duck', volume, fadeMs });
}

export function desktopRestore({ fadeMs }) {
  return request({ type: 'restore', fadeMs });
}

/**
 * Pausläget på desktop. Ingen fade — en paus är en paus, och SMTC har ingen volym
 * att glida med. Appen pausar bara det som spelade när kommandot kom, och `resume`
 * rör bara det appen själv pausade.
 */
export function desktopPause() {
  return request({ type: 'pause' });
}

export function desktopResume() {
  return request({ type: 'resume' });
}

export async function enableDesktop(token) {
  // Gränssnittet är dolt när fältet är falskt, så det här är bältet till hängslena:
  // kommandot går över runtime-meddelanden och ska inte gå att nå runt UI:t.
  if (!await desktopAvailable()) {
    lastError = 'desktop-kopplingen är avstängd i registret';
    return desktopInfo();
  }

  await saveConfig({ enabled: true, token: token.trim() });
  attempts = 0;
  if (socket) close(socket);
  await connect();
  return desktopInfo();
}

export async function disableDesktop() {
  await saveConfig({ enabled: false });
  clearTimeout(retryTimer);
  chrome.alarms.clear(RETRY_ALARM);
  if (socket) close(socket);
  socket = null;
  activePort = null;
  lastError = null;
  return desktopInfo();
}

export async function desktopInfo() {
  const cfg = await config();
  const status = socket ? await request({ type: 'status' }) : null;

  return {
    // Gränssnittet läser samma sanning som transporten gör, via ett anrop det ändå
    // gjorde. Att låta inställningssidan slå upp registret på egen hand hade gett
    // två vägar till samma fält, och de kan glida isär.
    available: await desktopAvailable(),
    enabled: cfg.enabled,
    hasToken: Boolean(cfg.token),
    connected: Boolean(socket),
    port: activePort,
    error: socket ? null : lastError,
    // Bara det som faktiskt låter, och aldrig webbläsare — dem styr vi inifrån
    // sidan, och att lista dem här hade sett ut som att appen tänker röra dem.
    sources: (status?.sources ?? []).filter(s => s.playing && !s.browser),
  };
}

function log(...a) { console.log('[Flow/desktop]', ...a); }
