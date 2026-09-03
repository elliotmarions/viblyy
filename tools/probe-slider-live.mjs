/**
 * The "turn down to" slider, dragged with a real mouse in a real Chromium.
 *
 * This is the test `d92e2b8` never got. `verify-preview-restore.mjs` and
 * `verify-slider-end-to-end.mjs` run real code, but in a vm context with fake time,
 * fake elements and a fake popup. The question they cannot answer is whether it holds
 * when the popup is a real window, the music tab sits in the background with Chrome's
 * timer throttling on, and the frames arrive when they arrive.
 *
 * Two cases, and they are the whole decision tree in `previewEnd`:
 *
 *   A. no turn owns the duck. Every release must take the music all the way back,
 *      including when the next drag begins mid-way through the rise's 800 ms ramp. That
 *      was the case that broke: `duckedByUs` is set by both the turn and the preview, so
 *      a second drag within the ramp read the preview's own flag as the turn's
 *      ownership and left the music down. `d92e2b8` separated the flags.
 *
 *   B. a turn owns the duck. Then the music must stay at the level you just listened
 *      your way to — that is the whole point of being able to try mid-turn — and the
 *      turn's own `restore` takes it back when it finishes.
 *
 * Requires playwright, a Chromium with extension support and a screen. Headless will not
 * do: measured 2026-08-20, headless never reports `audible: true`, and then `broadcast`
 * finds no recipient — the whole test measures empty lists. Under xvfb it holds.
 * flaggan.
 *
 *   xvfb-run -a node tools/probe-slider-live.mjs
 *
 * The same deviation as probe-extension-reload.mjs: the extension is copied to a
 * temporary directory with `http://localhost/*` added to host_permissions, otherwise
 * there is no page we are allowed to touch.
 */

import http from 'node:http';
import { cpSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { execSync } from 'node:child_process';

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
const EPS = 0.02;

// ------------------------------------------------------------ a page that plays

const PAGE = `<!doctype html><meta charset=utf8><title>ton</title><body><script>
function tone(seconds = 300, freq = 440, rate = 8000) {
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
// Lowest volume since last read — a duck mid-drag is short, and without this the test
// cannot see that the preview did anything at all.
window.__lowest = ${START};
setInterval(() => { window.__lowest = Math.min(window.__lowest, el.volume); }, 20);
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
  channel: 'chromium',
  headless: false,             // see the note about `audible` at the top
  args: [
    `--disable-extensions-except=${ext}`,
    `--load-extension=${ext}`,
    '--autoplay-policy=no-user-gesture-required',
  ],
});

const sw = ctx.serviceWorkers()[0] ?? await ctx.waitForEvent('serviceworker', { timeout: 20000 });
const workerLog = [];
sw.on('console', m => workerLog.push(m.text()));
const extId = new URL(sw.url()).host;

// The content scripts are registered at worker start and only apply from the next page
// load — the music tab has to be opened after that, exactly as in production.
await new Promise(r => setTimeout(r, 2000));

const music = await ctx.newPage();
await music.goto(`http://localhost:${port}/`);
await music.waitForFunction(() => window.__spelar || window.__err, null, { timeout: 15000 });
if (!await music.evaluate(() => window.__spelar)) {
  console.error('the page is not playing:', await music.evaluate(() => window.__err));
  process.exit(1);
}
await music.waitForFunction(() => window.__el.currentTime > 0, null, { timeout: 10000 });
await new Promise(r => setTimeout(r, 1500));

const volume = () => music.evaluate(() => Number(window.__el.volume.toFixed(3)));
const lowest = () => music.evaluate(() => {
  const v = Number(window.__lowest.toFixed(3));
  window.__lowest = window.__el.volume;
  return v;
});
const settle = async ms => new Promise(r => setTimeout(r, ms));

const audible = await sw.evaluate(async () => (await chrome.tabs.query({ audible: true, muted: false })).length);
console.log(`the music tab is visible to the worker: ${audible === 1 ? 'yes' : 'NO'}`);
if (audible !== 1) problems.push('the worker sees no audible tab — the rest of the test measures empty lists');

// -------------------------------------------------------- the popup, with a mouse

const popup = await ctx.newPage();
await popup.goto(`chrome-extension://${extId}/src/ui/popup.html`);
await popup.waitForSelector('#duckVolume', { timeout: 10000 });
await popup.bringToFront();

/**
 * A drag with a real mouse: mouse button down on the slider's current position, a few
 * steps sideways, up. Chrome fires `input` during the movement and `change` when the
 * button is released — the same events the popup listens to in production, and the same
 * tempo (tens of ms apart) that makes a hand distinguishable from a player.
 *
 * The grip is taken on the thumb and not anywhere on the track: a click on the track
 * jumps to where you clicked, and starting at the edge means every drag passes zero on
 * the way. That is its own case — see C — and must not sneak into the others.
 */
const slider = () => popup.locator('#duckVolume');
const sliderValue = async () => Number(await slider().inputValue());

async function grip() {
  const box = await slider().boundingBox();
  const max = Number(await slider().getAttribute('max'));
  const y = box.y + box.height / 2;
  // The thumb is ~16 px wide; its centre never reaches all the way to the edge.
  const at = p => box.x + 8 + (box.width - 16) * (Math.max(0, Math.min(max, p)) / max);
  await popup.mouse.move(at(await sliderValue()), y);
  await popup.mouse.down();
  return {
    to: async (p, steps = 6) => {
      const from = await sliderValue();
      for (let i = 1; i <= steps; i++) {
        await popup.mouse.move(at(from + (p - from) * (i / steps)), y);
        await settle(30);
      }
    },
    release: async () => { await popup.mouse.up(); return sliderValue(); },
  };
}

async function drag(toPercent) {
  const hand = await grip();
  await hand.to(toPercent);
  return hand.release();
}

// ------------------------------------------------------------ A: no turn owns the duck

console.log('\n— A: four drags in a row, no AI turn —');
for (let i = 1; i <= 4; i++) {
  await drag(10 + i * 8);
  // The next drag begins mid-way through the rise's 800 ms ramp. That is the window the bug lived in.
  await settle(250);
  const now = await volume();
  const low = await lowest();
  console.log(`  drag ${i}: lowest ${low}, 250 ms after release ${now}`);
  if (low >= START - EPS) problems.push(`drag ${i} never ducked the music — the preview did not arrive`);
}

await settle(2500);
const afterA = await volume();
console.log(`  volume once everything settled: ${afterA} (expected ${START})`);
if (efterA < START - EPS) {
  problems.push(`A: the music is still at ${afterA} after the last release — the slider leaves it ducked`);
}

// ------------------------------------------------------------ B: a turn owns the duck

console.log('\n— B: fyra dragningar mitt i en AI-tur —');
await sw.evaluate(() => viblyDuck());
await settle(1500);
const theTurn = await volume();
  console.log(`  the turn ducked to: ${theTurn}`);
if (theTurn >= START - EPS) problems.push('B: the turn did not duck — the rest of the case measures nothing');

// Four drags, not one. Reported 2026-08-21: "changed the volume several times after an
// answer was finished, and in the end the volume came back up to normal". A release must
// never release the turn's ownership — `duckedByTurn` is only cleared by the turn's own
// restore — and a drag that does looks right until it doesn't.
await popup.bringToFront();
for (const [i, level] of [40, 25, 50, 20].entries()) {
  const released = await drag(level);
  await settle(2200);
  const now = await volume();
  const expected = START * released / 100;
  console.log(`  drag ${i + 1}, released at ${released} %: volume ${now} (expected ${expected.toFixed(3)})`);
  if (Math.abs(now - expected) > EPS) {
    problems.push(`B: drag ${i + 1} landed at ${now} instead of ${expected.toFixed(3)} — the release read the wrong owner`);
  }
}

await sw.evaluate(() => viblyRestore());
await settle(2000);
const afterRestore = await volume();
console.log(`  volume after the turn's restore: ${afterRestore} (expected ${START})`);
if (efterRestore < START - EPS) {
  problems.push(`B: the turn's restore left the music at ${afterRestore}`);
}

// ------------------------------------------------------------ C: the drag passes the bottom

/**
 * The bottom is the dangerous end. If the volume became 0 the element was lost in two
 * layers at once — Chrome stops counting the tab as `audible`, and the tap's `isPlaying`
 * requires volume above zero — and the music didn't come back up until you released.
 *
 * The slider therefore bottoms out at 1 %. Measured 2026-08-20, `audible` flips at
 * EXACTLY zero and nowhere else: 0.004 still counts as audible. 1 % of a normal volume
 * is ~0.008, so on the right side of both layers. The test drags towards 0 and checks
 * both that the floor holds and that the tab still exists for the worker down there.
 */
console.log('\n— C: down to the bottom, pause, and up again without releasing —');
await settle(500);
const hand = await grip();
await hand.to(0);
await settle(300);
const bottom = await sliderValue();
console.log(`  i botten: reglaget ${botten} %, volym ${await volume()}`);
if (bottom < 1) problems.push(`C: the slider went to ${bottom} % — the 1 % floor does not hold`);
// Longer than Chrome's lag on `audible`. If the floor held, the tab still counts as
// audible here, and that is the whole reason the floor exists.
await settle(2500);
const floorAudible = (await sw.evaluate(() => chrome.tabs.query({ audible: true, muted: false }))).length === 1;
console.log(`  the tab is audible at the bottom: ${floorAudible ? 'yes' : 'NO'}`);
if (!floorAudible) problems.push("C: the tab was lost from the worker's search at the bottom");
await hand.to(45);
await settle(600);
const duringDrag = await volume();
const levelC = await sliderValue();
console.log(`  dragged up to ${levelC} %, volume with the button still down: ${duringDrag}`);
if (duringDrag < START * levelC / 100 - EPS) {
  problems.push(`C: the music did not follow the slider up (${duringDrag} against ${(START * levelC / 100).toFixed(3)})`);
}
await hand.release();
await settle(2500);
const afterC = await volume();
console.log(`  volume after release: ${afterC} (expected ${START})`);
if (afterC < START - EPS) problems.push(`C: the music did not come back after the release (${afterC})`);

// ------------------------------------------------------------ outcome

const releases = workerLog.filter(l => l.includes('release after'));
if (releases.length) {
  console.log('\nworkerns beslutsrader:');
  for (const l of releases) console.log('  ' + l.replace('[Vibly/bg] ', ''));
}

await ctx.close();
server.close();

if (problems.length) {
  console.error('\nFEL:');
  for (const p of problems) console.error(' -', p);
  process.exit(1);
}
console.log('\nOK — the slider never leaves the music ducked, and a turn keeps its level');
