/**
 * Flow — inställningar och onboarding.
 *
 * Chrome visar ingen manuell kontroll för `optional_host_permissions`; de måste
 * begäras av extensionen själv, och `chrome.permissions.request()` kräver en
 * användargest. Därför är den här sidan inte kosmetik — den är enda vägen till
 * åtkomst, och måste finnas innan något annat går att testa.
 *
 * Katalogen nedan flyttar in i provider-registret i steg 7. Tills dess bor den här.
 */

// Importerad, inte kopierad: en origin som glider isär mellan sidan och workern hade
// gett en behörighet som begärs men aldrig används.
import { LOOPBACK_ORIGIN } from '../background/desktop-link.js';

const CATALOG = {
  music: [
    { id: 'spotify',    name: 'Spotify',       host: 'open.spotify.com' },
    { id: 'ytmusic',    name: 'YouTube Music', host: 'music.youtube.com' },
    { id: 'youtube',    name: 'YouTube',       host: 'www.youtube.com' },
    { id: 'soundcloud', name: 'SoundCloud',    host: 'soundcloud.com' },
    { id: 'tidal',      name: 'Tidal',         host: 'listen.tidal.com' },
    { id: 'applemusic', name: 'Apple Music',   host: 'music.apple.com' },
    { id: 'deezer',     name: 'Deezer',        host: 'www.deezer.com' },
    { id: 'bandcamp',   name: 'Bandcamp',      host: 'bandcamp.com' },
  ],
  ai: [
    { id: 'claude',     name: 'Claude',        host: 'claude.ai' },
    { id: 'chatgpt',    name: 'ChatGPT',       host: 'chatgpt.com' },
    { id: 'gemini',     name: 'Gemini',        host: 'gemini.google.com' },
    { id: 'perplexity', name: 'Perplexity',    host: 'www.perplexity.ai' },
    { id: 'copilot',    name: 'Copilot',       host: 'copilot.microsoft.com' },
  ],
};

const pattern = host => `*://${host}/*`;
const msg = document.getElementById('msg');

function say(text, isError = false) {
  msg.textContent = text;
  msg.className = isError ? 'err' : '';
}

async function grantedOrigins() {
  const all = await chrome.permissions.getAll();
  return new Set(all.origins ?? []);
}

/**
 * Tjänster vi stödjer officiellt ligger i manifestet och är beviljade från start,
 * så Flow fungerar direkt efter installation utan att man behöver göra något.
 *
 * De går inte att ta bort med permissions.remove(), och ska därför inte se ut
 * som reglage — en knapp som inte gör något är sämre än ingen knapp. Vill man
 * stänga av Flow finns huvudströmbrytaren i popupen. Åtkomst är en sak,
 * aktivering en annan.
 */
const BUILT_IN = new Set(chrome.runtime.getManifest().host_permissions ?? []);

/**
 * webRequest är en obligatorisk behörighet sedan 2026-07-30.
 *
 * Den låg först i optional_permissions för att hålla installationsvarningen
 * liten, men vinsten fanns inte där: varningen som skrämmer kommer från host
 * permissions, och dem behåller vi valfria. Som valfri kunde den däremot
 * misslyckas tyst — beviljade origins men ingen lyssnare — och det ser för
 * användaren ut som att hela funktionen är trasig.
 */
async function renderWebRequest() {
  const el = document.getElementById('webrequest');
  const has = await chrome.permissions.contains({ permissions: ['webRequest'] });
  el.textContent = has
    ? 'Detection is active.'
    : 'Permission missing — reload the extension at chrome://extensions.';
}

/**
 * Vilka AI-tjänster registret faktiskt kan detektera.
 *
 * Katalogen ovan är en lista över vad som går att släppa in; registret avgör om
 * något händer när man gör det. De två gick isär: katalogen erbjöd fem tjänster
 * medan registret bara kände igen Claude, så fyra av dem kunde slås på och sedan
 * inte göra någonting alls.
 *
 * Frågan går till service workern och inte till den bundlade filen, eftersom en
 * fjärruppdatering kan ha lagt till providers sedan tillägget installerades. Då
 * ska märkningen försvinna av sig själv, utan att någon behöver ändra här.
 *
 * `null` betyder "vet inte" — då märks ingenting. Att gissa åt andra hållet vore
 * att skriva "inte stödd än" på tjänster som fungerar.
 */
async function supportedAiIds() {
  try {
    const status = await control('status');
    const ids = (status?.detection?.providers ?? []).map(p => p.id);
    return ids.length ? new Set(ids) : null;
  } catch {
    return null;
  }
}

async function render() {
  await renderWebRequest();
  const granted = await grantedOrigins();
  const supported = await supportedAiIds();

  for (const [kind, items] of Object.entries(CATALOG)) {
    const list = document.getElementById(kind);
    list.replaceChildren();

    for (const item of items) {
      const origin = pattern(item.host);
      const on = granted.has(origin);

      const li = document.createElement('li');

      const name = document.createElement('span');
      name.className = 'name';
      name.append(item.name, ' ');
      const host = document.createElement('span');
      host.className = 'host';
      host.textContent = item.host;
      name.append(host);

      // Registret känner inte igen tjänsten än, alltså händer ingenting om man
      // släpper in den. Säg det, i stället för att låta den se färdig ut.
      const unmeasured = kind === 'ai' && supported && !supported.has(item.id);

      if (unmeasured) {
        const badge = document.createElement('span');
        badge.className = 'badge';
        badge.textContent = 'not supported yet';
        li.append(name, badge);
      } else if (BUILT_IN.has(origin)) {
        const badge = document.createElement('span');
        badge.className = 'badge included';
        badge.textContent = 'included';
        li.append(name, badge);
      } else {
        const button = document.createElement('button');
        button.textContent = on ? 'Enabled' : 'Enable';
        button.className = on ? 'btn on' : 'btn';
        button.addEventListener('click', () => toggle(origin, on, item.name));
        li.append(name, button);
      }

      list.append(li);
    }
  }

  // Egna sajter som inte finns i katalogen visas ändå, annars ser det ut som om
  // de försvunnit efter att man lagt till dem.
  const el = document.getElementById('granted');
  if (!granted.size) {
    const empty = document.createElement('p');
    empty.className = 'note';
    empty.textContent = 'No services allowed yet.';
    el.replaceChildren(empty);
    return;
  }
  el.replaceChildren(...[...granted].map(origin => {
    const chip = document.createElement('span');
    chip.className = 'chip';
    chip.textContent = origin;
    return chip;
  }));
}

/**
 * request() måste kallas direkt i klickhanteraren. Ligger ett await före
 * anropet räknar Chrome inte längre gesten som färsk och begäran avvisas tyst.
 */
function toggle(origin, isOn, label) {
  const action = isOn
    ? chrome.permissions.remove({ origins: [origin] })
    : chrome.permissions.request({ origins: [origin] });

  action.then(ok => {
    if (ok) {
      say(isOn ? `${label} removed.` : `${label} allowed.`);
    } else {
      say(isOn ? `Could not remove ${label}.` : `You declined access to ${label}.`, true);
    }
    return render();
  }).catch(e => say(String(e?.message ?? e), true));
}

document.getElementById('add').addEventListener('click', () => {
  const input = document.getElementById('custom');
  const raw = input.value.trim();
  if (!raw) return;

  // Tål att man klistrar in en hel adress i stället för bara domänen.
  let host;
  try {
    host = new URL(raw.includes('://') ? raw : `https://${raw}`).hostname;
  } catch {
    say("That doesn't look like a domain.", true);
    return;
  }

  chrome.permissions.request({ origins: [pattern(host)] })
    .then(ok => {
      if (ok) { input.value = ''; say(`${host} allowed.`); }
      else say(`You declined access to ${host}.`, true);
      return render();
    })
    .catch(e => say(String(e?.message ?? e), true));
});

// ------------------------------------------------------------ registret

const control = (cmd, extra = {}) =>
  chrome.runtime.sendMessage({ channel: 'flow/control', cmd, ...extra });

function describeSource(info) {
  if (info.source === 'bundlad') {
    return `Version ${info.version}, shipped with the extension. No remote version fetched yet.`;
  }
  const when = info.fetchedAt ? new Date(info.fetchedAt).toLocaleString() : 'unknown';
  return `Version ${info.version}, fetched ${when}.`;
}

async function renderRegistry() {
  const state = document.getElementById('registry-state');
  const input = document.getElementById('registry-url');
  try {
    const info = await control('registry-info');
    state.textContent = describeSource(info);
    if (document.activeElement !== input) input.value = info.url ?? '';
  } catch {
    state.textContent = 'Could not read the registry.';
  }
}

document.getElementById('registry-refresh').addEventListener('click', async () => {
  const state = document.getElementById('registry-state');
  const url = document.getElementById('registry-url').value.trim();

  state.textContent = 'Fetching…';
  try {
    if (url) await control('registry-url', { url });
    const result = await control('registry-refresh');
    if (!result?.ok) {
      // Ett misslyckat försök försämrar ingenting — den gamla versionen ligger kvar.
      state.textContent = `No update: ${result?.reason ?? 'unknown error'}. The existing version stays in use.`;
      return;
    }
    state.textContent = result.changed
      ? `Updated from version ${result.from} to ${result.version}.`
      : `Already up to date (version ${result.version}).`;
    setTimeout(renderRegistry, 2500);
  } catch (e) {
    state.textContent = String(e?.message ?? e);
  }
});

// ------------------------------------------------------------ desktop-appen

let desktopConnected = false;

function describeDesktop(info) {
  if (!info.enabled) return 'Not enabled. The extension only talks to tabs.';
  if (info.connected) {
    const names = info.sources.map(s => s.name).join(', ');
    return names
      ? `Connected on port ${info.port}. Currently controlling: ${names}.`
      : `Connected on port ${info.port}. No application is playing right now.`;
  }
  if (info.error === 'appen avvisade token') return 'The app rejected your token. Run flow-probe pair again.';
  if (info.error === 'åtkomst till 127.0.0.1 saknas') return 'Access to your own machine was removed. Press Connect again.';
  if (!info.hasToken) return 'No token entered.';
  return 'The app is not responding — is flow-probe serve running? Flow keeps trying.';
}

async function renderDesktop() {
  const section = document.getElementById('desktop-section');
  const state = document.getElementById('desktop-state');
  const button = document.getElementById('desktop-toggle');

  let info;
  try { info = await control('desktop-info'); } catch { info = null; }

  // Registret avgör om kopplingen ens finns att erbjuda — se `desktop.available`
  // i providers.json. Uteblir svaret vet vi inte, och då är dolt rätt gissning:
  // en parkopplingsruta mot en app som inte går att ladda ner är det enda av de
  // två felen användaren märker. Intervallet nedan ritar om var tredje sekund, så
  // ett tillfälligt bortfall rättar sig självt.
  section.hidden = !info?.available;
  if (!info?.available) return;

  desktopConnected = info.enabled;
  state.textContent = describeDesktop(info);
  button.textContent = info.enabled ? 'Disconnect' : 'Connect';
  button.className = info.connected ? 'btn on' : 'btn';
}

/**
 * Statusraden måste kunna ändra sig utan att användaren rör något. Appen kan gå ner
 * och komma tillbaka medan sidan står öppen, och en rad som säger "Ansluten" om en
 * död koppling är värre än ingen rad alls.
 */
setInterval(() => {
  if (document.visibilityState === 'visible') renderDesktop();
}, 3000);

/**
 * Samma regel som för tjänsterna ovan: permissions.request() måste ligga direkt i
 * klickhanteraren. Ett await före anropet och Chrome räknar inte gesten som färsk.
 */
document.getElementById('desktop-toggle').addEventListener('click', () => {
  const state = document.getElementById('desktop-state');
  const input = document.getElementById('desktop-token');

  if (desktopConnected) {
    state.textContent = 'Disconnecting…';
    control('desktop-disconnect').then(renderDesktop).catch(e => { state.textContent = String(e?.message ?? e); });
    return;
  }

  const token = input.value.trim();
  if (!token) {
    state.textContent = 'Paste the token you got from flow-probe pair.';
    return;
  }

  chrome.permissions.request({ origins: [LOOPBACK_ORIGIN] })
    .then(async ok => {
      if (!ok) {
        state.textContent = "You declined access to your own machine. The connection can't open without it.";
        return;
      }
      state.textContent = 'Connecting…';
      await control('desktop-connect', { token });
      // Fältet töms så att token inte blir stående i klartext på skärmen. Den
      // ligger kvar i tilläggets lagring — det är där den ska bo.
      input.value = '';
      await renderDesktop();
    })
    .catch(e => { state.textContent = String(e?.message ?? e); });
});

// ------------------------------------------------------------ diagnostik

async function renderDiagnostics() {
  const list = document.getElementById('diagnostics');
  list.replaceChildren();

  let status;
  try { status = await control('status'); } catch { status = null; }
  if (!status) return;

  const rows = [];

  for (const p of status.detection?.providers ?? []) {
    rows.push([p.label ?? p.id, `signal: ${p.signal}`]);
  }
  if (!status.detection?.hasWebRequest) {
    rows.push(['AI detection', 'permission missing — reload the extension']);
  }

  // Auto-degradering: tjänster som visat sig behöva mer än det generiska lagret.
  const seen = new Set();
  for (const d of status.session?.diagnostics ?? []) {
    const key = `${d.origin}|${d.reason}`;
    if (seen.has(key)) continue;
    seen.add(key);
    const text = {
      'player-restored-volume': 'the player keeps resetting the volume — Flow takes it back',
      'ducking-unsupported': 'the player wins the volume fight — needs an adjustment',
      // Fördröjningen är hela poängen med den här raden: den visar att det var
      // spelaren och inte användaren, vilket är underlaget för att sätta
      // reassertWhileDucked på tjänstens registerpost.
      'player-restored-volume-late': d.afterMs
        ? `the player reset the volume after ${(d.afterMs / 1000).toFixed(1)} s — outside the window, the duck was released`
        : 'the player reset the volume after the window — the duck was released',
      'autoplay-blocked': 'the browser blocked autoplay',
    }[d.reason] ?? d.reason;
    rows.push([d.origin?.replace(/^https?:\/\//, '') ?? 'unknown', text]);
  }

  if (!rows.length) rows.push(['Everything looks fine', 'no anomalies recorded']);

  for (const [name, detail] of rows) {
    const li = document.createElement('li');
    const left = document.createElement('span');
    left.className = 'name';
    left.textContent = name;
    const right = document.createElement('span');
    right.className = 'host';
    right.textContent = detail;
    li.append(left, right);
    list.append(li);
  }
}

// ------------------------------------------------------------ ljusläge

const THEME_HELP = {
  system: 'Follows the operating system and changes with it.',
  light: 'Light, whatever the system says.',
  dark: 'Dark, whatever the system says.',
};

/**
 * Stämpeln sätts direkt, inte vid nästa sidladdning: den som byter läge vill se
 * bytet. `theme-init.js` gör samma sak vid uppstart, och popupen läser om värdet
 * nästa gång den öppnas.
 */
function applyTheme(theme) {
  const root = document.documentElement;
  if (theme === 'light' || theme === 'dark') root.dataset.theme = theme;
  else delete root.dataset.theme;

  for (const button of document.querySelectorAll('#theme button')) {
    button.setAttribute('aria-pressed', String(button.dataset.value === theme));
  }
  document.getElementById('theme-help').textContent = THEME_HELP[theme] ?? '';
}

async function renderTheme() {
  try {
    const s = await control('status');
    applyTheme(s?.settings?.theme ?? 'system');
  } catch {
    applyTheme('system');
  }
}

document.getElementById('theme').addEventListener('click', async ev => {
  const theme = ev.target.closest('button')?.dataset.value;
  if (!theme) return;
  applyTheme(theme);
  await control('settings', { patch: { theme } }).catch(() => {});
});

// ------------------------------------------------------------ återupptagning

/**
 * `resumeMode` styr en enda sak: om Flow får köra över en paus som användaren
 * gjort själv. Musiken startar i båda lägena — `restore()` går igång när AI:n
 * börjar svara oavsett — men i `respect-manual` rör tappen bara element den själv
 * dämpat respektive pausat. Etiketten säger därför "även", inte "starta musiken".
 */
const RESUME_HELP = {
  'respect-manual':
    'Off: Flow only brings back music it turned down itself. If you paused Spotify by hand, it stays paused.',
  'always':
    'On: the music starts when the AI begins answering, no matter who paused it last.',
};

async function renderResume() {
  const box = document.getElementById('resumeMode');
  const help = document.getElementById('resume-help');
  try {
    const s = await control('status');
    const mode = s?.settings?.resumeMode ?? 'respect-manual';
    box.checked = mode === 'always';
    help.textContent = RESUME_HELP[mode] ?? '';
  } catch {
    help.textContent = 'Could not read the setting.';
  }
}

document.getElementById('resumeMode').addEventListener('change', async ev => {
  const mode = ev.target.checked ? 'always' : 'respect-manual';
  await control('settings', { patch: { resumeMode: mode } }).catch(() => {});
  document.getElementById('resume-help').textContent = RESUME_HELP[mode] ?? '';
});

render();
renderRegistry();
renderDesktop();
renderResume();
renderTheme();

// Diagnostikvyn ritades aldrig: funktionen fanns, anropet saknades, och avsnittet
// stod tomt oavsett vad som hänt. Anropet råkade sedan bli inlagt två gånger.
renderDiagnostics();
