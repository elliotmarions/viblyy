/**
 * Flow — settings and onboarding.
 *
 * Chrome offers no manual control for `optional_host_permissions`; they must be
 * requested by the extension itself, and `chrome.permissions.request()` requires a
 * user gesture. This page is therefore not cosmetic — it is the only route to
 * access, and has to exist before anything else can be tested.
 *
 * The catalogue below moves into the provider registry in step 7. Until then it
 * lives here.
 */

// Imported, not copied: an origin that drifted apart between the page and the
// worker would give a permission that is requested but never used.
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

/* What the catalogue covers, as origins. Anything granted that is not in here was
   typed into the field on the page, and is shown as such. */
const CATALOG_ORIGINS = new Set(Object.values(CATALOG).flat().map(item => pattern(item.host)));

const SVG = 'http://www.w3.org/2000/svg';

/**
 * The marks inside the pills. Built here rather than written in options.html because
 * the pills are built here; `.icon` carries the stroke, so they are the same weight as
 * every other icon on the page.
 *
 * Both are decorative. The plus sits inside a button whose accessible name already
 * says "Allow Tidal (listen.tidal.com)", and the cross inside one that says "Remove" —
 * a screen reader should read that once, not twice.
 */
function mark(d, box = 16) {
  const svg = document.createElementNS(SVG, 'svg');
  svg.setAttribute('class', 'icon');
  svg.setAttribute('viewBox', `0 0 ${box} ${box}`);
  svg.setAttribute('aria-hidden', 'true');
  svg.setAttribute('focusable', 'false');
  const path = document.createElementNS(SVG, 'path');
  path.setAttribute('d', d);
  svg.append(path);
  return svg;
}

const plus = () => mark('M8 3.5v9M3.5 8h9');
const cross = () => mark('M4 4l8 8M12 4l-8 8');

const msg = document.getElementById('msg');

function say(text, isError = false) {
  msg.textContent = text;
  msg.className = isError ? 'err' : '';
}

async function grantedOrigins() {
  const all = await chrome.permissions.getAll();
  return new Set(all.origins ?? []);
}

/* The permissions that ship with the extension. `grantedPill` below is where this
   matters: they are granted from the start and cannot be taken back. */
const BUILT_IN = new Set(chrome.runtime.getManifest().host_permissions ?? []);

/**
 * Which AI services the registry can actually detect.
 *
 * The catalogue above lists what can be allowed; the registry decides whether
 * anything happens once you do. The two drifted apart: the catalogue offered five
 * services while the registry only recognised Claude, so four of them could be
 * switched on and then do nothing at all.
 *
 * The question goes to the service worker rather than the bundled file, because a
 * remote update may have added providers since the extension was installed. The
 * badge should then disappear by itself, without anyone editing here.
 *
 * `null` means "don't know" — then nothing is marked. Guessing the other way would
 * mean writing "not supported yet" on services that work.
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

/**
 * One service, one pill.
 *
 * Three shapes, and only the exceptions carry words. A service Flow already reaches
 * is a fact — the group above it has said what happens to it, and the pill's job is
 * to be in that group. A service that still needs permission is the only thing here
 * that can be pressed, so it is a button. A service the registry cannot detect is
 * the awkward one: allowing it would succeed and change nothing, so it says so.
 */
function servicePill(kind, item, granted, supported) {
  const origin = pattern(item.host);

  // The registry doesn't recognise the service yet, so nothing happens if you allow
  // it. Say so, instead of letting it look finished.
  if (kind === 'ai' && supported && !supported.has(item.id)) {
    const el = document.createElement('span');
    el.className = 'pill off';
    el.title = item.host;
    const tag = document.createElement('span');
    tag.className = 'pill-tag';
    tag.textContent = 'not supported yet';
    el.append(item.name, ' ', tag);
    return el;
  }

  if (granted.has(origin)) return grantedPill(item.name, item.host, origin);

  const button = document.createElement('button');
  button.type = 'button';
  button.className = 'pill';
  button.title = item.host;
  button.setAttribute('aria-label', `Allow ${item.name} (${item.host})`);
  button.append(plus(), item.name);
  button.addEventListener('click', () => toggle(origin, false, item.name));
  return button;
}

/**
 * A permission Flow already holds.
 *
 * The cross appears only where it would work. Services we support officially sit in
 * the manifest and are granted from the start, so Flow works right after installation
 * without anyone doing anything — and permissions.remove() cannot touch them. A cross
 * on those pills would be a button that does nothing, which is worse than no button.
 * To turn Flow off there is the main switch in the popup: access is one thing,
 * activation another.
 */
function grantedPill(label, title, origin) {
  const el = document.createElement('span');
  el.className = 'pill';
  el.title = title;
  el.append(label);
  if (BUILT_IN.has(origin)) return el;

  const remove = document.createElement('button');
  remove.type = 'button';
  remove.className = 'pill-x';
  remove.title = `Remove access to ${label}`;
  remove.setAttribute('aria-label', `Remove access to ${label}`);
  remove.append(cross());
  remove.addEventListener('click', () => toggle(origin, true, label));
  el.append(remove);
  return el;
}

const hostOf = origin => origin.replace(/^\*:\/\//, '').replace(/\/\*$/, '');

async function render() {
  const granted = await grantedOrigins();
  const supported = await supportedAiIds();

  for (const [kind, items] of Object.entries(CATALOG)) {
    document.getElementById(kind).replaceChildren(
      ...items.map(item => servicePill(kind, item, granted, supported)),
    );
  }

  /*
    Everything granted that the catalogue doesn't know about was typed in here, and
    is shown — otherwise it looks as if it vanished the moment it was added. The
    loopback origin is the one exception: it is the desktop app's connection, not a
    service, and it reports for itself under Advanced.
  */
  const custom = [...granted].filter(o => !CATALOG_ORIGINS.has(o) && o !== LOOPBACK_ORIGIN);

  /*
    The count is what Flow knows, not what Chrome has said yes to. Those were the same
    number for the thirteen in the manifest, and the summary line is read closed — so
    it has to keep meaning something on the day they differ.
  */
  const total = CATALOG_ORIGINS.size + custom.length;
  document.getElementById('services-state').textContent =
    total === 1 ? '1 supported' : `${total} supported`;

  document.getElementById('custom-group').hidden = custom.length === 0;
  document.getElementById('granted').replaceChildren(
    ...custom.map(origin => grantedPill(hostOf(origin), origin, origin)),
  );
}

/**
 * request() must be called directly in the click handler. Put an await before the
 * call and Chrome no longer counts the gesture as fresh, and the request is
 * rejected silently.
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

  // Tolerates pasting a whole address instead of just the domain.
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

// ------------------------------------------------------------ the registry

const control = (cmd, extra = {}) =>
  chrome.runtime.sendMessage({ channel: 'flow/control', cmd, ...extra });

function describeSource(info) {
  if (info.source === 'bundled') {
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
      // A failed attempt makes nothing worse — the old version stays in place.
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

// ------------------------------------------------------------ the desktop app

let desktopConnected = false;

function describeDesktop(info) {
  if (!info.enabled) return 'Not enabled. The extension only talks to tabs.';
  if (info.connected) {
    const names = info.sources.map(s => s.name).join(', ');
    return names
      ? `Connected on port ${info.port}. Currently controlling: ${names}.`
      : `Connected on port ${info.port}. No application is playing right now.`;
  }
  if (info.error === 'bad-token') return 'The app rejected your token. Run flow-probe pair again.';
  if (info.error === 'no-loopback-permission') return 'Access to your own machine was removed. Press Connect again.';
  if (!info.hasToken) return 'No token entered.';
  return 'The app is not responding — is flow-probe serve running? Flow keeps trying.';
}

async function renderDesktop() {
  const section = document.getElementById('desktop-section');
  const state = document.getElementById('desktop-state');
  const button = document.getElementById('desktop-toggle');

  let info;
  try { info = await control('desktop-info'); } catch { info = null; }

  // The registry decides whether the connection is even on offer — see
  // `desktop.available` in providers.json. If the answer doesn't arrive we don't
  // know, and then hidden is the right guess: a pairing box against an app that
  // can't be downloaded is the only one of the two failures the user notices. The
  // interval below redraws every three seconds, so a temporary gap fixes itself.
  section.hidden = !info?.available;
  if (!info?.available) return;

  desktopConnected = info.enabled;
  state.textContent = describeDesktop(info);
  button.textContent = info.enabled ? 'Disconnect' : 'Connect';
  button.className = info.connected ? 'btn on' : 'btn';
}

/**
 * The status line must be able to change without the user touching anything. The
 * app can go down and come back while the page is open, and a line saying
 * "Connected" about a dead connection is worse than no line at all.
 */
setInterval(() => {
  if (document.visibilityState === 'visible') renderDesktop();
}, 3000);

/**
 * Same rule as for the services above: permissions.request() must sit directly in
 * the click handler. One await before the call and Chrome stops counting the
 * gesture as fresh.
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
      // The field is cleared so the token isn't left in plain text on screen. It
      // stays in the extension's storage — that is where it belongs.
      input.value = '';
      await renderDesktop();
    })
    .catch(e => { state.textContent = String(e?.message ?? e); });
});

// ------------------------------------------------------------ diagnostics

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
    rows.push(['AI detection', 'permission missing — reload the extension', true]);
  }

  // Auto-degradation: services that turned out to need more than the generic layer.
  let anomalies = 0;
  const seen = new Set();
  for (const d of status.session?.diagnostics ?? []) {
    const key = `${d.origin}|${d.reason}`;
    if (seen.has(key)) continue;
    seen.add(key);
    anomalies++;
    const text = {
      'player-restored-volume': 'the player keeps resetting the volume — Flow takes it back',
      'ducking-unsupported': 'the player wins the volume fight — needs an adjustment',
      // The delay is the whole point of this line: it shows it was the player and
      // not the user, which is the evidence for setting reassertWhileDucked on the
      // service's registry entry.
      'player-restored-volume-late': d.afterMs
        ? `the player reset the volume after ${(d.afterMs / 1000).toFixed(1)} s — outside the window, the duck was released`
        : 'the player reset the volume after the window — the duck was released',
      'autoplay-blocked': 'the browser blocked autoplay',
    }[d.reason] ?? d.reason;
    rows.push([d.origin?.replace(/^https?:\/\//, '') ?? 'unknown', text, true]);
  }

  if (!rows.length) rows.push(['Everything looks fine', 'no anomalies recorded']);

  renderAdvancedState(anomalies, status.detection?.hasWebRequest !== false);

  for (const [name, detail, isProblem] of rows) {
    const li = document.createElement('li');
    const left = document.createElement('span');
    left.className = 'name';
    left.textContent = name;
    const right = document.createElement('span');
    right.className = isProblem ? 'host warn' : 'host';
    right.textContent = detail;
    li.append(left, right);
    list.append(li);
  }
}

/**
 * The drawer reports before it is opened, and opens itself when it has something to
 * say.
 *
 * That is the whole condition for hiding anything on this page: a quiet state may be
 * folded away, a state the person came here to find may not. Nobody opens `Advanced`
 * to read that everything is fine — they open it because the music stayed down, and
 * a collapsed section would be a worse place for that answer than the old flat list.
 *
 * Runs once, from renderDiagnostics at load. It must not be put on the desktop
 * interval: a drawer that reopens every three seconds cannot be closed.
 */
function renderAdvancedState(anomalies, hasWebRequest) {
  const state = document.getElementById('advanced-state');
  const issues = anomalies + (hasWebRequest ? 0 : 1);

  state.textContent = issues === 0
    ? 'Nothing to report'
    : issues === 1 ? '1 to look at' : `${issues} to look at`;
  state.classList.toggle('warn', issues > 0);

  if (issues > 0) document.getElementById('advanced').open = true;
}

// ------------------------------------------------------------ appearance

/**
 * The stamp is applied immediately, not at the next page load: someone switching
 * mode wants to see the switch. `theme-init.js` does the same at startup, and the
 * popup re-reads the value the next time it opens.
 */
function applyTheme(theme) {
  const root = document.documentElement;
  if (theme === 'light' || theme === 'dark') root.dataset.theme = theme;
  else delete root.dataset.theme;

  for (const button of document.querySelectorAll('#theme button')) {
    button.setAttribute('aria-pressed', String(button.dataset.value === theme));
  }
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

// ------------------------------------------------------------ resume behaviour

/**
 * `resumeMode` controls exactly one thing: whether Flow may override a pause the
 * user made themselves. The music starts in both modes — `restore()` fires when the
 * AI begins answering either way — but in `respect-manual` the tap only touches
 * elements it turned down or paused itself. Hence the label says "also", not "start
 * the music".
 */
const RESUME_HELP = {
  'respect-manual': 'Music you paused by hand stays paused.',
  'always': 'Music starts even if you paused it yourself.',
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

// The diagnostics view was never drawn: the function existed, the call was
// missing, and the section stayed empty whatever had happened. The call then
// happened to get added twice.
renderDiagnostics();
