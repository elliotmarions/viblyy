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
let wasDuckedBefore = null;
let previewQueued = false;

slider.addEventListener('input', () => {
  paintVolume();

  // Reglaget fyrar snabbare än ett meddelande hinner tur och retur. Utan
  // strypning köas de på hög och siffran springer ifrån ljudet — det låter som
  // lagg fast det är kö. En i taget per animationsruta räcker gott för örat.
  if (previewQueued) return;
  previewQueued = true;
  requestAnimationFrame(async () => {
    previewQueued = false;
    try { await send('preview', { volume: Number(slider.value) / 100 }); } catch { /* tyst */ }
  });
});

slider.addEventListener('change', async () => {
  await patch({ duckVolume: Number(slider.value) / 100 });
  // Var musiken inte dämpad innan man började dra ska den inte lämnas dämpad.
  if (wasDuckedBefore === false) await send('restore').catch(() => {});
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

  // Avgörs en gång vid start, inte mitt under dragningen — ett status-anrop
  // pratar med varje musikflik och har inget att göra i en reglagehändelse.
  wasDuckedBefore = !!s?.agents?.some(a => a.elements?.some(e => e.duckedByUs));

  paint();
  await renderStatus();
})();
