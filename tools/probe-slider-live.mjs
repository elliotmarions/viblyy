/**
 * Reglaget "dämpa till", draget med en riktig mus i en riktig Chromium.
 *
 * Det här är den prövning `d92e2b8` aldrig fått. `verify-preview-restore.mjs` och
 * `verify-slider-end-to-end.mjs` kör riktig kod, men i en vm-kontext med påhittad
 * tid, påhittade element och en påhittad popup. Frågan de inte kan svara på är om
 * det håller när popupen är ett riktigt fönster, musikfliken ligger i bakgrunden med
 * Chromes timerstrypning på, och rutorna kommer när de kommer.
 *
 * Två fall, och de är hela beslutsträdet i `previewEnd`:
 *
 *   A. ingen tur äger dämpningen. Varje släpp ska ta musiken hela vägen tillbaka,
 *      också när nästa dragning börjar mitt i uppgångens 800 ms-ramp. Det var det
 *      fallet som gick sönder: `duckedByUs` sätts av både turen och previewen, så
 *      en andra dragning inom rampen läste previewens egen flagga som turens
 *      ägarskap och lämnade musiken nere. `d92e2b8` skilde flaggorna åt.
 *
 *   B. en tur äger dämpningen. Då ska musiken stå kvar på den nivå man just lyssnat
 *      sig fram till — det är hela poängen med att kunna prova mitt i en tur — och
 *      turens egen `restore` tar den tillbaka när den är klar.
 *
 * Kräver playwright, en Chromium med tilläggsstöd och en skärm. Headless duger inte:
 * uppmätt 2026-08-20 rapporterar headless aldrig `audible: true`, och då hittar
 * `broadcast` ingen mottagare — hela provet mäter tomma listor. Under xvfb stämmer
 * flaggan.
 *
 *   xvfb-run -a node tools/probe-slider-live.mjs
 *
 * Samma avsteg som probe-extension-reload.mjs: tillägget kopieras till en temporär
 * katalog med `http://localhost/*` tillagt i host_permissions, annars finns ingen
 * sida vi får röra.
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
const EPS = 0.02;

// ------------------------------------------------------------ en sida som spelar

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
el.play().then(() => { window.__spelar = true; }, e => { window.__fel = String(e); });
window.__el = el;
// Lägsta volym sedan sist avläst — en dämpning mitt i en dragning är kort, och
// utan den här kan provet inte se att previewen ens gjorde något.
window.__lägsta = ${START};
setInterval(() => { window.__lägsta = Math.min(window.__lägsta, el.volume); }, 20);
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
  channel: 'chromium',
  headless: false,             // se noten om `audible` överst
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

// Content scripten registreras vid workerstart och gäller först från nästa
// sidladdning — musikfliken måste öppnas efter det, precis som i skarp drift.
await new Promise(r => setTimeout(r, 2000));

const music = await ctx.newPage();
await music.goto(`http://localhost:${port}/`);
await music.waitForFunction(() => window.__spelar || window.__fel, null, { timeout: 15000 });
if (!await music.evaluate(() => window.__spelar)) {
  console.error('sidan spelar inte:', await music.evaluate(() => window.__fel));
  process.exit(1);
}
await music.waitForFunction(() => window.__el.currentTime > 0, null, { timeout: 10000 });
await new Promise(r => setTimeout(r, 1500));

const volume = () => music.evaluate(() => Number(window.__el.volume.toFixed(3)));
const lowest = () => music.evaluate(() => {
  const v = Number(window.__lägsta.toFixed(3));
  window.__lägsta = window.__el.volume;
  return v;
});
const settle = async ms => new Promise(r => setTimeout(r, ms));

const audible = await sw.evaluate(async () => (await chrome.tabs.query({ audible: true, muted: false })).length);
console.log(`musikfliken syns för workern: ${audible === 1 ? 'ja' : 'NEJ'}`);
if (audible !== 1) problems.push('workern ser ingen ljudande flik — resten av provet mäter tomma listor');

// ------------------------------------------------------------ popupen, med mus

const popup = await ctx.newPage();
await popup.goto(`chrome-extension://${extId}/src/ui/popup.html`);
await popup.waitForSelector('#duckVolume', { timeout: 10000 });
await popup.bringToFront();

/**
 * En dragning med riktig mus: musknappen ned på reglagets nuvarande läge, några steg i
 * sidled, upp. Chrome fyrar `input` under rörelsen och `change` när knappen släpps —
 * samma händelser popupen lyssnar på i skarp drift, och samma tempo (tiotals ms isär)
 * som gör att en hand går att skilja från en spelare.
 *
 * Greppet tas på tummen och inte var som helst på banan: ett klick på banan hoppar
 * dit man klickade, och startar man vid kanten passerar varje dragning noll på vägen.
 * Det är ett eget fall — se C — och ska inte smyga sig in i de andra.
 */
const slider = () => popup.locator('#duckVolume');
const sliderValue = async () => Number(await slider().inputValue());

async function grip() {
  const box = await slider().boundingBox();
  const max = Number(await slider().getAttribute('max'));
  const y = box.y + box.height / 2;
  // Tummen är ~16 px bred; mitten når aldrig ända ut till kanten.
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

// ------------------------------------------------------------ A: ingen tur äger dämpningen

console.log('\n— A: fyra dragningar i rad, ingen AI-tur —');
for (let i = 1; i <= 4; i++) {
  await drag(10 + i * 8);
  // Nästa dragning börjar mitt i uppgångens 800 ms-ramp. Det är fönstret felet bodde i.
  await settle(250);
  const nu = await volume();
  const lägst = await lowest();
  console.log(`  dragning ${i}: lägsta ${lägst}, 250 ms efter släpp ${nu}`);
  if (lägst >= START - EPS) problems.push(`dragning ${i} dämpade aldrig musiken — previewen nådde inte fram`);
}

await settle(2500);
const efterA = await volume();
console.log(`  volym när allt lugnat sig: ${efterA} (väntat ${START})`);
if (efterA < START - EPS) {
  problems.push(`A: musiken står kvar på ${efterA} efter sista släppet — reglaget lämnar den dämpad`);
}

// ------------------------------------------------------------ B: en tur äger dämpningen

console.log('\n— B: fyra dragningar mitt i en AI-tur —');
await sw.evaluate(() => flowDuck());
await settle(1500);
const turen = await volume();
console.log(`  turen dämpade till: ${turen}`);
if (turen >= START - EPS) problems.push('B: turen dämpade inte — resten av fallet mäter ingenting');

// Fyra dragningar, inte en. Rapporterat 2026-08-21: "bytte volymen flera gånger efter
// att ett svar var klart, till slut kom volymen tillbaka upp till normalt". Ett släpp
// får aldrig släppa turens ägarskap — `duckedByTurn` nollas bara av turens egen
// restore — och en dragning som gör det ser rätt ut ända tills den inte gör det.
await popup.bringToFront();
for (const [i, nivå] of [40, 25, 50, 20].entries()) {
  const släppt = await drag(nivå);
  await settle(2200);
  const nu = await volume();
  const väntat = START * släppt / 100;
  console.log(`  dragning ${i + 1}, släppt på ${släppt} %: volym ${nu} (väntat ${väntat.toFixed(3)})`);
  if (Math.abs(nu - väntat) > EPS) {
    problems.push(`B: dragning ${i + 1} landade på ${nu} i stället för ${väntat.toFixed(3)} — släppet läste fel ägare`);
  }
}

await sw.evaluate(() => flowRestore());
await settle(2000);
const efterRestore = await volume();
console.log(`  volym efter turens restore: ${efterRestore} (väntat ${START})`);
if (efterRestore < START - EPS) {
  problems.push(`B: turens restore lämnade musiken på ${efterRestore}`);
}

// ------------------------------------------------------------ C: dragningen passerar botten

/**
 * Botten är den farliga änden. Blev volymen 0 tappades elementet i två lager samtidigt
 * — Chrome slutar räkna fliken som `audible`, och tappens `isPlaying` kräver volym över
 * noll — och musiken följde inte med tillbaka upp förrän man släppte.
 *
 * Reglaget bottnar därför på 1 %. Uppmätt 2026-08-20 slår `audible` om vid EXAKT noll
 * och ingen annanstans: 0.004 räknas fortfarande som ljudande. 1 % av en normal volym
 * är ~0.008, alltså på rätt sida om båda lagren. Provet drar mot 0 och kontrollerar
 * både att golvet håller och att fliken fortfarande finns för workern där nere.
 */
console.log('\n— C: ner i botten, paus, och upp igen utan att släppa —');
await settle(500);
const hand = await grip();
await hand.to(0);
await settle(300);
const botten = await sliderValue();
console.log(`  i botten: reglaget ${botten} %, volym ${await volume()}`);
if (botten < 1) problems.push(`C: reglaget gick till ${botten} % — golvet på 1 % håller inte`);
// Längre än Chromes eftersläpning på `audible`. Höll golvet räknas fliken fortfarande
// som ljudande här, och det är hela skälet till att golvet finns.
await settle(2500);
const hörsBotten = (await sw.evaluate(() => chrome.tabs.query({ audible: true, muted: false }))).length === 1;
console.log(`  fliken är ljudande i botten: ${hörsBotten ? 'ja' : 'NEJ'}`);
if (!hörsBotten) problems.push('C: fliken tappades ur workerns sökning i botten');
await hand.to(45);
await settle(600);
const underDrag = await volume();
const nivåC = await sliderValue();
console.log(`  uppdragen till ${nivåC} %, volym med knappen fortfarande nere: ${underDrag}`);
if (underDrag < START * nivåC / 100 - EPS) {
  problems.push(`C: musiken följde inte med reglaget upp (${underDrag} mot ${(START * nivåC / 100).toFixed(3)})`);
}
await hand.release();
await settle(2500);
const efterC = await volume();
console.log(`  volym efter släpp: ${efterC} (väntat ${START})`);
if (efterC < START - EPS) problems.push(`C: musiken kom inte tillbaka efter släppet (${efterC})`);

// ------------------------------------------------------------ utfall

const släpp = workerLog.filter(l => l.includes('släpp efter'));
if (släpp.length) {
  console.log('\nworkerns beslutsrader:');
  for (const l of släpp) console.log('  ' + l.replace('[Flow/bg] ', ''));
}

await ctx.close();
server.close();

if (problems.length) {
  console.error('\nFEL:');
  for (const p of problems) console.error(' -', p);
  process.exit(1);
}
console.log('\nOK — reglaget lämnar aldrig musiken dämpad, och en tur behåller sin nivå');
