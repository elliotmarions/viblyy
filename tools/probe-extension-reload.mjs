/**
 * Measures what a reload of the extension does to the music — in a real Chromium.
 *
 * The question cannot be reasoned out, and two wrong answers have already cost
 * debugging rounds. The README claimed until 2026-08-20 that "the new tap is empty"
 * after a reload, and that the music therefore could not come back. That wasn't true:
 * `media-tap.js` runs in MAIN world, i.e. in the page's own JS world, and that world
 * has no extension context to invalidate. The tap survives with all its memory. What
 * dies is the bridge in the isolated world.
 *
 * Measured here 2026-08-20, before the fix:
 *
 *   before reload:  volume 0.12, volumeBeforeDuck 0.80, duckedByUs true
 *   after reload:    `Could not establish connection` to the bridge, but the tap answers
 *                   still with the same three values — and a `restore` after fresh
 *                   injection takes the music all the way back to 0.80
 *   chrome.storage.session: emptied by the reload (local remains)
 *
 * The test then runs the whole way: duck, reload, and see whether the worker takes the
 * music back by itself without anyone injecting or asking for it.
 *
 * Requires playwright and a Chromium with extension support (not headless shell):
 *
 *   NODE_PATH=$(npm root -g) node tools/probe-extension-reload.mjs
 *
 * Two deviations from production, both outside what is measured: the extension is
 * copied to a temporary directory with `http://localhost/*` added to host_permissions —
 * otherwise there is no page we are allowed to touch — and the reload is done via CDP
 * `Extensions.loadUnpacked` instead of the button in chrome://extensions, which cannot
 */

import http from 'node:http';
import { cpSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { execSync } from 'node:child_process';

// Playwright is not a dependency chain the repo owns, so it has to be found wherever it
// happens to sit: locally first, otherwise globally. ESM doesn't care about NODE_PATH,
// hence the detour via `npm root -g`.
let chromium;
for (const from of ['playwright', globalRoot()]) {
  if (!from) continue;
  try { ({ chromium } = await import(from)); break; } catch { /* next */ }
}
if (!chromium) {
  console.error('playwright is missing. Run: npm i -g playwright, then this test again.');
  process.exit(2);
}

function globalRoot() {
  try {
    return pathToFileURL(join(execSync('npm root -g', { encoding: 'utf8' }).trim(), 'playwright/index.mjs')).href;
  } catch { return null; }
}

const problems = [];
const START = 0.8;
const DUCK = 0.15;

// ------------------------------------------------------------ a page that plays

const PAGE = `<!doctype html><meta charset=utf8><title>ton</title><body><script>
function tone(seconds = 120, freq = 440, rate = 8000) {
  const n = seconds * rate, buf = new ArrayBuffer(44 + n), view = new DataView(buf);
  const str = (o, s) => { for (let i = 0; i < s.length; i++) view.setUint8(o + i, s.charCodeAt(i)); };
  str(0, 'RIFF'); view.setUint32(4, 36 + n, true); str(8, 'WAVEfmt ');
  view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, 1, true);
  view.setUint32(24, rate, true); view.setUint32(28, rate, true);
  view.setUint16(32, 1, true); view.setUint16(34, 8, true); str(36, 'data'); view.setUint32(40, n, true);
  for (let i = 0; i < n; i++) view.setUint8(44 + i, 128 + Math.round(100 * Math.sin(2 * Math.PI * freq * i / rate)));
  return URL.createObjectURL(new Blob([buf], { type: 'audio/wav' }));
}
const el = document.createElement('audio');
el.src = tone(); el.loop = true; el.volume = ${START};
document.body.appendChild(el);
el.play().then(() => { window.__spelar = true; }, e => { window.__err = String(e); });
window.__el = el;
/** Asks the tap directly, without the bridge — the only way to see if it lives after a reload. */
window.__tap = (cmd, extra = {}) => new Promise(res => {
  const id = 't' + Math.random().toString(36).slice(2);
  const timer = setTimeout(() => res({ ok: false, error: 'no tap answered' }), 2000);
  const on = ev => {
    let d; try { d = JSON.parse(ev.detail); } catch { return; }
    if (d.id !== id) return;
    clearTimeout(timer); document.removeEventListener('vibly:res', on); res(d.payload);
  };
  document.addEventListener('vibly:res', on);
  document.dispatchEvent(new CustomEvent('vibly:cmd', { detail: JSON.stringify({ id, cmd, ...extra }) }));
});
</script>`;

const server = http.createServer((_q, r) => { r.writeHead(200, { 'content-type': 'text/html' }); r.end(PAGE); });
await new Promise(r => server.listen(0, '127.0.0.1', r));
const port = server.address().port;

// ------------------------------------------------------------ the extension

const ext = mkdtempSync(join(tmpdir(), 'vibly-ext-'));
cpSync(new URL('../extension', import.meta.url), ext, { recursive: true });
const manifestPath = join(ext, 'manifest.json');
const manifest = JSON.parse(readFileSync(manifestPath, 'utf8'));
manifest.host_permissions.push('http://localhost/*', 'http://127.0.0.1/*');
writeFileSync(manifestPath, JSON.stringify(manifest, null, 2));

const ctx = await chromium.launchPersistentContext(mkdtempSync(join(tmpdir(), 'vibly-profil-')), {
  channel: 'chromium',           // headless shell loads no extensions
  headless: true,
  args: [
    `--disable-extensions-except=${ext}`,
    `--load-extension=${ext}`,
    '--autoplay-policy=no-user-gesture-required',
    '--enable-unsafe-extension-debugging',   // for Extensions.loadUnpacked below
  ],
});

const workers = () => ctx.serviceWorkers();
let sw = workers()[0] ?? await ctx.waitForEvent('serviceworker', { timeout: 20000 });

const page = await ctx.newPage();
await page.goto(`http://localhost:${port}/`);
await page.waitForFunction(() => window.__spelar || window.__err, null, { timeout: 15000 });
if (!await page.evaluate(() => window.__spelar)) {
  console.error('the page is not playing:', await page.evaluate(() => window.__err));
  process.exit(1);
}
await page.waitForFunction(() => window.__el.currentTime > 0, null, { timeout: 10000 });

const tabId = await sw.evaluate(async () => (await chrome.tabs.query({ url: 'http://localhost/*' }))[0].id);
const volume = () => page.evaluate(() => Number(window.__el.volume.toFixed(3)));
const tapState = async () => (await page.evaluate(() => window.__tap('status'))).elements?.[0] ?? null;

// ------------------------------------------------------------ duck

await sw.evaluate(async id => {
  await chrome.scripting.executeScript({ target: { tabId: id }, files: ['src/content/media-tap.js'], world: 'MAIN' });
  await chrome.scripting.executeScript({ target: { tabId: id }, files: ['src/content/music-agent.js'] });
}, tabId);
await sw.evaluate(async ([id, v]) => chrome.tabs.sendMessage(id, {
  channel: 'vibly/music-cmd', cmd: 'duck', volume: v, fadeMs: 50,
}), [tabId, DUCK]);
await page.waitForTimeout(300);

const ducked = await volume();
console.log(`ducked: volume ${ducked}, volumeBeforeDuck ${(await tapState())?.volumeBeforeDuck}`);
if (ducked >= START) problems.push('the duck did not take — the rest of the test measures nothing');

// ------------------------------------------------------------ reload the extension

const previous = sw;
const extId = new URL(sw.url()).host;
await sw.evaluate(() => chrome.runtime.reload()).catch(() => {});
await page.waitForTimeout(1000);
await (await ctx.browser().newBrowserCDPSession()).send('Extensions.loadUnpacked', { path: ext });

let selfStart = false;
for (let i = 0; i < 20; i++) {
  await page.waitForTimeout(500);
  sw = workers().find(w => w !== previous);
  if (sw) { selfStart = i < 10; break; }
  // After ten attempts the worker is woken by hand. The difference is worth seeing: if
  // it doesn't start by itself, the sweep only happens when something else wakes it.
  if (i === 10) await (await ctx.newPage()).goto(`chrome-extension://${extId}/src/ui/popup.html`).catch(() => {});
}
console.log(`reloaded: new worker ${sw ? (selfStart ? 'started by itself' : 'had to be woken') : 'never started'}`);
if (!sw) problems.push('no new service worker after the reload');

// That the tap lives on is the whole premise for the sweep being able to succeed.
// The values below may already have been cleaned up by the sweep — that it answers at all is the point.
const alive = await tapState();
console.log(`the tap after the reload: answers ${!!alive}, ` +
  `volumeBeforeDuck ${alive?.volumeBeforeDuck}, duckedByUs ${alive?.duckedByUs}`);
if (!alive) problems.push('the tap in MAIN world no longer answers — then there is no value to go back to');

// ------------------------------------------------------------ does the music come back by itself?

let back = await volume();
for (let i = 0; i < 40 && back < START - 0.01; i++) {
  await page.waitForTimeout(250);
  back = await volume();
}
console.log(`volume after the reload: ${back} (expected ${START})`);
if (back < START - 0.01) {
  problems.push(`the music is still at ${back} — the sweep at worker start did not take it back`);
}

await ctx.close();
server.close();

if (problems.length) {
  console.error('\nFEL:');
  for (const p of problems) console.error(' -', p);
  process.exit(1);
}
console.log('\nOK — the music comes back by itself after a reload of the extension');
