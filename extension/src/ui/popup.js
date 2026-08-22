/**
 * Flow — popup.
 *
 * Håller ingen egen sanning. Allt tillstånd bor i service workern; popupen läser
 * och skriver. Den lever bara så länge den är öppen, så den får aldrig bli det
 * ställe där något viktigt sparas.
 */

const send = (cmd, extra = {}) =>
  chrome.runtime.sendMessage({ channel: 'flow/control', cmd, ...extra });

let registry = { music: [], ai: [] };
let settings = null;

// ------------------------------------------------------------ status

function labelFor(origin, kind) {
  const entry = (registry[kind] ?? []).find(p =>
    (p.match ?? []).some(m => {
      try { return new RegExp('^' + m.replace(/[.+^${}()|[\]\\]/g, '\\$&').replace(/\*/g, '.*') + '$').test(origin + '/'); }
      catch { return false; }
    }));
  return entry?.label ?? origin.replace(/^https?:\/\//, '');
}

const SVG = 'http://www.w3.org/2000/svg';

function icon(href) {
  const svg = document.createElementNS(SVG, 'svg');
  svg.setAttribute('class', 'icon');
  svg.setAttribute('aria-hidden', 'true');
  const use = document.createElementNS(SVG, 'use');
  use.setAttribute('href', href);
  svg.append(use);
  return svg;
}

/** En musiktjänst som chip. */
function musicChip(label) {
  const el = document.createElement('span');
  el.className = 'chip';
  el.append(icon('#i-music'), document.createTextNode(label));
  return el;
}

/**
 * Den AI-tjänst som styr musiken, i tjänstens egen märkesfärg.
 *
 * Chipet visade förut hur många tjänster som var insläppta — men alla ligger i
 * manifestet och är insläppta från installation, så den siffran ändrade sig
 * aldrig. Det som varierar är vem som styr, och det är också svaret på frågan man
 * ställer när man öppnar popupen mitt i något: varför dämpades det just nu?
 *
 * Färgen bär ingenting ensam. Namnet står bredvid den, och chipet har samma form
 * oavsett tjänst.
 */
function serviceChip(providerId, label) {
  const el = document.createElement('span');
  el.className = 'chip svc';
  el.dataset.svc = providerId;
  el.append(icon('#i-ai'), document.createTextNode(label));
  return el;
}

/**
 * Ett tillstånd i taget.
 *
 * `sub` är null när det inte finns något att säga som inte redan står på skärmen.
 * Underraden förklarade förut varje kontroll för sig, abstrakt och alltid — men
 * allt den sa gick att läsa ur kontrollerna strax under. Nu talar den bara om det
 * som inte går att läsa någon annanstans.
 */
function showStatus({ line, sub = null, state = '', chips = [], fix = null }) {
  document.getElementById('status').className = state ? `status ${state}` : 'status';
  document.getElementById('status-line').textContent = line;

  const subEl = document.getElementById('status-sub');
  subEl.hidden = !sub;
  subEl.textContent = sub ?? '';

  const slot = document.getElementById('status-fix');
  if (fix) {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'fix-btn';
    button.textContent = fix.label;
    button.addEventListener('click', fix.onClick);
    slot.replaceChildren(button);
  } else {
    slot.replaceChildren();
  }

  document.getElementById('status-chips').replaceChildren(...chips);
}

async function renderStatus() {
  let s;
  try { s = await send('status'); } catch { s = null; }

  if (!s) {
    showStatus({ line: "Couldn't reach Flow.", state: 'err' });
    return;
  }

  if (!s.settings?.enabled) {
    // Ingen underrad: brytaren bredvid står redan synligt i av-läge, och en mening
    // som förklarar vad "avstängd" betyder är en rad till, inte hjälp.
    showStatus({ line: 'Flow is off' });
    return;
  }

  const music = [...new Set(
    (s.audibleTabs ?? []).filter(t => t.origin).map(t => labelFor(t.origin, 'music')),
  )];
  const blocked = (s.blockedTabs ?? []).length;

  // Vem styr? Ur samma lista som väljaren ritas ur, så de två aldrig kan säga
  // olika saker om samma läge.
  const ai = s.aiTabs ?? {};
  const driving = (ai.tabs ?? []).find(t => t.id === ai.controllingTabId) ?? null;
  const chips = [
    ...music.map(musicChip),
    ...(driving ? [serviceChip(driving.providerId, driving.label)] : []),
  ];

  // Håller Flow en dämpning just nu? Det är det enda tillstånd som inte går att
  // läsa ur kontrollerna, och därför det enda som förtjänar en underrad.
  const holding = ((s.session?.duckedTabs ?? []).length + (s.session?.pausedTabs ?? []).length) > 0;

  if (holding) {
    const nivå = Math.round((s.settings.duckVolume ?? 0.15) * 100);
    showStatus({
      state: 'ducking',
      line: s.settings.mode === 'pause' ? 'Music is paused' : `Turned down to ${nivå} %`,
      sub: driving ? `${driving.label} is writing.` : null,
      chips,
    });
    return;
  }

  if (!music.length && blocked) {
    // Viktig skillnad: något spelar, men Flow får inte röra det. Utan den här
    // texten ser det ut som att musiken inte hittas alls. Och en varning utan
    // utväg är en återvändsgränd, därför knappen.
    showStatus({
      state: 'warn',
      line: "Something is playing, but Flow can't reach the tab",
      sub: 'Allow the service and Flow can control the volume.',
      chips,
      fix: { label: 'Grant access', onClick: () => chrome.runtime.openOptionsPage() },
    });
    return;
  }

  if (!music.length) {
    showStatus({ line: 'No music playing', chips: driving ? [chips.at(-1)] : [] });
    return;
  }

  if (!driving) {
    showStatus({
      line: `${music[0]} is playing`,
      sub: 'No AI tab is open yet.',
      chips,
    });
    return;
  }

  showStatus({ state: 'live', line: `${music[0]} is playing`, chips });
}

// ------------------------------------------------------------ styrande flik

const CONTROL_HELP = {
  auto: 'Flow follows the AI tab you used last.',
  pinned: 'Locked. Only this tab turns the music down and brings it back.',
  alone: 'Only one AI tab is open. Open more and they show up here.',
};

/**
 * Namnet på en flik. Sidans titel först — den är det enda som skiljer två flikar
 * på samma tjänst åt, och det är precis det fallet väljaren finns för. Chrome
 * hänger på tjänstens namn i titeln, så det tas bort igen för att inte stå två
 * gånger på en rad som ändå är för smal.
 */
function tabName(tab) {
  const title = (tab.title ?? '').trim();
  if (!title) return tab.label;
  const trimmed = title.replace(new RegExp(`\\s*[-–—|]\\s*${tab.label}\\s*$`, 'i'), '').trim();
  return trimmed || tab.label;
}

let pinnedTabId = null;

/**
 * Väljaren är en rullgardin och inte en lodrät lista.
 *
 * Listan växte 39 px per öppen AI-flik, så popupens höjd blev olika från dag till
 * dag — och med tre flikar rullade den. En rullgardin kostar 34 px oavsett hur
 * många tjänster som är igång, vilket gör höjden förutsägbar.
 */
async function renderTabs(info) {
  const section = document.getElementById('control-section');
  info ??= await send('ai-tabs').catch(() => null);

  // Visas så fort det finns en AI-flik alls. Tröskeln var två, med motiveringen
  // att valet redan är gjort med en enda — men en kontroll som bara finns ibland
  // går inte att hitta när man behöver den, och den som letar och inte ser den
  // kan inte skilja "gömd med flit" från "trasig".
  if (!info || !(info.tabs ?? []).length) {
    section.hidden = true;
    return;
  }
  section.hidden = false;

  const pinned = info.pinnedTabId;
  pinnedTabId = pinned;

  const select = document.getElementById('aiTabs');
  const auto = document.createElement('option');
  auto.value = 'auto';
  auto.textContent = 'Follow last used';

  const options = [auto, ...info.tabs.map(tab => {
    const option = document.createElement('option');
    option.value = String(tab.id);
    option.textContent = `Lock to ${tabName(tab)}`;
    // Hela namnet i tooltipen — rullgardinen kapar långa titlar.
    option.title = tabName(tab);
    return option;
  })];

  select.replaceChildren(...options);
  select.value = pinned === null ? 'auto' : String(pinned);

  document.getElementById('controlHelp').textContent =
    CONTROL_HELP[pinned !== null ? 'pinned' : info.tabs.length < 2 ? 'alone' : 'auto'];
}

/**
 * Svaret från `pin-ai-tab` är samma form som `ai-tabs`, så ritningen görs på det i
 * stället för på ett nytt anrop. Två anrop hade kunnat visa två olika sanningar.
 */
async function pick(value) {
  const tabId = value === 'auto' ? null : Number(value);
  const info = await send('pin-ai-tab', { tabId }).catch(() => null);
  await renderTabs(info);
  await renderStatus();
}

document.getElementById('aiTabs').addEventListener('change', ev => pick(ev.target.value));

// ------------------------------------------------------------ kontroller

function paintSegment(id, value) {
  for (const button of document.querySelectorAll(`#${id} button`)) {
    button.setAttribute('aria-pressed', String(button.dataset.value === value));
  }
}

/**
 * Siffran och den fyllda delen av reglaget kommer ur samma värde. Låg man dem
 * på var sitt ställe hann de glida isär medan man drog.
 */
function paintVolume() {
  const slider = document.getElementById('duckVolume');
  const värde = Number(slider.value);

  const out = document.getElementById('duckVolumeOut');
  out.replaceChildren(document.createTextNode(String(värde)));
  const enhet = document.createElement('small');
  enhet.textContent = ' %';
  out.append(enhet);

  slider.setAttribute('aria-valuetext', `${värde} percent of the volume`);
  slider.style.setProperty('--pct', `${(värde / Number(slider.max)) * 100}%`);

  // Reglaget bottnar på 1 %, så någon som drar hela vägen ner för att få tystnad
  // hamnar där och undrar varför. Svaret hör hemma där handen är — men bara då.
  // En förklaring som alltid står framme är en rad till, inte hjälp.
  const help = document.getElementById('volumeHelp');
  const iBotten = värde <= Number(slider.min);
  help.hidden = !iBotten;
  help.textContent = iBotten ? 'The lowest level is 1%. For silence, choose Pause above.' : '';
}

function paint() {
  document.getElementById('enabled').checked = !!settings.enabled;
  paintSegment('mode', settings.mode);

  const pct = Math.round(settings.duckVolume * 100);
  document.getElementById('duckVolume').value = String(pct);
  paintVolume();

  // Dämpningsnivån är meningslös i pausläge.
  document.getElementById('volume-section').hidden = settings.mode === 'pause';
}

async function patch(changes) {
  settings = await send('settings', { patch: changes });
  paint();
  await renderStatus();
}

document.getElementById('enabled').addEventListener('change', ev => {
  patch({ enabled: ev.target.checked });
});

document.getElementById('mode').addEventListener('click', ev => {
  const value = ev.target.closest('button')?.dataset.value;
  if (value) patch({ mode: value });
});

// Live preview: medan reglaget dras dämpas musiken till det värdet med kort
// fade, så man hör nivån i stället för att gissa på en procentsats.
const slider = document.getElementById('duckVolume');
let previewQueued = false;
let previewInFlight = null;
let released = false;

slider.addEventListener('input', () => {
  paintVolume();
  released = false;

  // Reglaget fyrar snabbare än ett meddelande hinner tur och retur. Utan
  // strypning köas de på hög och siffran springer ifrån ljudet — det låter som
  // lagg fast det är kö. En i taget per animationsruta räcker gott för örat.
  if (previewQueued) return;
  previewQueued = true;
  requestAnimationFrame(() => {
    previewQueued = false;

    // Släppt sedan rutan köades. Då är restore redan på väg, och en preview som
    // landar efter den dämpar om musiken utan att något tar tillbaka den:
    // `restore` nollar `volumeBeforeDuck` när rampen är klar, så nästa preview
    // mäter den återställda volymen som ny grund och sänker därifrån. Musiken
    // stannar då på dämpad nivå tills nästa AI-tur råkar städa upp.
    if (released) return;
    previewInFlight = send('preview', { volume: Number(slider.value) / 100 }).catch(() => {});
  });
});

// Skickas utan att inväntas, och till workern och inte till popupens egen konsol:
// popupen är ett fönster som kan rivas mitt i hanteraren nedan, och då försvinner
// dess konsol med den. Markörerna visar hur långt släppet hann.
const mark = text => { send('log', { text }).catch(() => {}); };

slider.addEventListener('change', async () => {
  mark(`släpp på ${slider.value} %`);
  released = true;

  // Den sista previewen måste ha landat innan restore går iväg. De är två egna
  // vändor genom service workern och ordningen dem emellan är inte given —
  // uppmätt i tools/verify-preview-restore.mjs, där en preview efter restore
  // lämnar musiken på 0.120 av 0.800.
  await previewInFlight;
  previewInFlight = null;
  mark('previewen inväntad');

  await patch({ duckVolume: Number(slider.value) / 100 });
  mark('nivån sparad');

  // Villkorslöst. Vad som ska lämnas kvar avgörs per element i tappen, som är den
  // enda som vet vem som ägde dämpningen när dragningen började — popupen läste förr
  // en ögonblicksbild vid start och gissade utifrån den.
  await send('preview-end').catch(() => {});
});

document.getElementById('openOptions').addEventListener('click', () => {
  chrome.runtime.openOptionsPage();
});

// ------------------------------------------------------------ start

(async () => {
  try {
    registry = await fetch(chrome.runtime.getURL('src/registry/providers.json')).then(r => r.json());
  } catch { /* etiketterna faller tillbaka på domännamnet */ }

  const s = await send('status').catch(() => null);
  settings = s?.settings ?? { enabled: true, mode: 'duck', duckVolume: 0.15, resumeMode: 'respect-manual' };

  paint();
  await Promise.all([renderStatus(), renderTabs()]);
})();
