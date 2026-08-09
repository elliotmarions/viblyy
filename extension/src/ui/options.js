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
    ? 'Detektionen är aktiv.'
    : 'Behörigheten saknas — ladda om tillägget på chrome://extensions.';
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
        badge.className = 'host';
        badge.textContent = 'inte stödd än';
        li.append(name, badge);
      } else if (BUILT_IN.has(origin)) {
        const badge = document.createElement('span');
        badge.className = 'host';
        badge.textContent = 'ingår';
        li.append(name, badge);
      } else {
        const button = document.createElement('button');
        button.textContent = on ? 'Påslagen' : 'Slå på';
        if (on) button.className = 'on';
        button.addEventListener('click', () => toggle(origin, on, item.name));
        li.append(name, button);
      }

      list.append(li);
    }
  }

  // Egna sajter som inte finns i katalogen visas ändå, annars ser det ut som om
  // de försvunnit efter att man lagt till dem.
  const known = new Set(Object.values(CATALOG).flat().map(i => pattern(i.host)));
  const extra = [...granted].filter(o => !known.has(o));
  document.getElementById('granted').textContent = granted.size
    ? [...granted].join('  ·  ') + (extra.length ? '' : '')
    : 'Inga tjänster insläppta än.';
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
      say(isOn ? `${label} borttagen.` : `${label} insläppt.`);
    } else {
      say(isOn ? `Kunde inte ta bort ${label}.` : `Du avböjde åtkomst till ${label}.`, true);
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
    say('Det där ser inte ut som en domän.', true);
    return;
  }

  chrome.permissions.request({ origins: [pattern(host)] })
    .then(ok => {
      if (ok) { input.value = ''; say(`${host} insläppt.`); }
      else say(`Du avböjde åtkomst till ${host}.`, true);
      return render();
    })
    .catch(e => say(String(e?.message ?? e), true));
});

// ------------------------------------------------------------ registret

const control = (cmd, extra = {}) =>
  chrome.runtime.sendMessage({ channel: 'flow/control', cmd, ...extra });

function describeSource(info) {
  if (info.source === 'bundlad') {
    return `Version ${info.version}, levererad med tillägget. Ingen fjärrversion hämtad ännu.`;
  }
  const when = info.fetchedAt ? new Date(info.fetchedAt).toLocaleString('sv-SE') : 'okänt';
  return `Version ${info.version}, hämtad ${when}.`;
}

async function renderRegistry() {
  const state = document.getElementById('registry-state');
  const input = document.getElementById('registry-url');
  try {
    const info = await control('registry-info');
    state.textContent = describeSource(info);
    if (document.activeElement !== input) input.value = info.url ?? '';
  } catch {
    state.textContent = 'Kunde inte läsa registret.';
  }
}

document.getElementById('registry-refresh').addEventListener('click', async () => {
  const state = document.getElementById('registry-state');
  const url = document.getElementById('registry-url').value.trim();

  state.textContent = 'Hämtar…';
  try {
    if (url) await control('registry-url', { url });
    const result = await control('registry-refresh');
    if (!result?.ok) {
      // Ett misslyckat försök försämrar ingenting — den gamla versionen ligger kvar.
      state.textContent = `Ingen uppdatering: ${result?.reason ?? 'okänt fel'}. Den befintliga versionen används.`;
      return;
    }
    state.textContent = result.changed
      ? `Uppdaterat från version ${result.from} till ${result.version}.`
      : `Redan aktuell (version ${result.version}).`;
    setTimeout(renderRegistry, 2500);
  } catch (e) {
    state.textContent = String(e?.message ?? e);
  }
});

// ------------------------------------------------------------ desktop-appen

let desktopConnected = false;

/**
 * Desktop-appen finns bara för Windows. Den styr musik via
 * `IAudioSessionControl2.SimpleAudioVolume`, och det API:t har ingen motsvarighet
 * på macOS — se docs/architecture.md#plattform. Ingen app är alltså på väg att
 * svara på någon annan plattform.
 *
 * Utan det här ser en macOS-användare "Appen svarar inte — är flow-probe serve
 * igång?" och letar efter en app som inte finns. Sant att appen inte svarar, men
 * det är inte det som är fel, och en felsökning som skickas åt fel håll är värre
 * än ingen felsökning.
 *
 * Golvet fungerar ändå: webbspelare styrs av tillägget och är samma JavaScript
 * överallt. Det är därför texten säger vad som *går*, inte bara vad som saknas.
 */
let platformOs = null;

async function currentOs() {
  if (platformOs) return platformOs;
  try {
    platformOs = (await chrome.runtime.getPlatformInfo()).os;
  } catch {
    // Går den inte att läsa antar vi Windows och låter kopplingen bete sig som
    // förut. Att gissa "inte Windows" hade stängt dörren för någon som har appen.
    platformOs = 'win';
  }
  return platformOs;
}

function describeDesktop(info) {
  if (!info.enabled) return 'Inte påslagen. Tillägget pratar bara med flikar.';
  if (info.connected) {
    const names = info.sources.map(s => s.name).join(', ');
    return names
      ? `Ansluten på port ${info.port}. Styr just nu: ${names}.`
      : `Ansluten på port ${info.port}. Inget program spelar just nu.`;
  }
  if (info.error === 'appen avvisade token') return 'Appen avvisade din token. Kör flow-probe pair igen.';
  if (info.error === 'åtkomst till 127.0.0.1 saknas') return 'Åtkomsten till din egen maskin togs bort. Tryck Anslut igen.';
  if (!info.hasToken) return 'Ingen token angiven.';
  return 'Appen svarar inte — är flow-probe serve igång? Flow fortsätter försöka.';
}

async function renderDesktop() {
  const state = document.getElementById('desktop-state');
  const button = document.getElementById('desktop-toggle');
  const input = document.getElementById('desktop-token');

  if (await currentOs() !== 'win') {
    state.textContent =
      'Flow Desktop finns bara för Windows. Musik i webbläsaren dämpas som vanligt '
      + 'här — det är program utanför webbläsaren som kräver appen.';
    button.disabled = true;
    input.disabled = true;
    return;
  }

  let info;
  try { info = await control('desktop-info'); } catch { info = null; }
  if (!info) { state.textContent = 'Kunde inte läsa kopplingen.'; return; }

  desktopConnected = info.enabled;
  state.textContent = describeDesktop(info);
  button.textContent = info.enabled ? 'Koppla från' : 'Anslut';
  button.className = info.connected ? 'on' : '';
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
    state.textContent = 'Kopplar från…';
    control('desktop-disconnect').then(renderDesktop).catch(e => { state.textContent = String(e?.message ?? e); });
    return;
  }

  const token = input.value.trim();
  if (!token) {
    state.textContent = 'Klistra in token du fick av flow-probe pair.';
    return;
  }

  chrome.permissions.request({ origins: [LOOPBACK_ORIGIN] })
    .then(async ok => {
      if (!ok) {
        state.textContent = 'Du avböjde åtkomst till din egen maskin. Kopplingen kan inte öppnas utan den.';
        return;
      }
      state.textContent = 'Ansluter…';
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
    rows.push(['AI-detektion', 'behörighet saknas — ladda om tillägget']);
  }

  // Auto-degradering: tjänster som visat sig behöva mer än det generiska lagret.
  const seen = new Set();
  for (const d of status.session?.diagnostics ?? []) {
    const key = `${d.origin}|${d.reason}`;
    if (seen.has(key)) continue;
    seen.add(key);
    const text = {
      'player-restored-volume': 'spelaren återställer volymen — Flow tar tillbaka den',
      'ducking-unsupported': 'spelaren vinner volymstriden — behöver en anpassning',
      // Fördröjningen är hela poängen med den här raden: den visar att det var
      // spelaren och inte användaren, vilket är underlaget för att sätta
      // reassertWhileDucked på tjänstens registerpost.
      'player-restored-volume-late': d.afterMs
        ? `spelaren återställde volymen efter ${(d.afterMs / 1000).toFixed(1)} s — utanför fönstret, dämpningen släpptes`
        : 'spelaren återställde volymen efter fönstret — dämpningen släpptes',
      'autoplay-blocked': 'webbläsaren blockerade automatisk uppspelning',
    }[d.reason] ?? d.reason;
    rows.push([d.origin?.replace(/^https?:\/\//, '') ?? 'okänd', text]);
  }

  if (!rows.length) rows.push(['Allt ser bra ut', 'inga avvikelser registrerade']);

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

render();
renderRegistry();
renderDesktop();

// Diagnostikvyn ritades aldrig: funktionen fanns, anropet saknades, och avsnittet
// stod tomt oavsett vad som hänt. Anropet råkade sedan bli inlagt två gånger.
renderDiagnostics();
