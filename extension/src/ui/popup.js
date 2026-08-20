/**
 * Flow — popup.
 *
 * Håller ingen egen sanning. Allt tillstånd bor i service workern; popupen läser
 * och skriver. Den lever bara så länge den är öppen, så den får aldrig bli det
 * ställe där något viktigt sparas.
 */

const send = (cmd, extra = {}) =>
  chrome.runtime.sendMessage({ channel: 'flow/control', cmd, ...extra });

const RESUME_HELP = {
  'respect-manual':
    'Flow tar bara tillbaka musik den själv dämpat. Pausar du manuellt förblir det pausat.',
  'always':
    'Musiken startar vid varje skickat meddelande, oavsett vem som pausade senast.',
};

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

/**
 * En tjänst som chip med ikon ur spriten i popup.html.
 *
 * Ikonen är ett `<use>` och inte en emoji: emojin ritas av systemets teckensnitt,
 * går inte att färga med tokens och står utanför resten av ikonspråket.
 */
function chip(kind, label) {
  const el = document.createElement('span');
  el.className = kind === 'ai' ? 'chip ai' : 'chip';

  const svg = document.createElementNS(SVG, 'svg');
  svg.setAttribute('class', 'icon');
  svg.setAttribute('aria-hidden', 'true');
  const use = document.createElementNS(SVG, 'use');
  use.setAttribute('href', kind === 'ai' ? '#i-ai' : '#i-music');
  svg.append(use);

  el.append(svg, document.createTextNode(label));
  return el;
}

/**
 * Prick, mening, chips. Pricken bär aldrig betydelsen ensam — meningen säger
 * samma sak i klartext, annars är raden obrukbar för den som inte ser färg.
 */
function showStatus(line, state, chips = []) {
  document.getElementById('status').className = state === 'on' ? 'status' : 'status idle';
  document.getElementById('status-dot').className = state === 'idle' ? 'dot' : `dot ${state}`;
  document.getElementById('status-line').textContent = line;
  document.getElementById('status-chips').replaceChildren(...chips);
}

async function renderStatus() {
  let s;
  try { s = await send('status'); } catch { s = null; }

  if (!s) {
    showStatus('Kunde inte nå Flow.', 'err');
    return;
  }

  const music = (s.audibleTabs ?? [])
    .filter(t => t.origin)
    .map(t => labelFor(t.origin, 'music'));

  const blocked = (s.blockedTabs ?? []).length;

  // AI-tjänster som är insläppta och alltså kan detekteras.
  const origins = s.grantedOrigins ?? [];
  const ai = (registry.ai ?? [])
    .filter(p => (p.match ?? []).some(m => origins.includes(m)))
    .map(p => p.label);

  // Alla fem AI-tjänsterna ligger i manifestet och är alltså insläppta från
  // start. Radas de upp vid varje öppning fyller de statusrutan med något som
  // aldrig ändrar sig och skymmer det som gör det: vilken musik som spelar.
  const aiChips = ai.length > 2
    ? [chip('ai', `${ai.length} AI-tjänster`)]
    : ai.map(label => chip('ai', label));

  if (!music.length && blocked) {
    // Viktig skillnad: något spelar, men Flow får inte röra det. Utan den här
    // texten ser det ut som att musiken inte hittas alls.
    showStatus('Något spelar, men Flow saknar åtkomst till fliken.', 'warn', aiChips);
    return;
  }

  if (!music.length) {
    showStatus(
      ai.length ? 'Ingen musik spelar just nu.' : 'Ingen musik hittad, inga tjänster insläppta än.',
      'idle',
      aiChips,
    );
    return;
  }

  const playing = [...new Set(music)].map(label => chip('music', label));

  showStatus(
    ai.length ? 'Redo — dämpar när svaret är färdigt.' : 'Musik hittad, men ingen AI-tjänst är insläppt.',
    ai.length ? 'on' : 'idle',
    [...playing, ...aiChips],
  );
}

// ------------------------------------------------------------ styrande flik

const CONTROL_HELP = {
  auto: 'Flow följer den AI-flik du senast använde. Låser du en flik rör de andra ' +
        'aldrig musiken, hur mycket de än skriver.',
  pinned: 'Låst. Bara den här fliken dämpar och tar tillbaka musiken — andra AI-flikar ' +
          'kan skriva klart utan att det hörs.',
  alone: 'Bara en AI-flik är öppen, så det finns inget att välja mellan än. Öppnar du ' +
         'fler dyker de upp här.',
};

/** En rad i väljaren. `tag` är den lilla texten till höger, eller null. */
function pickerRow({ icon, name, tag, pressed, onPick }) {
  const button = document.createElement('button');
  button.type = 'button';
  button.setAttribute('aria-pressed', String(pressed));

  const svg = document.createElementNS(SVG, 'svg');
  svg.setAttribute('class', 'icon');
  svg.setAttribute('aria-hidden', 'true');
  const use = document.createElementNS(SVG, 'use');
  use.setAttribute('href', icon);
  svg.append(use);

  const label = document.createElement('span');
  label.className = 'name';
  label.textContent = name;
  // Titeln kapas i layouten, så hela namnet får bo i tooltipen.
  button.title = name;

  button.append(svg, label);
  if (tag) {
    const badge = document.createElement('span');
    badge.className = 'tag';
    badge.textContent = tag;
    button.append(badge);
  }

  button.addEventListener('click', onPick);
  return button;
}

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

async function renderTabs(info) {
  const section = document.getElementById('control-section');
  info ??= await send('ai-tabs').catch(() => null);

  // Tröskeln var två öppna AI-flikar, med motiveringen att valet redan är gjort med
  // en enda. Den motiveringen var fel om själva funktionen: en kontroll som bara
  // finns ibland går inte att hitta när man behöver den, och den som letar efter den
  // och inte ser den kan inte skilja "gömd med flit" från "trasig". Den visas nu så
  // fort det finns en AI-flik alls, och säger i klartext när det inte finns fler.
  if (!info || !(info.tabs ?? []).length) {
    section.hidden = true;
    return;
  }
  section.hidden = false;
  const ensam = info.tabs.length < 2;

  const pinned = info.pinnedTabId;
  pinnedTabId = pinned;
  const rows = [
    pickerRow({
      icon: '#i-auto',
      name: 'Automatiskt',
      tag: 'följer fokus',
      pressed: pinned === null,
      onPick: () => pick(null),
    }),
    ...info.tabs.map(tab => pickerRow({
      icon: '#i-lock',
      name: tabName(tab),
      tag: tab.label,
      pressed: pinned === tab.id,
      onPick: () => pick(tab.id),
    })),
  ];

  document.getElementById('aiTabs').replaceChildren(...rows);
  document.getElementById('controlHelp').textContent =
    CONTROL_HELP[pinned !== null ? 'pinned' : ensam ? 'alone' : 'auto'];
}

/**
 * Väljer man den redan låsta fliken igen släpps låsningen — raden är en växel.
 *
 * Svaret från `pin-ai-tab` är samma form som `ai-tabs`, så ritningen görs på det i
 * stället för på ett nytt anrop. Två anrop hade kunnat visa två olika sanningar.
 */
async function pick(tabId) {
  const next = tabId === pinnedTabId ? null : tabId;
  const info = await send('pin-ai-tab', { tabId: next }).catch(() => null);
  await renderTabs(info);
}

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
  document.getElementById('duckVolumeOut').textContent = `${slider.value} %`;
  slider.style.setProperty('--pct', `${(Number(slider.value) / Number(slider.max)) * 100}%`);

  // Reglaget bottnar på 1 %, så någon som drar hela vägen ner för att få tystnad
  // hamnar där och undrar varför. Svaret hör hemma där handen är.
  document.getElementById('volumeHelp').textContent =
    Number(slider.value) <= Number(slider.min)
      ? 'Lägsta nivån är 1 %. Vill du ha tystnad, välj Pausa här ovan.'
      : 'Andel av volymen som spelar. Dra för att höra nivån direkt.';
}

function paint() {
  document.getElementById('enabled').checked = !!settings.enabled;
  paintSegment('mode', settings.mode);
  paintSegment('resumeMode', settings.resumeMode);

  const pct = Math.round(settings.duckVolume * 100);
  document.getElementById('duckVolume').value = String(pct);
  paintVolume();

  // Dämpningsnivån är meningslös i pausläge.
  document.getElementById('volume-section').hidden = settings.mode === 'pause';
  document.getElementById('resumeHelp').textContent = RESUME_HELP[settings.resumeMode] ?? '';
}

async function patch(changes) {
  settings = await send('settings', { patch: changes });
  paint();
}

document.getElementById('enabled').addEventListener('change', ev => {
  patch({ enabled: ev.target.checked });
});

for (const id of ['mode', 'resumeMode']) {
  document.getElementById(id).addEventListener('click', ev => {
    const value = ev.target.closest('button')?.dataset.value;
    if (value) patch({ [id]: value });
  });
}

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

document.getElementById('openOptions').addEventListener('click', ev => {
  ev.preventDefault();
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
