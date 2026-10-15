#!/usr/bin/env node
/**
 * Viblyy — takes the Chrome Web Store screenshots that show the product.
 *
 * Three of the five in store/screenshots/ show the extension itself: the popup twice
 * (01, 04) and the settings page (05). They were drawn by hand once, as pictures of an
 * interface, and then the interface was redrawn twice and the pictures stayed: on
 * 2026-10-10 they still showed chips naming Spotify and Claude, which the card had not
 * carried since 2026-09-16, and a row called "Quiet the music". A listing image that
 * shows a product nobody can install is a metadata problem, not a matter of taste.
 *
 * So these are no longer drawn. Each is a headline over the extension's real page —
 * popup.html or options.html with its real theme.css and its real script — run in a
 * frame with a stubbed `chrome` that answers `status` the way the worker does. What is in
 * the picture is what the page draws for that answer, and redrawing the interface redraws
 * the pictures: run this again.
 *
 * WHAT THEY ARE NOT. They are not captures of Chrome with the extension loaded: there is
 * no toolbar and no real tab behind the popup, and the music and the answer are a
 * payload, not a measurement. The outline of a tab behind the popup is scenery. The
 * headlines are the listing's own and each has to stay true of the page under it.
 *
 * 02 and 03 are illustrations with no interface in them. They are not made here and this
 * leaves them alone.
 *
 * A HEADLESS BROWSER TAKES THE PICTURE. build-icons.mjs notes that headless Chromium
 * drew nothing in the environment it was written in; headless Edge on the Windows machine
 * these are taken on does (seen 2026-10-10), at exactly 1280 x 800, which is the size the
 * store asks for. It runs on a profile of its own in the temp folder, so a browser that
 * is open is not touched. The program that is started hands the work to another and
 * exits at once with nothing written yet, so the picture is waited for, not the program.
 *
 * The pictures are not byte-stable — the bars on the cover are caught mid-move, and the
 * text is drawn by whatever Segoe UI the machine has — so nothing compares them. They are
 * looked at, which is what a screenshot is for.
 *
 *   node tools/store-screenshots.mjs            all three, into store/screenshots/
 *   VIBLYY_BROWSER=/path/to/chrome node tools/store-screenshots.mjs
 */

import { spawnSync } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = (p) => fileURLToPath(new URL(p, import.meta.url));
const UI = here('../extension/src/ui/');
const OUT = here('../store/screenshots/');
const read = (f) => readFileSync(join(UI, f), 'utf8').replace(/\r\n/g, '\n');
const manifest = JSON.parse(readFileSync(here('../extension/manifest.json'), 'utf8'));
const mark = readFileSync(here('./vibly.svg'), 'utf8').match(/<svg[\s\S]*<\/svg>/)[0];

// ============================================ the page, with a worker that is a payload

// Runs inside the frame, before the page's own scripts: `chrome`, as much of it as the
// two pages ask for. Nothing is granted, linked or stored that the payload does not say.
function chromeStub() {
  const S = window.__S;
  const status = S.status;
  const now = Date.now();
  status.session.dips = (S.dips ?? []).map(([a, b]) => ({ start: now + a * 1000, end: b == null ? null : now + b * 1000 }));
  const local = { 'vibly/settings': { theme: status.settings.theme } };
  window.chrome = {
    runtime: {
      lastError: null,
      sendMessage: async (msg) => {
        switch (msg.cmd) {
          case 'status': return status;
          case 'ai-tabs': return status.aiTabs;
          case 'settings': Object.assign(status.settings, msg.patch ?? {}); return status.settings;
          case 'desktop-status': return { allowed: false };
          default: return {};
        }
      },
      getManifest: () => ({ version: S.version, host_permissions: S.origins }),
      getPlatformInfo: async () => ({ os: 'win' }),
      getURL: (p) => p,
      openOptionsPage() {},
    },
    // `contains` says yes so the popup's invitation to link stays out of the picture.
    permissions: { contains: async () => true, getAll: async () => ({ origins: S.origins }), request: async () => true, remove: async () => true },
    storage: {
      local: {
        get: (k, cb) => { const o = typeof k === 'string' && local[k] ? { [k]: local[k] } : {}; if (cb) { cb(o); return undefined; } return Promise.resolve(o); },
        set: async () => {},
      },
      session: { get: async () => ({}), set: async () => {} },
      onChanged: { addListener() {} },
    },
    tabs: { create: async () => ({}), update: async () => ({}) },
    windows: { update: async () => ({}) },
  };
}

/** One of the extension's pages as a frame's `srcdoc`: its three files made one. */
function page(name, scenario) {
  let html = read(`${name}.html`);
  const S = { version: manifest.version, origins: manifest.host_permissions, ...scenario };
  const swap = (from, to) => {
    if (!html.includes(from)) throw new Error(`${name}.html no longer has ${from} — this tool swaps it for the file it names`);
    html = html.replace(from, () => to);
  };
  swap('<script src="theme-init.js"></script>',
    `<script>window.__S = ${JSON.stringify(S).split('<').join('\\u003c')};(${chromeStub.toString()})();</script><script>${read('theme-init.js')}</script>`);
  swap('<link rel="stylesheet" href="theme.css">', `<style>${read('theme.css')}</style>`);
  swap(`<script src="${name}.js" type="module"></script>`, `<script type="module">${read(`${name}.js`)}</script>`);
  return html.replace(/&/g, '&amp;').replace(/"/g, '&quot;');
}

/** What the worker's `status()` answers, with the defaults a new installation has. */
const status = (over = {}) => ({
  settings: { enabled: true, mode: 'duck', duckVolume: 0.15, duckAt: 'on-response-end', resumeMode: 'respect-manual', theme: 'dark', ...(over.settings ?? {}) },
  session: { duckedTabs: [], pausedTabs: [], duckedBy: null, ...(over.session ?? {}) },
  audibleTabs: [{ id: 33, origin: 'https://open.spotify.com', active: false }],
  blockedTabs: [],
  activeSite: null,
  detection: {
    tabs: over.turn ?? {},
    providers: [{ id: 'claude' }, { id: 'chatgpt' }, { id: 'gemini' }, { id: 'perplexity' }, { id: 'copilot' }],
    hasWebRequest: true,
  },
  aiTabs: { tabs: [{ id: 11, label: 'Claude', title: 'Chord practice - Claude' }], controllingTabId: 11, pinnedTabId: null },
  desktop: { linked: false, owns: false, state: null },
});

// Four answers in the last fifteen minutes, in seconds before now: the curve's dips.
const DIPS = [[-780, -735], [-560, -500], [-320, -290], [-150, -95]];

// ============================================ the two layouts

const BASE = `
  html, body { margin: 0; width: 1280px; height: 800px; overflow: hidden; background: #0b0f17; color: #eaeef6;
    font-family: "Segoe UI Variable Display", "Segoe UI", system-ui, sans-serif; }
  h1 { margin: 0; font-size: 60px; line-height: 1.1; font-weight: 600; letter-spacing: -.01em; }
  .brand { position: absolute; right: 80px; top: 66px; display: flex; align-items: center; gap: 14px; font-size: 24px; font-weight: 600; }
  .brand svg { width: 38px; height: 38px; }
  .shell { position: absolute; border: 1px solid #33405b; border-radius: 16px; overflow: hidden; background: #0b0f17; box-shadow: 0 30px 80px rgba(0, 0, 0, .55); }
  iframe { display: block; border: 0; }
`;

// The frame is as tall as its page once the page has drawn; with `data-crop` it shows
// that element and 24 px round it, which is how the settings page loses its own heading
// to the picture's.
const FIT = `<script>
  const f = document.getElementById('f');
  f.addEventListener('load', () => setTimeout(() => {
    const d = f.contentDocument;
    const crop = f.dataset.crop ? d.querySelector(f.dataset.crop).getBoundingClientRect() : null;
    if (crop) {
      f.style.marginTop = (24 - crop.top) + 'px';
      f.style.height = (crop.bottom + 24) + 'px';
      f.parentElement.style.height = (crop.height + 48) + 'px';
    } else {
      f.style.height = d.body.scrollHeight + 'px';
    }
  }, 700));
</script>`;

/** The popup beside a headline, over the outline of the tab it was opened on. */
const beside = (headline, scenario) => `<!doctype html><meta charset="utf-8"><style>${BASE}
  h1 { position: absolute; left: 80px; top: 50%; transform: translateY(-50%); width: 480px; }
  .tab { position: absolute; left: 560px; top: 112px; width: 900px; height: 800px; border: 1px solid #232d42; border-radius: 16px; background: #0e131d; }
  .tab .strip { height: 56px; background: #141b2b; border-radius: 16px 16px 0 0; }
  .tab .name { position: absolute; left: 18px; top: 12px; height: 44px; padding: 0 22px; border-radius: 10px 10px 0 0; background: #0e131d; display: flex; align-items: center; gap: 10px; font-size: 17px; font-weight: 600; }
  .tab .name i { width: 16px; height: 16px; border-radius: 4px; background: #d97757; }
  .tab .bar { margin: 10px 18px; height: 40px; border-radius: 20px; background: #141b2b; display: flex; align-items: center; padding: 0 20px; color: #8590a6; font-size: 16px; }
  .tab .rule { border-top: 1px solid #232d42; margin-top: 14px; }
  .tab .ln { height: 14px; border-radius: 7px; background: #1b2436; margin: 0 0 16px 44px; }
  .shell { right: 72px; top: 50%; transform: translateY(-50%); }
</style><body>
  <div class="tab"><div class="strip"></div><div class="name"><i></i>Claude</div><div class="bar">claude.ai</div><div class="rule"></div>
    <div style="padding-top:36px"><div class="ln" style="width:300px"></div><div class="ln" style="width:240px"></div><div class="ln" style="width:320px"></div><div class="ln" style="width:200px"></div></div></div>
  <h1>${headline}</h1>
  <div class="shell"><iframe id="f" width="360" style="zoom:1.3" srcdoc="${page('popup', scenario)}"></iframe></div>
${FIT}`;

/** A headline over the settings page, cropped to its three pages. */
const over = (headline, scenario) => `<!doctype html><meta charset="utf-8"><style>${BASE}
  h1 { position: absolute; left: 80px; top: 72px; width: 840px; }
  .shell { left: 80px; top: 262px; width: 1120px; }
</style><body>
  <div class="brand">${mark}Viblyy</div>
  <h1>${headline}</h1>
  <div class="shell"><iframe id="f" width="1120" data-crop=".sgrid" srcdoc="${page('options', scenario)}"></iframe></div>
${FIT}`;

// ============================================ the three

// The file names are the listing's upload order and are kept: 02 and 03 sit between them.
const SHOTS = {
  // Music up while the answer is being worked on: the card green, the level 100 %.
  '01-knows-listening': beside("Knows what you're listening to and what you're waiting for.",
    { status: status({ turn: { 11: { pending: ['network'], responded: false } } }), dips: DIPS }),
  // The answer is there and the music is down to the default level.
  '04-volume-knob': beside('The volume knob you stopped touching.',
    { status: status({ session: { duckedTabs: [33], duckedBy: 'claude' } }), dips: [...DIPS, [-8, null]] }),
  // Settings, on Music: the picture of one answer and the choice the headline names.
  '05-quiet-timing': over("Quiet as it arrives, or when it's done.", { status: status() }),
};

// ============================================ the picture

const BROWSERS = [
  process.env.VIBLYY_BROWSER,
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
  'C:/Program Files/Microsoft/Edge/Application/msedge.exe',
  'C:/Program Files/Google/Chrome/Application/chrome.exe',
  'C:/Program Files (x86)/Google/Chrome/Application/chrome.exe',
  '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
  '/usr/bin/google-chrome',
  '/usr/bin/chromium',
].filter(Boolean);

const browser = BROWSERS.find((path) => existsSync(path));
if (!browser) {
  console.error('FAIL: found no Chrome or Edge to take the pictures with — set VIBLYY_BROWSER to one');
  process.exit(1);
}

const work = mkdtempSync(join(tmpdir(), 'viblyy-shots-'));
const problems = [];

for (const [name, html] of Object.entries(SHOTS)) {
  const source = join(work, `${name}.html`);
  const png = join(work, `${name}.png`);
  writeFileSync(source, html);

  spawnSync(browser, [
    '--headless=new', '--disable-gpu', '--hide-scrollbars', '--no-first-run',
    `--user-data-dir=${join(work, 'profile')}`,
    '--window-size=1280,800', '--force-device-scale-factor=1',
    // The pages draw on timers; this is how long the browser lets them run before it looks.
    '--virtual-time-budget=6000',
    `--screenshot=${png}`,
    pathToFileURL(source).href,
  ], { timeout: 45_000, stdio: 'ignore' });

  // Whether a run worked is read off the file. It is there when it has stopped growing:
  // two looks half a second apart that find the same size, within forty seconds.
  let size = -1;
  for (let i = 0; i < 80; i++) {
    await new Promise((done) => setTimeout(done, 500));
    const now = existsSync(png) ? statSync(png).size : 0;
    if (now > 0 && now === size) break;
    size = now;
  }

  if (!existsSync(png) || statSync(png).size < 20_000) {
    problems.push(`${name}: the browser wrote no picture, or an empty one`);
    continue;
  }
  const bytes = readFileSync(png);
  // Bytes 16-23 of a PNG are its width and height.
  const [w, h] = [bytes.readUInt32BE(16), bytes.readUInt32BE(20)];
  if (w !== 1280 || h !== 800) {
    problems.push(`${name}: the picture is ${w} x ${h}, and the store takes 1280 x 800`);
    continue;
  }
  writeFileSync(join(OUT, `${name}.png`), bytes);
  console.log(`store/screenshots/${name}.png  ${w} x ${h}  ${bytes.length} bytes`);
}

// The profile can still be held for a moment by a browser that was stopped at its limit.
try { rmSync(work, { recursive: true, force: true, maxRetries: 5, retryDelay: 400 }); } catch { /* the temp folder is the system's to clear */ }

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}
console.log(`OK — ${Object.keys(SHOTS).length} pictures taken with ${browser}. Look at them before they are uploaded.`);
