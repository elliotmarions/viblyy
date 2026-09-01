/**
 * Flow — verifiering av tillägget i en riktig webbläsare
 *
 * Två frågor, i den ordning de spelar roll:
 *
 *   1. Kommer tillägget ens upp? Service worker, extension-ID, sidor, och att
 *      plattformskollen tar rätt gren.
 *   2. Sjunker musiken, och kommer den tillbaka? Kommandot går hela
 *      produktionsvägen — `flow/control` → `broadcast` → `music-agent` →
 *      `media-tap` — mot ett riktigt `<audio>`-element.
 *
 * Fråga 2 är kärnan i produkten och var ett antagande fram till 2026-08-09.
 * Utfallet står i docs/architecture.md#plattform.
 *
 * **Vad det inte prövar.** Ingen AI-detektion: kommandot ges för hand, så att rätt
 * sak händer vid *rätt tillfälle* mäts inte här. Ingen desktop-app. Och volymen
 * läses i ändpunkterna — att rampen låter jämn är inte samma sak som att den
 * börjar och slutar rätt, och det hörs bara med öron.
 *
 * Kör:  npm run probe:extension        (kräver display; i CI: xvfb-run)
 *
 * Det här är repots enda JS-beroende. Skälet är att dämpningen inte går att pröva
 * utan en webbläsare som kör tillägget på riktigt, och en mätning som bara finns i
 * någons terminal är ingen mätning — den går inte att göra om när koden ändras.
 */

import { chromium } from 'playwright';
import { mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const EXTENSION = path.join(ROOT, 'extension');

/** Härleds ur `key` i manifestet. Ändras den bryts origin-kontrollen i LinkServer.cs. */
const EXPECTED_ID = 'fkfinomohnahlbcnpfaehlhpmelkhdgo';

/** Origin tillägget har behörighet för, och därmed enda stället tappen registreras. */
const MUSIC_ORIGIN = 'https://open.spotify.com';

const results = [];
let failures = 0;

function ok(label, detail = '') { results.push(['OK ', label, detail]); }
function bad(label, detail = '') { results.push(['FEL', label, detail]); failures++; }

function section(title) { results.push(['', `\n── ${title} ` + '─'.repeat(Math.max(0, 56 - title.length)), '']); }

/**
 * En sekund 440 Hz. Måste vara riktigt ljud: `media-tap` räknar bara element som
 * faktiskt spelar, och ett tomt `<audio>` hade gett ett grönt test som inte mätte
 * något.
 */
function wavDataUri() {
  const rate = 8000;
  const samples = rate;
  const buf = Buffer.alloc(44 + samples * 2);
  buf.write('RIFF', 0); buf.writeUInt32LE(36 + samples * 2, 4); buf.write('WAVE', 8);
  buf.write('fmt ', 12); buf.writeUInt32LE(16, 16); buf.writeUInt16LE(1, 20);
  buf.writeUInt16LE(1, 22); buf.writeUInt32LE(rate, 24); buf.writeUInt32LE(rate * 2, 28);
  buf.writeUInt16LE(2, 32); buf.writeUInt16LE(16, 34);
  buf.write('data', 36); buf.writeUInt32LE(samples * 2, 40);
  for (let i = 0; i < samples; i++) {
    buf.writeInt16LE(Math.round(Math.sin((2 * Math.PI * 440 * i) / rate) * 12000), 44 + i * 2);
  }
  return `data:audio/wav;base64,${buf.toString('base64')}`;
}

const MUSIC_PAGE = `<!doctype html><meta charset="utf-8"><title>musik</title>
<body><audio id="m" src="${wavDataUri()}" loop></audio>
<script>
  const a = document.getElementById('m');
  a.volume = 1;
  a.play().then(() => { document.title = 'spelar'; }, e => { document.title = 'kunde inte spela: ' + e.name; });
</script>`;

const profile = mkdtempSync(path.join(tmpdir(), 'flow-verify-'));

/**
 * Utan `FLOW_CHROME` körs Playwrights egen Chromium, vilket är vad CI gör.
 *
 * Variabeln pekar på en uppackad **Chrome for Testing**, och inget annat duger.
 * Vanliga Chrome ignorerar `--load-extension` sedan version 137 — tyst, så
 * webbläsaren startar med tom tilläggslista och det första som säger ifrån är
 * "service workern startade inte" här nedan. Symptomet pekar på tillägget och
 * orsaken är webbläsaren; mätt på Chrome 151 den 2026-08-09.
 *
 *   FLOW_CHROME="$PWD/chrome-mac-arm64/Google Chrome for Testing.app/Contents/MacOS/Google Chrome for Testing" \
 *     npm run probe:extension
 *
 * På macOS 12 finns skälet dubbelt: senaste Chrome installeras inte där alls.
 */
const executablePath = process.env.FLOW_CHROME || undefined;
if (executablePath) console.log(`kör mot ${executablePath}\n`);

const context = await chromium.launchPersistentContext(profile, {
  headless: false,
  executablePath,
  args: [
    `--disable-extensions-except=${EXTENSION}`,
    `--load-extension=${EXTENSION}`,
    '--no-sandbox',
    // Utan den här startar aldrig ljudet, och då mäter vi ingenting.
    '--autoplay-policy=no-user-gesture-required',
  ],
});

// Fliken serveras lokalt men får Spotifys origin, eftersom det är den tillägget
// har behörighet för. Ingen trafik lämnar maskinen.
await context.route(`${MUSIC_ORIGIN}/**`, route =>
  route.fulfill({ status: 200, contentType: 'text/html; charset=utf-8', body: MUSIC_PAGE }));

try {
  // ---------------------------------------------------------- 1. kommer det upp

  section('laddning');

  const worker = context.serviceWorkers()[0]
    ?? await context.waitForEvent('serviceworker', { timeout: 20_000 }).catch(() => null);

  if (!worker) {
    bad('service workern startade inte', 'inget nedan går att mäta');
    throw new Error('ingen service worker');
  }
  ok('service workern startade');

  const extensionId = new URL(worker.url()).host;
  if (extensionId === EXPECTED_ID) ok('extension-ID', extensionId);
  else bad('extension-ID', `${extensionId}, väntat ${EXPECTED_ID} — key-fältet i manifestet stämmer inte`);

  /**
   * Allt som behöver chrome-API:t går via en tilläggssida, inte via
   * `worker.evaluate`. Playwright kör workerns evaluate i en hjälpkontext utan
   * `chrome`, så anrop därifrån ser ut som att API:t saknas när det inte gör det.
   */
  const onExtensionPage = async (fn, arg) => {
    const page = await context.newPage();
    await page.goto(`chrome-extension://${extensionId}/src/ui/options.html`, { waitUntil: 'load' });
    const out = await page.evaluate(fn, arg);
    await page.close();
    return out;
  };

  const os = await onExtensionPage(() => chrome.runtime.getPlatformInfo().then(i => i.os));
  ok('plattform', os);

  /**
   * Tangentbordsgenvägen är det enda i tillägget som är genuint plattformsspecifikt.
   * `Alt+Shift+F` blir Option+Shift+F på macOS, och krockar den med något redan
   * taget vägrar Chrome tilldela den — tyst, och `shortcut` blir tom sträng.
   * Kommandot finns då kvar i listan och ser friskt ut, men ingen tangent når det.
   */
  const commands = await onExtensionPage(() => chrome.commands.getAll());
  const toggle = commands.find(c => c.name === 'toggle-enabled');
  if (!toggle) {
    bad('kommandot toggle-enabled saknas', 'deklarerat i manifestet men inte registrerat');
  } else if (!toggle.shortcut) {
    bad('genvägen tilldelades inte', 'Chrome vägrade — troligen krock med en redan tagen genväg');
  } else {
    ok('genvägen tilldelad', toggle.shortcut);
  }

  // ---------------------------------------------------------- inställningssidan

  const options = await context.newPage();
  const thrown = [];
  options.on('pageerror', e => thrown.push(String(e.message)));
  await options.goto(`chrome-extension://${extensionId}/src/ui/options.html`, { waitUntil: 'load' });
  // Sidan ritar asynkront — control() går över meddelanden till workern.
  await options.waitForTimeout(2500);

  if (thrown.length) bad('inställningssidan kastade', thrown.join(' | '));
  else ok('inställningssidan laddade utan undantag');

  const desktopState = (await options.textContent('#desktop-state').catch(() => ''))?.trim();
  const windowsText = desktopState?.includes('bara för Windows');

  // Desktop-appen finns bara för Windows. På allt annat ska sidan säga det i
  // stället för att be användaren starta något som inte existerar.
  if (os === 'win') {
    if (windowsText) bad('desktop-raden stänger av sig själv på Windows', `"${desktopState}"`);
    else ok('desktop-raden tar Windows-vägen', `"${desktopState}"`);
  } else if (windowsText) {
    ok('desktop-raden säger att appen bara finns för Windows');
    const off = await options.isDisabled('#desktop-token') && await options.isDisabled('#desktop-toggle');
    if (off) ok('token-fält och Anslut-knapp avstängda');
    else bad('kontrollerna är kvar påslagna', 'de leder ingenstans på den här plattformen');
  } else {
    bad('desktop-raden tar Windows-vägen på en icke-Windows-maskin', `"${desktopState}"`);
  }

  /**
   * Registret och diagnostiken läses ur `support-info`, inte ur sidan.
   *
   * Fram till 2026-08-27 stod båda i markupen: `#registry-state` visade versionen och
   * `#diagnostics` en rad per leverantör. Sedan blev registret en konstant i
   * `registry.js` och listan den rapport Copy-knappen skriver, och sidan säger numera
   * ingenting om någotdera. Kontrollerna här läste kvar på selektorerna och föll på
   * tomhet — vilket är samma sak som att inte mäta, fast rött. Ingen konfliktmarkör
   * kunde ha visat det: filerna som ändrades var inte den här.
   *
   * Nyttolasten är där mätningen finns kvar. `active`/`bundled` är versionerna
   * `registryInfo` läser, och `detection` byggs av `aiDomains` ur registrets
   * `ai`-lista — så en icke-tom lista säger att filen både laddades och tog sig
   * igenom `validate`, vilket är vad radräkningen sa förut.
   */
  const support = await options.evaluate(() =>
    chrome.runtime.sendMessage({ channel: 'flow/control', cmd: 'support-info' }).catch(() => null));

  const reg = support?.registry;
  if (!support) {
    bad('support-info svarade inte', 'workern tog inte emot flow/control');
  } else if (reg?.active != null && reg?.bundled != null) {
    // Lika versioner är normalläget på en färsk profil: ingen fjärrfil har hämtats än.
    ok('registret rapporterar', `aktiv v${reg.active} · medföljande v${reg.bundled}`);
  } else {
    bad('registret fastnade', 'support-info svarade utan versioner');
  }

  const detection = support?.detection ?? [];
  if (detection.length) ok('detektionen ritades', `${detection.length} domäner ur registret`);
  else bad('detektionen är tom', 'registret gav inga leverantörer');

  await options.close();

  const popup = await context.newPage();
  const popupThrown = [];
  popup.on('pageerror', e => popupThrown.push(String(e.message)));
  await popup.goto(`chrome-extension://${extensionId}/src/ui/popup.html`, { waitUntil: 'load' });
  await popup.waitForTimeout(1200);
  if (popupThrown.length) bad('popupen kastade', popupThrown.join(' | '));
  else ok('popupen laddade utan undantag');
  await popup.close();

  // ---------------------------------------------------------- 2. dämpningen

  section('dämpningen');

  // Tappen registreras när workern startar. Hinner fliken före finns det inget
  // att injicera i, och det hade sett ut som ett fel i media-tap.
  await new Promise(r => setTimeout(r, 2000));

  const music = await context.newPage();
  await music.goto(`${MUSIC_ORIGIN}/`, { waitUntil: 'load' });
  await music.waitForTimeout(2500);

  const before = await music.evaluate(() => {
    const a = document.getElementById('m');
    return { paused: a.paused, volume: a.volume, at: a.currentTime, title: document.title };
  });

  if (before.paused) {
    bad('ljudet spelar inte', before.title);
  } else {
    ok('ljudet spelar', `volym ${before.volume}, ${before.at.toFixed(2)}s in`);

    const control = payload => onExtensionPage(
      p => new Promise(resolve => {
        chrome.runtime.sendMessage({ channel: 'flow/control', ...p }, r => resolve(r ?? null));
      }),
      payload,
    );

    /**
     * Nivån läses ur inställningarna i stället för att stå som en siffra här.
     * Det är produktens värde som ska mätas, inte testets kopia av det — ändras
     * `duckVolume` i DEFAULTS ska mätningen följa med i stället för att börja
     * mäta fel sak. `settings` utan patch svarar med de gällande värdena.
     */
    const settings = await control({ cmd: 'settings' }) ?? {};
    const target = typeof settings.duckVolume === 'number' ? settings.duckVolume : null;
    if (target === null) bad('kunde inte läsa duckVolume', JSON.stringify(settings));
    else ok('duckVolume enligt inställningarna', String(target));

    /**
     * Glidningen ska landa *på* duckVolume. Toleransen finns för
     * interpolationens sista steg och inget annat — en dämpning som stannar på
     * 0.85 är trasig och ska vara röd, vilket ett relativt tröskelvärde inte
     * hade fångat.
     */
    const LANDED = 0.01;

    // Fade-out är 900 ms som standard, fade-in 450. Vänta ut hela glidningen —
    // mätt tidigare mäter vi mitt i den. Golvet är den väntan som varit
    // beprövad; längre fades skalar upp den.
    const settle = ms => music.waitForTimeout(Math.max((ms ?? 0) + 600, 1500));

    const duckReply = await control({ cmd: 'duck' });
    const duckedTabs = Array.isArray(duckReply) ? duckReply.filter(r => r?.ok) : [];
    if (duckedTabs.length) ok('duck togs emot', JSON.stringify(duckedTabs[0]));
    else bad('duck gav inget svar från någon flik', JSON.stringify(duckReply));

    await settle(settings.fadeOutMs);
    const ducked = await music.evaluate(() => document.getElementById('m').volume);

    if (target !== null && Math.abs(ducked - target) <= LANDED) {
      ok('musiken sjönk till duckVolume', `${before.volume} → ${ducked.toFixed(3)}`);
    } else {
      bad('musiken landade inte på duckVolume', `${ducked.toFixed(3)}, väntat ${target ?? 'okänt'}`);
    }

    const restoreReply = await control({ cmd: 'restore' });
    if (Array.isArray(restoreReply) && restoreReply.some(r => r?.ok)) ok('restore togs emot');
    else bad('restore gav inget svar från någon flik', JSON.stringify(restoreReply));

    await settle(settings.fadeInMs);
    const after = await music.evaluate(() => document.getElementById('m').volume);

    if (Math.abs(after - before.volume) <= LANDED) ok('musiken kom tillbaka', `${ducked.toFixed(3)} → ${after.toFixed(3)}`);
    else bad('musiken kom inte tillbaka', `står på ${after.toFixed(3)}, väntat ${before.volume}`);
  }
} catch (e) {
  if (!failures) bad('verifieringen avbröts', String(e?.message ?? e));
} finally {
  await context.close().catch(() => {});
  rmSync(profile, { recursive: true, force: true });
}

for (const [status, label, detail] of results) {
  if (!status) { console.log(label); continue; }
  console.log(`  ${status}  ${label}${detail ? ' — ' + detail : ''}`);
}

console.log('');
console.log(failures ? `${failures} problem.` : 'Inga problem.');
process.exit(failures ? 1 : 0);
