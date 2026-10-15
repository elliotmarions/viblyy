/**
 * Viblyy — settings and onboarding.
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

const CATALOG = {
  music: [
    { id: 'spotify',    name: 'Spotify',       host: 'open.spotify.com' },
    { id: 'ytmusic',    name: 'YouTube Music', host: 'music.youtube.com' },
    { id: 'youtube',    name: 'YouTube',       host: 'www.youtube.com' },
    { id: 'soundcloud', name: 'SoundCloud',    host: 'soundcloud.com' },
    { id: 'tidal',      name: 'Tidal',         host: 'listen.tidal.com' },
    { id: 'applemusic', name: 'Apple Music',   host: 'music.apple.com' },
    { id: 'deezer',     name: 'Deezer',        host: 'www.deezer.com' },
    { id: 'bandcamp',   name: 'Bandcamp',      host: 'bandcamp.com', also: ['*.bandcamp.com'] },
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
   typed into the field on the page, and is shown as such.

   `also` exists because one service can need more than one origin: Bandcamp plays
   albums on artist subdomains, so it holds both the apex and `*.bandcamp.com`. Those
   extra origins belong to a pill that is already drawn, so they count here — otherwise
   they would surface under "Added by you" as if someone had typed them. */
const originsOf = item => [item.host, ...(item.also ?? [])].map(pattern);
const CATALOG_ORIGINS = new Set(Object.values(CATALOG).flat().flatMap(originsOf));

/* Services, not origins. The two were the same number until Bandcamp needed a second
   origin, and the summary line means services — see the count below. */
const CATALOG_SERVICES = Object.values(CATALOG).flat().length;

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

/**
 * The page's only line to the worker. Every question on this page goes through it —
 * permissions, settings, the support payload.
 *
 * It used to sit halfway down the file under a "the registry" heading, because that was
 * the first thing to need it. When that section was removed the whole page lost its
 * transport, and everything failed at once in the quietest possible way: each caller
 * has a `catch` for a worker that is asleep, so a `ReferenceError` looked exactly like
 * an extension that had not woken up yet. It belongs at the top, where what it is for
 * is obvious.
 */
const control = (cmd, extra = {}) =>
  chrome.runtime.sendMessage({ channel: 'vibly/control', cmd, ...extra });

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
 * Three shapes, and only the exceptions carry words. A service Viblyy already reaches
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
 * A permission Viblyy already holds.
 *
 * The cross appears only where it would work. Services we support officially sit in
 * the manifest and are granted from the start, so Viblyy works right after installation
 * without anyone doing anything — and permissions.remove() cannot touch them. A cross
 * on those pills would be a button that does nothing, which is worse than no button.
 * To turn Viblyy off there is the main switch in the popup: access is one thing,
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

// `*://*.svtplay.se/*`, as the popup's "Allow on svtplay.se" asks for it, reads svtplay.se.
const hostOf = origin => origin.replace(/^\*:\/\//, '').replace(/\/\*$/, '').replace(/^\*\./, '');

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
    is shown — otherwise it looks as if it vanished the moment it was added. There is
    no exception left to make: every granted origin is a service the user named.
  */
  const custom = [...granted].filter(o => !CATALOG_ORIGINS.has(o));

  /*
    The count is what Viblyy knows, not what Chrome has said yes to. Those were the same
    number for the thirteen in the manifest, and the summary line is read closed — so
    it has to keep meaning something on the day they differ.
  */
  const total = CATALOG_SERVICES + custom.length;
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

/**
 * The domain in what someone typed, or null.
 *
 * Two jobs, and the second is the one that was missing. It tolerates a whole pasted
 * address, because people paste addresses and a page that scolds them for it is a worse
 * page. And it answers whether the result NAMES ONE SITE — which `new URL()` does not:
 * it reports whether a string parses, and `*` parses. Its hostname is `*`, the field
 * wrapped that into a pattern reaching every site there is, and the user's next sight
 * was Chrome asking them to allow exactly that. Nothing was granted behind anyone's
 * back; the field simply had no business making the offer.
 *
 * `*.example.com` is kept, because Chrome means something precise by it — that domain
 * and its subdomains — and it is a reasonable thing to want. A wildcard anywhere else
 * is not: `*` alone, `*.com`, or a `*` inside a label all widen the reach past the
 * point where the person could say which sites they just allowed.
 *
 * A name with no dot is refused too. `localhost` is the only one anyone would type,
 * and Viblyy has nothing to reach on this machine: the extension controls tabs, and a
 * page served from localhost is added by its host like any other site.
 *
 * Named, and not inlined in the handler, so it can be measured: tools/verify-options-page.mjs.
 *
 * NOTHING CALLS THIS IN v1, and that is deliberate. The field it parsed needs a
 * wildcard `optional_host_permissions` entry covering every scheme and host — the widest
 * thing a manifest can say — and that was dropped before the first store submission, on
 * an extension with no review history. The parser stays because it is the part that was
 * hard to get right, and its test still runs against it; the field comes back with the
 * permission in v1.1.
 */
function hostFromInput(raw) {
  const trimmed = String(raw ?? '').trim();
  if (!trimmed) return null;

  let host;
  try {
    host = new URL(trimmed.includes('://') ? trimmed : `https://${trimmed}`).hostname;
  } catch {
    return null;
  }

  // Two or more labels, letters/digits/hyphen only, with an optional `*.` in front.
  return /^(\*\.)?[a-z0-9-]+(\.[a-z0-9-]+)+$/i.test(host) ? host.toLowerCase() : null;
}

// ------------------------------------------------------------ the registry

/*
  Nothing. The URL is a constant in `registry.js`, the check runs on an alarm, and the
  page says nothing about either.

  What stood here was a version line, a URL field and an "Update now" button. The line
  read "Version 15, shipped with the extension. No remote version fetched yet." — which
  is not a state anyone can act on: it says a check has not happened yet or did not
  bring anything new, on a machine where Viblyy is working perfectly either way. Offered
  as a sentence in a settings page it reads as a fault, and the button beside it as a
  repair for it. Neither was true.

  The registry's state is now three numbers in the copied support report, where a thing
  the user cannot fix belongs — and where whoever is asked about it can actually read
  them: bundled, active, and when the last check ran.
*/

// ------------------------------------------------------------ support

/*
  The diagnostics list lived here until 2026-08-27 — a row per provider reading
  "signal: network", a row per anomaly, and `renderAdvancedState` opening the drawer
  when there was something in it. It asked the user to be the one who reads and
  interprets. What follows reverses that: they press a button and the machine writes
  the report.

  Everything in the blob comes from one payload, `support-info`, and that is the point.
  The worker decides there, once, what may leave — see `supportInfo()` in index.js. This
  file only lays it out. If a future field is added to the worker's `status()`, it
  cannot reach a stranger's inbox through here, because this never reads `status()`.
*/

/**
 * The browser and the platform, in as few bits as will do.
 *
 * `userAgentData.brands` carries the major version and nothing else, which is exactly
 * the resolution a report needs: "Chrome 141" narrows a bug, "141.0.7390.55" narrows
 * the reader. The full string is available through `getHighEntropyValues` and is
 * deliberately not asked for — an identifier is what it would become.
 */
function platformLine() {
  const data = navigator.userAgentData;
  if (data?.brands?.length) {
    const real = data.brands.filter(b => !/not.a.brand/i.test(b.brand ?? ''));
    const brand = real.find(b => !/^chromium$/i.test(b.brand)) ?? real[0];
    const name = brand ? `${brand.brand} ${brand.version}` : 'unknown browser';
    return `${name} · ${data.platform || 'unknown platform'}`;
  }

  // Older engines, and anything that hides the hints. One match and no more: a report
  // that says "unknown" is more use than one that says something wrong.
  const ua = navigator.userAgent ?? '';
  const browser = ua.match(/(Edg|OPR|Chrome|Firefox|Safari)\/(\d+)/);
  const os = /Windows/.test(ua) ? 'Windows'
    : /Mac OS X/.test(ua) ? 'macOS'
    : /Linux/.test(ua) ? 'Linux' : 'unknown platform';
  return `${browser ? `${browser[1]} ${browser[2]}` : 'unknown browser'} · ${os}`;
}

const two = n => String(n).padStart(2, '0');
const hhmm = d => `${two(d.getHours())}:${two(d.getMinutes())}`;
const stamp = d => `${d.getFullYear()}-${two(d.getMonth() + 1)}-${two(d.getDate())} ${hhmm(d)}`;

/**
 * A time in the report.
 *
 * `14:12` for today, `08-26 14:12` for anything older. The specification asked for the
 * first, and the second is the same answer to the question it was asked: a bare `14:12`
 * against an event from last week says the wrong thing confidently, and a support
 * report is read by someone who was not there.
 */
function when(t, now = new Date()) {
  const d = new Date(t);
  const sameDay = d.toDateString() === now.toDateString();
  return sameDay ? hhmm(d) : `${two(d.getMonth() + 1)}-${two(d.getDate())} ${hhmm(d)}`;
}

const ago = (t, now = Date.now()) => {
  const min = Math.round((now - t) / 60000);
  if (min < 1) return 'just now';
  if (min < 60) return `${min} min ago`;
  const h = Math.round(min / 60);
  return h < 24 ? `${h} h ago` : `${Math.round(h / 24)} days ago`;
};

/** `Enabled:` and the rest line up in a column, so the eye can run down the values. */
const field = name => `  ${(name + ':').padEnd(14)}`;

/**
 * The report itself.
 *
 * Plain text, and shaped to be skimmed: sections with blank lines between them, one
 * fact per line, everything left-aligned in two columns. That is a privacy requirement
 * as much as a legibility one — the person is asked to read this before they send it,
 * and nobody reads a wall.
 */
function buildReport(info, now = new Date()) {
  const lines = [];

  lines.push(`Viblyy ${info.version ?? '?'}`);
  lines.push(platformLine());
  lines.push(`Generated: ${stamp(now)}`);
  lines.push('');

  const music = (info.music ?? []).length
    ? info.music
      .map(m => `${m.label}${m.host ? ` (${m.host})` : ''} — ${m.controllable ? 'controllable' : 'not controllable'}`)
      .join(', ')
    : 'none';

  const ai = info.aiTabs ?? [];
  const last = info.ducks?.lastAt
    ? `${when(info.ducks.lastAt, now)} (${ago(info.ducks.lastAt, now.getTime())})`
    : 'never';

  lines.push('State');
  lines.push(`${field('Enabled')}${info.enabled ? 'yes' : 'no'}`);
  lines.push(`${field('Music tab')}${music}`);
  lines.push(`${field('AI tabs')}${ai.length}${ai.length ? ` — ${ai.join(', ')}` : ''}`);
  lines.push(`${field('Last duck')}${last}`);
  lines.push(`${field('Ducks')}${info.ducks?.today ?? 0} today / ${info.ducks?.total ?? 0} total`);

  /*
    The mode, and how much each has actually been used. Cumulative and not reset when
    the mode changes: "1 as it arrives / 40 when done" from someone now sitting in the
    first is a different report from "40 / 1", and only the running totals tell them
    apart. The counts are absent on an installation that ducked before the setting
    existed, which reads correctly as two zeroes rather than as an error.
  */
  const by = info.ducks?.byMode ?? {};
  const quiet = info.duckAt === 'on-response-start' ? 'as the answer arrives' : 'when the answer is done';
  lines.push(`${field('Quiet at')}${quiet}`);
  lines.push(`${field('By mode')}${by['on-response-start'] ?? 0} as it arrives / ${by['on-response-end'] ?? 0} when done`);

  /*
    The only place the registry is visible at all, now that the page says nothing about
    it. Three numbers, and the gaps between them are what carry: bundled below active
    means a fetched file is in use; bundled equal to active means none has ever been
    applied, which is the ordinary state and not a fault; and a check that is days old
    says the twelve-hourly alarm has stopped happening — the one registry failure worth
    anyone's attention, and one that nothing else on this machine would reveal.
  */
  const reg = info.registry ?? {};
  const check = reg.lastCheckedAt ? `${stamp(new Date(reg.lastCheckedAt))}` : 'never';
  lines.push(`${field('Registry')}bundled v${reg.bundled ?? '?'} · active v${reg.active ?? '?'} · last check ${check}`);
  lines.push('');

  /*
    The column is measured, not guessed. A fixed twenty characters looked right until
    `copilot.microsoft.com` turned up at twenty-one and pushed its own row out of line —
    and a report that has to be read carefully is a report that gets skimmed instead.
  */
  const detection = info.detection ?? [];
  const hostWidth = Math.max(0, ...detection.map(d => d.host.length)) + 2;

  lines.push('Detection (last observed, not capability)');
  for (const d of detection) {
    lines.push(`  ${d.host.padEnd(hostWidth)}${d.lastSeen ? `last seen ${when(d.lastSeen, now)}` : 'never seen'}`);
  }
  lines.push('');

  lines.push('Permissions granted');
  lines.push(`  ${(info.granted ?? []).join(', ') || 'none'}`);
  lines.push('');

  // "last 20" is the window, not a count: it says the log is capped, which is the one
  // thing the reader has to know before concluding that nothing else happened.
  const events = info.events ?? [];
  const codeWidth = Math.max(0, ...events.map(e => String(e.code).length)) + 2;

  lines.push('Recent events (last 20)');
  if (!events.length) lines.push('  nothing recorded yet');
  for (const e of events) {
    lines.push(`  ${when(e.t, now)}  ${String(e.code).padEnd(codeWidth)}${e.detail ?? ''}`.trimEnd());
  }

  return lines.join('\n');
}

/**
 * The label says what happened, and says it where the finger already is.
 *
 * Two seconds, then back. A confirmation that stays is a button that has stopped
 * offering to be pressed again, and the second press is the common one: the first
 * copy goes missing in the mail client.
 */
let copyTimer = null;

function flashLabel(button, text, ms = 2000) {
  if (copyTimer) clearTimeout(copyTimer);
  const original = button.dataset.label ?? button.textContent;
  button.dataset.label = original;
  button.textContent = text;
  copyTimer = setTimeout(() => {
    button.textContent = button.dataset.label ?? original;
    copyTimer = null;
  }, ms);
}

document.getElementById('copy-diag').addEventListener('click', async ev => {
  const button = ev.currentTarget;
  try {
    const info = await control('support-info');
    const text = buildReport(info);
    await navigator.clipboard.writeText(text);
    flashLabel(button, 'Copied ✓');
  } catch (e) {
    // The clipboard can refuse — an unfocused document, a policy. Saying so is the
    // whole of the recovery: the button is still there, and pressing it again after
    // clicking the page is what works.
    console.error('[Vibly] could not copy the report', e);
    flashLabel(button, "Couldn't copy");
  }
});

/**
 * The mail is addressed and titled from here rather than in the markup, because the
 * version belongs in the subject line and only the manifest knows it. The href in
 * options.html is the same address without a subject, so the link still works if this
 * never runs.
 */
function renderContact() {
  const version = chrome.runtime.getManifest().version;
  const link = document.getElementById('contact');
  link.href = `mailto:support@viblyy.com?subject=${encodeURIComponent(`Viblyy – ${version}`)}`;
  // And at the foot of the names, as the app's Settings has it.
  document.getElementById('version').textContent = `Viblyy ${version}`;
}

/**
 * One state is worth saying out loud rather than leaving in the blob: without the
 * webRequest permission Viblyy cannot see an answer arrive at all, so nothing works and
 * nothing on the page would otherwise say why. It used to be a row in the diagnostics
 * list, which opened the Advanced drawer by itself; it is now a line above the button
 * that offers to explain it — visible, in words, with the fix in the sentence.
 */
async function renderSupportWarning() {
  const el = document.getElementById('support-warning');
  let status;
  try { status = await control('status'); } catch { status = null; }

  const broken = status?.detection?.hasWebRequest === false;
  el.hidden = !broken;
  el.textContent = broken
    ? 'AI detection is off: the webRequest permission is missing. Reload Viblyy at chrome://extensions.'
    : '';
}

// ------------------------------------------------------------ appearance

/**
 * The stamp is applied immediately, not at the next page load: someone switching
 * mode wants to see the switch. `theme-init.js` does the same at startup, and the
 * popup re-reads the value the next time it opens.
 *
 * Two modes, and dark unless Light was chosen — as in Viblyy Desktop since 2026-09-26.
 * A stored 'system' from before that day reads as dark, the default it now is.
 */
const THEME_HELP = {
  dark: 'Dark, the default. This page and the popup',
  light: 'Light pages and cards. This page and the popup',
};

function applyTheme(stored) {
  const theme = stored === 'light' ? 'light' : 'dark';
  document.documentElement.dataset.theme = theme;

  for (const button of document.querySelectorAll('#theme button')) {
    button.setAttribute('aria-pressed', String(button.dataset.value === theme));
  }
  document.getElementById('theme-help').textContent = THEME_HELP[theme];
  document.getElementById('sum-general').textContent = theme === 'light' ? 'Light theme' : 'Dark theme';
}

async function renderTheme() {
  try {
    const s = await control('status');
    applyTheme(s?.settings?.theme ?? 'dark');
  } catch {
    applyTheme('dark');
  }
}

document.getElementById('theme').addEventListener('click', async ev => {
  const theme = ev.target.closest('button')?.dataset.value;
  if (!theme) return;
  applyTheme(theme);
  await control('settings', { patch: { theme } }).catch(() => {});
});

// ------------------------------------------------------------ the three pages

/*
  Music, Connections and General, named down the left as in Viblyy Desktop's Settings
  (options.html). One is open at a time; the other two report through the line under
  their names, which the sections below write as they learn it.
*/
const PANES = ['music', 'connections', 'general'];

function showPane(name) {
  for (const pane of PANES) {
    document.getElementById(`pane-${pane}`).hidden = pane !== name;
    document.getElementById(`rail-${pane}`).setAttribute('aria-current', String(pane === name));
  }
}

for (const pane of PANES) {
  document.getElementById(`rail-${pane}`).addEventListener('click', () => showPane(pane));
}

// ------------------------------------------------------------ music

/**
 * The line under each name: what the choice that is on does, or — for when the music
 * goes down — who each one is for, which is the part the reader cannot work out from
 * "As it arrives" alone. The popup's rows carry no such line since 2026-10-10, so this
 * page is where they are read.
 */
const MODE_HELP = {
  duck: 'Keeps the music playing, quietly',
  pause: 'Pauses the music, and plays it again when you send',
};

const DUCKAT_HELP = {
  'on-response-start': 'Best if you read while the answer is being written.',
  'on-response-end': "The drop tells you the answer is ready — useful if you step away from the screen.",
};

const VOLUME_HELP = 'How loud the music stays while you read the answer';
// Someone dragging all the way down to get silence ends up at 1 % and wonders why.
const VOLUME_FLOOR_HELP = 'The lowest level is 1%. For silence, choose Pause.';

/*
  Viblyy Desktop's choices while the two are linked (desktop.js, `desktopSettings`): shown,
  and not changeable here, as in the popup. The help line says where they are set instead
  of what each does — the reader cannot act on the second. The worker refuses the change
  too (index.js, `APP_OWNED`), so this is the picture of a rule and not the rule itself.
*/
const OWNED_HELP = 'Set in Viblyy Desktop while it is linked.';
let duckAtOwnedByApp = false;

/** What the page shows, kept so the picture and the rail's line can be drawn from one place. */
const music = { mode: 'duck', level: 15, duckAt: 'on-response-end' };

function paintSegment(id, value, disabled) {
  for (const button of document.querySelectorAll(`#${id} button`)) {
    button.setAttribute('aria-pressed', String(button.dataset.value === value));
    button.disabled = disabled;
  }
}

function paintMode(value) {
  music.mode = value;
  paintSegment('mode', value, duckAtOwnedByApp);
  document.getElementById('mode-help').textContent = duckAtOwnedByApp ? OWNED_HELP : MODE_HELP[value] ?? '';
  // The duck level is meaningless in pause mode.
  document.getElementById('volume-tile').hidden = value === 'pause';
  paintMusic();
}

function paintDuckAt(value) {
  music.duckAt = value;
  paintSegment('duckAt', value, duckAtOwnedByApp);
  document.getElementById('duckat-help').textContent = duckAtOwnedByApp
    ? OWNED_HELP
    : DUCKAT_HELP[value] ?? '';
  paintMusic();
}

/** The number, the filled part of the slider and the line under the name, from one value. */
function paintLevel(value) {
  music.level = value;
  const slider = document.getElementById('duckVolume');
  slider.value = String(value);
  slider.disabled = duckAtOwnedByApp;
  slider.setAttribute('aria-valuetext', `${value} percent of the volume`);
  slider.style.setProperty('--pct', `${(value / Number(slider.max)) * 100}%`);
  document.getElementById('duckVolumeOut').textContent = `${value} %`;
  document.getElementById('volume-help').textContent = duckAtOwnedByApp
    ? OWNED_HELP
    : value <= Number(slider.min) ? VOLUME_FLOOR_HELP : VOLUME_HELP;
  paintMusic();
}

/** The rail's line for Music, in the app's form: "15 % · When it's done". */
function paintMusic() {
  const what = music.mode === 'pause' ? 'Pause' : `${music.level} %`;
  const when = music.duckAt === 'on-response-start' ? 'As it arrives' : "When it's done";
  document.getElementById('sum-music').textContent = `${what} · ${when}`;
  paintHow();
}

/*
  THE PICTURE OVER THE TILES, the app's HowView: one answer along a line of time — you
  send, the answer arrives, the answer is done, you send again — and the music's level
  through it. The level stands at the top until the moment that is chosen, then at the
  chosen level, or stops under a pause sign, and comes back at the next send.

  Built as elements and not as markup in a string: nothing on this page is written with
  innerHTML. The words in it are few and are the tiles' own, so the picture is read from
  the tiles and not the other way round.
*/
function svgEl(tag, attrs, text) {
  const el = document.createElementNS(SVG, tag);
  for (const [name, value] of Object.entries(attrs)) el.setAttribute(name, String(value));
  if (text != null) el.textContent = text;
  return el;
}

function paintHow() {
  const top = 46, floor = 128, left = 32, right = 728, base = 158;
  const at = { send: left + 40, arrives: left + 250, done: left + 470, next: right - 40 };
  const drop = music.duckAt === 'on-response-start' ? at.arrives : at.done;
  const paused = music.mode === 'pause';
  // 100 % is the top line and nothing the floor; the lowest level still clears it.
  const low = top + (floor - top) * (1 - music.level / 100) * 0.92;

  const parts = [
    svgEl('rect', { class: 'answer', x: at.arrives, y: top - 14, width: at.done - at.arrives, height: floor - top + 20 }),
  ];
  for (const [x, label, on] of [
    [at.send, 'You send', false],
    [at.arrives, 'The answer arrives', drop === at.arrives],
    [at.done, 'The answer is done', drop === at.done],
    [at.next, 'You send', false],
  ]) {
    parts.push(
      svgEl('line', { class: 'tick', x1: x, y1: top - 14, x2: x, y2: floor + 6 }),
      svgEl('text', { class: on ? 'on' : '', x, y: base, 'text-anchor': 'middle' }, label),
    );
  }

  if (paused) {
    const mid = (top + floor) / 2;
    parts.push(
      svgEl('path', { class: 'line', d: `M${left} ${top}H${drop} M${at.next} ${top}H${right}` }),
      svgEl('path', { class: 'sign', d: `M${drop + 26} ${mid - 12}v24 M${drop + 38} ${mid - 12}v24` }),
      svgEl('text', { class: 'on', x: drop + 52, y: mid + 4 }, 'Paused'),
    );
  } else {
    parts.push(
      svgEl('path', {
        class: 'line',
        d: `M${left} ${top}H${drop - 6}C${drop + 10} ${top} ${drop + 4} ${low} ${drop + 22} ${low}`
          + `H${at.next - 6}C${at.next + 10} ${low} ${at.next + 4} ${top} ${at.next + 22} ${top}H${right}`,
      }),
      svgEl('text', { class: 'on', x: drop + 30, y: low + 18 }, `${music.level} %`),
    );
  }
  document.getElementById('how').replaceChildren(...parts);
}

async function renderMusic() {
  try {
    const s = await control('status');
    duckAtOwnedByApp = !!s?.desktop?.owns;
    paintMode(s?.settings?.mode === 'pause' ? 'pause' : 'duck');
    paintDuckAt(s?.settings?.duckAt ?? 'on-response-end');
    paintLevel(Math.round((s?.settings?.duckVolume ?? 0.15) * 100));
  } catch {
    // The same floors the worker uses. A page that cannot reach the worker must not
    // show the other mode as chosen — that would be a wrong answer, not a missing one.
    paintMode('duck');
    paintDuckAt('on-response-end');
    paintLevel(15);
  }
}

// The app's state lives in `storage.session` (desktop.js); linking, unlinking or a change
// in the app's Settings redraws the tiles while the page is open.
chrome.storage?.onChanged?.addListener((changes, area) => {
  if (area === 'session' && ('vibly/desktop-state' in changes || 'vibly/desktop-status' in changes)) {
    renderMusic().catch(() => {});
  }
});

document.getElementById('mode').addEventListener('click', async ev => {
  const mode = ev.target.closest('button')?.dataset.value;
  if (!mode || duckAtOwnedByApp) return;
  paintMode(mode);
  await control('settings', { patch: { mode } }).catch(() => {});
});

document.getElementById('duckAt').addEventListener('click', async ev => {
  const duckAt = ev.target.closest('button')?.dataset.value;
  if (!duckAt || duckAtOwnedByApp) return;
  paintDuckAt(duckAt);
  await control('settings', { patch: { duckAt } }).catch(() => {});
});

// Painted while it is dragged and saved when it is let go. Not heard here as it is in the
// popup: that takes the popup's preview and its release (popup.js), and this page may be
// open with no music playing at all.
document.getElementById('duckVolume').addEventListener('input', ev => {
  paintLevel(Number(ev.target.value));
});

document.getElementById('duckVolume').addEventListener('change', async ev => {
  if (duckAtOwnedByApp) return;
  await control('settings', { patch: { duckVolume: Number(ev.target.value) / 100 } }).catch(() => {});
});

// ------------------------------------------------------------ resume behaviour

/**
 * `resumeMode` controls exactly one thing: whether Viblyy may override a pause the
 * user made themselves. The music starts in both modes — `restore()` fires when the
 * AI begins answering either way — but in `respect-manual` the tap only touches
 * elements it turned down or paused itself. Hence the label says "resume", not "start
 * the music": what the setting governs is a pause that already exists.
 *
 * Both lines name the state they describe. Without the prefix the sentence under an
 * unlabelled switch reads as what will happen if you press it, which is the opposite
 * of what it means.
 */
const RESUME_HELP = {
  'respect-manual': 'Off: if you pause the music yourself, Viblyy leaves it alone.',
  'always': 'On: Viblyy starts the music again even if you paused it yourself.',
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

// ------------------------------------------------------------ Viblyy Desktop

/**
 * Whether the extension and Viblyy Desktop are linked, both ways: Spotify and other apps
 * move with the tabs, and the tabs move with Claude Desktop and Claude Code. Each line names the state it describes, like the resume switch above; the
 * three "on, but" lines are the ways the app can be missing, and each says what to do.
 */
const DESKTOP_HELP = {
  off: 'Off: only music in your browser tabs moves, and only for AI in the browser. With Viblyy Desktop, Spotify and other apps move too, and your tabs move with Claude Desktop and Claude Code.',
  ok: 'On: music in your other apps moves with your browser tabs, and music in your tabs moves with Claude Desktop and Claude Code.',
  'not-installed': 'On, but Chrome can’t find Viblyy Desktop yet.',
  'not-running': 'On, but Viblyy Desktop isn’t running.',
  failed: 'On, but Viblyy Desktop didn’t answer.',
  'needs-reload': 'On. Viblyy restarts once to connect, and this page opens again.',
};

/**
 * What to do, in order, for each way the link can be missing, in the words of the system the
 * app runs on. "Not found" is the one that needs the most: the browser finds the app only
 * through what the app writes when it starts (a registry key on Windows, a file per browser on
 * the Mac). On Windows an app started from inside another one (Claude Desktop, asked by
 * Claude Code) writes it where Chrome does not look; the app gets out by itself since
 * 2026-09-25, but an older copy does not, and nothing on this page could tell the two apart.
 */
const DESKTOP_STEPS = {
  win: {
    'not-installed': [
      'Install Viblyy Desktop from the Microsoft Store, if it isn’t installed.',
      'Start it from the Start menu, or by double-clicking viblyy.exe — not through another app such as Claude.',
      'Click Check again.',
    ],
    'not-running': [
      'Start Viblyy Desktop from the Start menu.',
      'It connects by itself within a minute, or click Check again.',
    ],
    failed: [
      'Quit Viblyy Desktop from its icon by the clock, and start it again from the Start menu.',
      'Click Check again.',
    ],
  },
  mac: {
    'not-installed': [
      'Install Viblyy Desktop from viblyy.com/mac, if it isn’t installed.',
      'Open Viblyy from Applications. It tells your browser where it is when it starts.',
      'Click Check again.',
    ],
    'not-running': [
      'Open Viblyy from Applications.',
      'It connects by itself within a minute, or click Check again.',
    ],
    failed: [
      'Quit Viblyy from its icon in the menu bar, and open it again from Applications.',
      'Click Check again.',
    ],
  },
};

/** The systems Viblyy Desktop runs on, as `chrome.runtime.getPlatformInfo` names them. */
const DESKTOP_SYSTEMS = Object.keys(DESKTOP_STEPS);

/**
 * The worker cannot use a permission granted after it started (desktop.js, `needs-reload`),
 * so the switch turned on is followed by one reload of the extension. This page closes
 * with it; the worker opens it again (`reopenSettingsAfterReload`). Once a minute at most,
 * so a Chrome that behaves otherwise than measured cannot loop.
 */
const DESKTOP_RELOAD_KEY = 'vibly/desktop-reload';

async function reloadForDesktop() {
  const { [DESKTOP_RELOAD_KEY]: last } = await chrome.storage.local.get(DESKTOP_RELOAD_KEY);
  if (last && Date.now() - last < 60_000) return false;
  await chrome.storage.local.set({ [DESKTOP_RELOAD_KEY]: Date.now() });
  chrome.runtime.reload();
  return true;
}

async function renderDesktop() {
  const row = document.getElementById('desktop-row');
  const box = document.getElementById('desktopLink');
  const help = document.getElementById('desktop-help');
  try {
    const { os } = await chrome.runtime.getPlatformInfo();
    if (!DESKTOP_SYSTEMS.includes(os)) return;
    row.hidden = false;
    const s = await control('desktop-status');
    box.checked = !!s?.allowed;
    let error = !s?.allowed || s.ok ? null : (DESKTOP_HELP[s.error] ? s.error : 'failed');
    if (error === 'needs-reload' && !(await reloadForDesktop())) error = 'failed';
    help.textContent = !s?.allowed ? DESKTOP_HELP.off : s.ok ? DESKTOP_HELP.ok : DESKTOP_HELP[error];
    // The same in two words on the tile's corner, as the app's Connections tiles say it.
    const state = document.getElementById('desktop-state');
    state.textContent = !s?.allowed ? 'Not linked' : s.ok ? 'Linked' : 'Not connected';
    state.className = !s?.allowed ? 'state' : s.ok ? 'state ok' : 'state warn';
    showDesktopSteps(DESKTOP_STEPS[os][error] ?? null);
    // The Windows app comes from the Microsoft Store; the Mac one from viblyy.com/mac, in its steps.
    document.getElementById('desktop-store').hidden = !(os === 'win' && error === 'not-installed');
  } catch {
    help.textContent = 'Could not read the setting.';
    showDesktopSteps(null);
  }
}

/**
 * The popup's "Link with Viblyy Desktop" opens this page as options.html#desktop: the page
 * opens on Connections, the tile is brought into view and ringed for two seconds, and the
 * switch takes the focus, so Space turns it on. Only once the tile is showing — it stays
 * hidden where there is no Viblyy Desktop.
 */
function spotlightDesktop() {
  const row = document.getElementById('desktop-row');
  if (row.hidden || location.hash !== '#desktop') return;
  showPane('connections');
  row.scrollIntoView({ block: 'center' });
  document.getElementById('desktopLink').focus({ preventScroll: true });
  row.classList.add('spotlight');
  setTimeout(() => row.classList.remove('spotlight'), 2000);
}

/** The switch found: the popup's suggestion has done its job (popup.js, `renderInvite`). */
const INVITE_HIDDEN_KEY = 'vibly/desktop-invite-hidden';

function showDesktopSteps(steps) {
  const list = document.getElementById('desktop-steps');
  list.replaceChildren(...(steps ?? []).map(text => {
    const li = document.createElement('li');
    li.textContent = text;
    return li;
  }));
  list.hidden = !steps;
  document.getElementById('desktop-actions').hidden = !steps;
}

// Asks the app again now, rather than on the next reload or the minute's alarm.
document.getElementById('desktop-check').addEventListener('click', async ev => {
  const button = ev.currentTarget;
  button.disabled = true;
  button.textContent = 'Checking…';
  try {
    await renderDesktop();
  } finally {
    button.disabled = false;
    button.textContent = 'Check again';
  }
});

document.getElementById('desktopLink').addEventListener('change', async ev => {
  const permissions = { permissions: ['nativeMessaging'] };
  try {
    if (ev.target.checked) {
      // Asked for inside the click, which Chrome requires of a permission request.
      if (!(await chrome.permissions.request(permissions))) ev.target.checked = false;
      else await chrome.storage.local.set({ [INVITE_HIDDEN_KEY]: true });
    } else {
      await chrome.permissions.remove(permissions);
    }
  } catch {
    ev.target.checked = false;
  }
  renderDesktop();
});

render();

renderMusic();
renderDesktop().then(spotlightDesktop).catch(() => { /* rule 4: the ring is never worth an exception */ });
renderResume();
renderTheme();
renderContact();
renderSupportWarning();
