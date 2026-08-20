/**
 * Mäter vad en omladdning av tillägget gör med musiken — i en riktig Chromium.
 *
 * Frågan går inte att resonera sig till, och två felaktiga svar har redan kostat
 * felsökningsrundor. README påstod fram till 2026-08-20 att "den nya tappen är tom"
 * efter en omladdning, och att musiken därför inte kunde komma tillbaka. Det stämde
 * inte: `media-tap.js` kör i MAIN world, alltså i sidans egen JS-värld, och den
 * världen har ingen extension-kontext att ogiltigförklara. Tappen överlever med hela
 * sitt minne. Det som dör är bron i den isolerade världen.
 *
 * Uppmätt här 2026-08-20, före rättelsen:
 *
 *   före omladdning:  volym 0.12, volumeBeforeDuck 0.80, duckedByUs true
 *   efter omladdning: `Could not establish connection` mot bron, men tappen svarar
 *                     fortfarande med samma tre värden — och en `restore` efter ny
 *                     injicering tar musiken hela vägen tillbaka till 0.80
 *   chrome.storage.session: tömd av omladdningen (local står kvar)
 *
 * Provet kör därefter hela vägen: dämpa, ladda om, och se om workern själv tar
 * tillbaka musiken utan att någon injicerar eller ber om det.
 *
 * Kräver playwright och en Chromium med tilläggsstöd (inte headless shell):
 *
 *   NODE_PATH=$(npm root -g) node tools/probe-extension-reload.mjs
 *
 * Två avsteg från skarp drift, båda utanför det som mäts: tillägget kopieras till en
 * temporär katalog med `http://localhost/*` tillagt i host_permissions — annars finns
 * ingen sida vi får röra — och omladdningen görs via CDP `Extensions.loadUnpacked` i
 * stället för knappen i chrome://extensions, som inte går att klicka på härifrån.
 */

import http from 'node:http';
import { cpSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { execSync } from 'node:child_process';

// Playwright är ingen beroendekedja repot äger, så den får hittas där den råkar
// ligga: lokalt först, annars globalt. ESM bryr sig inte om NODE_PATH, därav
// omvägen över `npm root -g`.
let chromium;
for (const from of ['playwright', globalRoot()]) {
  if (!from) continue;
  try { ({ chromium } = await import(from)); break; } catch { /* nästa */ }
}
if (!chromium) {
  console.error('playwright saknas. Kör: npm i -g playwright, och sedan det här provet igen.');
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

// ------------------------------------------------------------ en sida som spelar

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
el.play().then(() => { window.__spelar = true; }, e => { window.__fel = String(e); });
window.__el = el;
/** Frågar tappen direkt, utan bron — enda sättet att se om den lever efter en omladdning. */
window.__tap = (cmd, extra = {}) => new Promise(res => {
  const id = 't' + Math.random().toString(36).slice(2);
  const timer = setTimeout(() => res({ ok: false, error: 'ingen tapp svarade' }), 2000);
  const on = ev => {
    let d; try { d = JSON.parse(ev.detail); } catch { return; }
    if (d.id !== id) return;
    clearTimeout(timer); document.removeEventListener('flow:res', on); res(d.payload);
  };
  document.addEventListener('flow:res', on);
  document.dispatchEvent(new CustomEvent('flow:cmd', { detail: JSON.stringify({ id, cmd, ...extra }) }));
});
</script>`;

const server = http.createServer((_q, r) => { r.writeHead(200, { 'content-type': 'text/html' }); r.end(PAGE); });
await new Promise(r => server.listen(0, '127.0.0.1', r));
const port = server.address().port;

// ------------------------------------------------------------ tillägget

const ext = mkdtempSync(join(tmpdir(), 'flow-ext-'));
cpSync(new URL('../extension', import.meta.url), ext, { recursive: true });
const manifestPath = join(ext, 'manifest.json');
const manifest = JSON.parse(readFileSync(manifestPath, 'utf8'));
manifest.host_permissions.push('http://localhost/*', 'http://127.0.0.1/*');
writeFileSync(manifestPath, JSON.stringify(manifest, null, 2));

const ctx = await chromium.launchPersistentContext(mkdtempSync(join(tmpdir(), 'flow-profil-')), {
  channel: 'chromium',           // headless shell laddar inga tillägg
  headless: true,
  args: [
    `--disable-extensions-except=${ext}`,
    `--load-extension=${ext}`,
    '--autoplay-policy=no-user-gesture-required',
    '--enable-unsafe-extension-debugging',   // för Extensions.loadUnpacked nedan
  ],
});

const workers = () => ctx.serviceWorkers();
let sw = workers()[0] ?? await ctx.waitForEvent('serviceworker', { timeout: 20000 });

const page = await ctx.newPage();
await page.goto(`http://localhost:${port}/`);
await page.waitForFunction(() => window.__spelar || window.__fel, null, { timeout: 15000 });
if (!await page.evaluate(() => window.__spelar)) {
  console.error('sidan spelar inte:', await page.evaluate(() => window.__fel));
  process.exit(1);
}
await page.waitForFunction(() => window.__el.currentTime > 0, null, { timeout: 10000 });

const tabId = await sw.evaluate(async () => (await chrome.tabs.query({ url: 'http://localhost/*' }))[0].id);
const volume = () => page.evaluate(() => Number(window.__el.volume.toFixed(3)));
const tapState = async () => (await page.evaluate(() => window.__tap('status'))).elements?.[0] ?? null;

// ------------------------------------------------------------ dämpa

await sw.evaluate(async id => {
  await chrome.scripting.executeScript({ target: { tabId: id }, files: ['src/content/media-tap.js'], world: 'MAIN' });
  await chrome.scripting.executeScript({ target: { tabId: id }, files: ['src/content/music-agent.js'] });
}, tabId);
await sw.evaluate(async ([id, v]) => chrome.tabs.sendMessage(id, {
  channel: 'flow/music-cmd', cmd: 'duck', volume: v, fadeMs: 50,
}), [tabId, DUCK]);
await page.waitForTimeout(300);

const dämpad = await volume();
console.log(`dämpad: volym ${dämpad}, volumeBeforeDuck ${(await tapState())?.volumeBeforeDuck}`);
if (dämpad >= START) problems.push('dämpningen tog inte — resten av provet mäter ingenting');

// ------------------------------------------------------------ ladda om tillägget

const gammal = sw;
const extId = new URL(sw.url()).host;
await sw.evaluate(() => chrome.runtime.reload()).catch(() => {});
await page.waitForTimeout(1000);
await (await ctx.browser().newBrowserCDPSession()).send('Extensions.loadUnpacked', { path: ext });

let egenStart = false;
for (let i = 0; i < 20; i++) {
  await page.waitForTimeout(500);
  sw = workers().find(w => w !== gammal);
  if (sw) { egenStart = i < 10; break; }
  // Efter tio försök väcks workern för hand. Skillnaden är värd att se: startar den
  // inte själv sker svepet först när något annat väcker den.
  if (i === 10) await (await ctx.newPage()).goto(`chrome-extension://${extId}/src/ui/popup.html`).catch(() => {});
}
console.log(`omladdad: ny worker ${sw ? (egenStart ? 'startade själv' : 'behövde väckas') : 'startade aldrig'}`);
if (!sw) problems.push('ingen ny service worker efter omladdningen');

// Att tappen lever kvar är hela förutsättningen för att svepet ska kunna lyckas.
// Värdena nedan kan redan vara städade av svepet — att den svarar alls är poängen.
const kvar = await tapState();
console.log(`tappen efter omladdning: svarar ${!!kvar}, ` +
  `volumeBeforeDuck ${kvar?.volumeBeforeDuck}, duckedByUs ${kvar?.duckedByUs}`);
if (!kvar) problems.push('tappen i MAIN world svarar inte längre — då finns inget värde att gå tillbaka till');

// ------------------------------------------------------------ kommer musiken tillbaka av sig själv?

let åter = await volume();
for (let i = 0; i < 40 && åter < START - 0.01; i++) {
  await page.waitForTimeout(250);
  åter = await volume();
}
console.log(`volym efter omladdning: ${åter} (väntat ${START})`);
if (åter < START - 0.01) {
  problems.push(`musiken står kvar på ${åter} — svepet vid workerstart tog inte tillbaka den`);
}

await ctx.close();
server.close();

if (problems.length) {
  console.error('\nFEL:');
  for (const p of problems) console.error(' -', p);
  process.exit(1);
}
console.log('\nOK — musiken kommer tillbaka av sig själv efter en omladdning av tillägget');
