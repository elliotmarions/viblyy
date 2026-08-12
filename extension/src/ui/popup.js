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

async function renderStatus() {
  const el = document.getElementById('status');
  let s;
  try { s = await send('status'); } catch { s = null; }

  if (!s) {
    el.textContent = 'Kunde inte nå Flow.';
    el.className = 'idle';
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

  const parts = [];
  if (music.length) parts.push(`🎵 ${[...new Set(music)].join(', ')}`);
  if (ai.length) parts.push(`🤖 ${ai.join(', ')}`);

  if (!music.length && blocked) {
    // Viktig skillnad: något spelar, men Flow får inte röra det. Utan den här
    // texten ser det ut som att musiken inte hittas alls.
    el.textContent = `Något spelar, men Flow saknar åtkomst till fliken. Öppna Tjänster nedan.`;
    el.className = '';
    return;
  }

  if (!music.length) {
    el.textContent = ai.length
      ? `Ingen musik spelar · 🤖 ${ai.join(', ')}`
      : 'Ingen musik hittad, inga tjänster insläppta än.';
    el.className = 'idle';
    return;
  }

  el.textContent = parts.join('  ·  ');
  el.className = '';
}

// ------------------------------------------------------------ kontroller

function paintSegment(id, value) {
  for (const button of document.querySelectorAll(`#${id} button`)) {
    button.setAttribute('aria-pressed', String(button.dataset.value === value));
  }
}

function paint() {
  document.getElementById('enabled').checked = !!settings.enabled;
  paintSegment('mode', settings.mode);
  paintSegment('resumeMode', settings.resumeMode);

  const pct = Math.round(settings.duckVolume * 100);
  document.getElementById('duckVolume').value = String(pct);
  document.getElementById('duckVolumeOut').textContent = `${pct} %`;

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
  document.getElementById('duckVolumeOut').textContent = `${slider.value} %`;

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
