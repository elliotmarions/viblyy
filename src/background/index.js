/**
 * Flow — service worker
 *
 * I steg 1 gör den bara en sak: hittar flikar som spelar ljud, injicerar
 * music-agent och skickar kommandon till den. AI-detektionen kopplas på i steg 2.
 *
 * MV3-workern somnar när som helst. Ingenting viktigt får bo i en modulvariabel —
 * allt som ska överleva ligger i chrome.storage.session.
 */

const SESSION_KEY = 'flow/session';

const DEFAULTS = {
  enabled: true,
  mode: 'duck',              // 'duck' | 'pause'
  duckVolume: 0.15,
  fadeMs: 400,
  resumeMode: 'respect-manual',   // 'respect-manual' | 'always'
  target: 'all',             // 'all' | 'active-only'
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

async function getSettings() {
  const stored = await chrome.storage.local.get('flow/settings');
  return { ...DEFAULTS, ...(stored['flow/settings'] ?? {}) };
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
    return [];
  }
  return tabs.filter(t => t.id != null && t.url && /^https?:/.test(t.url));
}

/**
 * Injicerar agenten. Idempotent — agenten själv nekar dubbelinstallation, så det
 * är ofarligt att kalla den vid varje kommando i stället för att bokföra vilka
 * flikar som redan har den. Bokföring hade inte överlevt att workern somnar ändå.
 */
async function ensureAgent(tabId) {
  try {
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

async function command(tabId, payload) {
  try {
    return await chrome.tabs.sendMessage(tabId, { channel: 'flow/music-cmd', ...payload });
  } catch (e) {
    log(`kommandot nådde inte flik ${tabId}`, e?.message ?? e);
    return null;
  }
}

/** Kör ett kommando mot alla ljudande flikar och samlar svaren. */
async function broadcast(payload, { onlyPlaying = true } = {}) {
  const tabs = await findAudibleTabs();
  const results = [];
  for (const tab of tabs) {
    if (!(await ensureAgent(tab.id))) continue;
    const res = await command(tab.id, payload);
    if (res) results.push({ tabId: tab.id, origin: safeOrigin(tab.url), ...res });
  }
  if (!results.length) log(onlyPlaying ? 'ingen musikflik hittad' : 'inga flikar svarade');
  return results;
}

function safeOrigin(url) {
  try { return new URL(url).origin; } catch { return null; }
}

// ------------------------------------------------------------ publika operationer

async function duck() {
  const s = await getSettings();
  if (!s.enabled) return [];
  if (s.mode === 'pause') return broadcast({ cmd: 'pause' });
  return broadcast({ cmd: 'duck', volume: s.duckVolume, fadeMs: s.fadeMs });
}

async function restore() {
  const s = await getSettings();
  if (!s.enabled) return [];
  if (s.mode === 'pause') return broadcast({ cmd: 'resume', mode: s.resumeMode });
  return broadcast({ cmd: 'restore', fadeMs: s.fadeMs, mode: s.resumeMode });
}

async function status() {
  const tabs = await findAudibleTabs();
  const perTab = await broadcast({ cmd: 'status' });
  return {
    settings: await getSettings(),
    session: await getState(),
    audibleTabs: tabs.map(t => ({ id: t.id, origin: safeOrigin(t.url), active: t.active })),
    agents: perTab,
  };
}

// ------------------------------------------------------------ diagnostik

/**
 * Agenten rapporterar när en spelare motarbetar oss eller när autoplay blockerar
 * play(). Det är underlaget för auto-degraderingen: "den här tjänsten behöver en
 * adapter". Ingen telemetri lämnar maskinen — det här är bara lokalt.
 */
async function recordDiagnostic(entry) {
  const state = await getState();
  const diagnostics = [{ ...entry, at: Date.now() }, ...(state.diagnostics ?? [])].slice(0, 50);
  await setState({ diagnostics });
}

chrome.runtime.onMessage.addListener((msg, _sender, sendResponse) => {
  if (msg?.channel === 'flow/music-event') {
    if (msg.type === 'diagnostic') recordDiagnostic(msg);
    return;
  }
  if (msg?.channel !== 'flow/control') return;

  (async () => {
    switch (msg.cmd) {
      case 'duck':     sendResponse(await duck()); break;
      case 'restore':  sendResponse(await restore()); break;
      case 'status':   sendResponse(await status()); break;
      case 'settings': sendResponse(await chrome.storage.local.set({ 'flow/settings': { ...(await getSettings()), ...msg.patch } })); break;
      default:         sendResponse({ ok: false, error: 'okänt kommando' });
    }
  })();
  return true;   // svaret kommer asynkront
});

chrome.commands?.onCommand.addListener(async cmd => {
  if (cmd !== 'toggle-enabled') return;
  const s = await getSettings();
  await chrome.storage.local.set({ 'flow/settings': { ...s, enabled: !s.enabled } });
  log(`Flow ${!s.enabled ? 'på' : 'av'}`);
});

// ------------------------------------------------------------ utveckling

function log(...a) { console.log('[Flow/bg]', ...a); }

// Exponeras för handtestning i workerns devtools-konsol under steg 1.
// Tas bort när popupen finns.
Object.assign(globalThis, { flowDuck: duck, flowRestore: restore, flowStatus: status });

log('service worker startad');
