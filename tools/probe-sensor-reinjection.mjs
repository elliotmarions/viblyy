/**
 * Does an open AI tab get a live sensor back by itself when the extension is updated?
 *
 * Chrome does not re-inject content scripts into open tabs on an update, and
 * `registerContentScripts` only applies to future navigations. The music side never
 * had the problem — `ensureAgent` injects before every command — but every open AI tab
 * was left with an orphaned sensor whose every `sendMessage` throws `Extension context
 * invalidated`, and the only signal was a warning in a console nobody opens. Reported
 * by a user 2026-08-26, from the errors list on chrome://extensions.
 *
 * `reinjectSensor` in the worker is the fix. This probe is what says it works, and it
 * had to be a real Chromium for two reasons that both turned out to matter:
 *
 * **The isolated world.** The sensor opens with `if (window.__viblyAiSensor) return`. Had
 * a reloaded extension re-entered the SAME isolated world, the flag left by the orphan
 * would have blocked every re-injection — a fix that looks done and does nothing.
 * Measured here 2026-08-26: the world is FRESH after a reload, the flag is absent, and
 * injection takes. That premise is now settled and the probe no longer prints it.
 *
 * **The parameter shape.** The first version of the fix passed `allFrames` at the top
 * level of `executeScript`, where it belongs to `registerContentScripts` instead. Chrome
 * answers `Unexpected property: 'allFrames'`, the quiet catch swallowed it per rule 4,
 * and the pass repaired nothing while logging nothing anyone reads. Nothing short of
 * running it would have caught that, which is the whole argument for this file.
 *
 * The diagnostic ladder below exists for the same reason. When the tab does not heal it
 * separates the three causes that look identical from the outside: an injection that is
 * impossible, one that was never triggered, and a lookup that saw no tabs to trigger on.
 *
 * Requires playwright and a Chromium with extension support (not headless shell):
 *
 *   NODE_PATH=$(npm root -g) node tools/probe-sensor-reinjection.mjs
 *
 * Three deviations from production, all outside what is measured: the extension is
 * copied to a temporary directory with `http://localhost/*` added to host_permissions,
 * a `probe` provider is added to the copy's registry so the tab counts as an AI surface
 * at all, and the reload goes through CDP `Extensions.loadUnpacked` rather than the
 * button in chrome://extensions.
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

// ------------------------------------------------------------ a page to be on

const PAGE = '<!doctype html><meta charset=utf8><title>a tab</title><body>a tab that is open</body>';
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

// A third deviation, and the one that makes the tab count as an AI surface at all:
// `reinjectSensor` walks `listAiTabs()`, which is the registry's own answer to "which
// open tabs are AI services?". localhost is not one, so the probe adds it as a provider
// in the copy. Everything measured below is about the injection, not about the entry.
const registryPath = join(ext, 'src/registry/providers.json');
const registry = JSON.parse(readFileSync(registryPath, 'utf8'));
registry.ai.unshift({
  id: 'probe',
  label: 'Probe',
  // WITH the port. `patternToRegex` in registry.js is a straight translation of the
  // pattern to a regex, so `http://localhost/*` does not match `http://localhost:8123/`
  // — Chrome's own match patterns ignore the port, Viblyy's do not. It never bites in
  // production because no provider is served from a port, but it would silently empty
  // the tab list here and make the probe measure nothing.
  match: [`http://localhost:${port}/*`, `http://127.0.0.1:${port}/*`],
  completion: 'dom',
  send: { source: 'dom', confirmWithinMs: 0 },
  dom: { stopButton: 'button[data-testid="probe-stop"]', input: 'textarea' },
  heuristic: { enabled: false },
});
writeFileSync(registryPath, JSON.stringify(registry, null, 2));

const ctx = await chromium.launchPersistentContext(mkdtempSync(join(tmpdir(), 'vibly-profil-')), {
  channel: 'chromium',
  headless: true,
  args: [
    `--disable-extensions-except=${ext}`,
    `--load-extension=${ext}`,
    '--enable-unsafe-extension-debugging',
  ],
});

const workers = () => ctx.serviceWorkers();
let sw = workers()[0] ?? await ctx.waitForEvent('serviceworker', { timeout: 20000 });

// The registration is dynamic and happens at worker start. Give it a moment, then load
// the page — a page loaded before registration would prove nothing about re-injection.
await new Promise(r => setTimeout(r, 1500));
const page = await ctx.newPage();
await page.goto(`http://localhost:${port}/`);
await page.waitForTimeout(1000);

const tabId = await sw.evaluate(async () => (await chrome.tabs.query({ url: 'http://localhost/*' }))[0].id);

/** Reads the guard in the ISOLATED world — the same world a content script lands in. */
async function guard(worker) {
  try {
    const [res] = await worker.evaluate(async id => chrome.scripting.executeScript({
      target: { tabId: id },
      func: () => window.__viblyAiSensor ?? null,
    }), tabId);
    return res?.result ?? null;
  } catch (e) {
    return `ERROR: ${e?.message ?? e}`;
  }
}

// ------------------------------------------------------------ before the reload

const before = await guard(sw);
console.log(`before the reload: window.__viblyAiSensor = ${before}`);
if (before !== true) {
  problems.push('the sensor was not in the tab to begin with — the probe measures nothing');
}

// ------------------------------------------------------------ reload the extension

const markerBefore = await sw.evaluate(() => chrome.storage.session.get('vibly/sensor-reinjected'));
console.log('the marker BEFORE the reload:', JSON.stringify(markerBefore));

// Attach before the reload: the pass we want to watch runs at the top of the new
// worker, so a listener added after it appears is already too late for the first lines.
ctx.on('serviceworker', w => w.on('console', m => console.log('  [sw]', m.text())));

const previous = sw;
const extId = new URL(sw.url()).host;
await sw.evaluate(() => chrome.runtime.reload()).catch(() => {});
await page.waitForTimeout(1000);
await (await ctx.browser().newBrowserCDPSession()).send('Extensions.loadUnpacked', { path: ext });

for (let i = 0; i < 20; i++) {
  await page.waitForTimeout(500);
  sw = workers().find(w => w !== previous);
  if (sw) break;
  if (i === 10) await (await ctx.newPage()).goto(`chrome-extension://${extId}/src/ui/popup.html`).catch(() => {});
}
if (!sw) {
  console.error('no new service worker after the reload — cannot measure');
  await ctx.close(); server.close();
  process.exit(1);
}

// How soon does the new worker see the tab at all? `reinjectSensor` runs at the top of
// the worker and asks `listAiTabs()` once. If the answer is empty at that moment the
// pass finds nothing to repair — and if it has already spent its once-per-load marker,
// it never looks again.
const firstSight = await sw.evaluate(() => viblyTabs()).catch(e => ({ error: String(e) }));
console.log(`the new worker sees ${firstSight?.tabs?.length ?? '?'} AI tab(s) immediately after start`);

// ------------------------------------------------------------ does it heal by itself?

// The question the fix has to answer. `reinjectSensor` runs on `runtime.onInstalled`,
// so nobody here injects anything — we wait and see whether the tab gets a live sensor
// back on its own.
let healed = false;
for (let i = 0; i < 30; i++) {
  if (await guard(sw) === true) { healed = true; break; }
  await page.waitForTimeout(500);
}
console.log(`self-healed after the reload: ${healed}`);
if (!healed) {
  problems.push('the tab still has no live sensor after the reload — the orphan is left in place');
}

// ------------------------------------------------------------ the diagnostic ladder

// Only interesting when the above fails, and then it separates two very different
// causes: an injection that is impossible (the guard from the orphan blocks it, i.e.
// the isolated world survived) from one that simply never happened (onInstalled did
// not fire, or `listAiTabs` did not see the tab).
if (!healed) {
  await sw.evaluate(async id => chrome.scripting.executeScript({
    target: { tabId: id },
    files: ['src/content/ai-sensor.js'],
  }), tabId).catch(e => problems.push(`the injection itself threw: ${e?.message ?? e}`));
  await page.waitForTimeout(500);

  const forced = await guard(sw) === true;
  console.log(`  after an injection by hand: ${forced}`);

  // Which tabs does the worker itself think are AI surfaces? If the list is empty the
  // trigger fired against nothing, and the fault is in the lookup rather than in the
  // injection. `viblyTabs` is `listAiTabs`, the very call `reinjectSensor` walks.
  const seen = await sw.evaluate(() => viblyTabs()).catch(e => ({ error: String(e) }));
  console.log('  viblyTabs() says:', JSON.stringify(seen));

  // The once-per-load marker. Set = the pass ran and found nothing to do; absent = it
  // never ran, or threw before it got that far.
  const marker = await sw.evaluate(() => chrome.storage.session.get('vibly/sensor-reinjected'))
    .catch(e => ({ error: String(e) }));
  console.log('  the once-per-load marker:', JSON.stringify(marker));
  problems.push(forced
    ? 'injection works by hand, so nothing triggered it — look at onInstalled and listAiTabs'
    : 'injection does not take even by hand — the isolated world survived the reload, and '
      + '`if (window.__viblyAiSensor) return` blocks the new instance');
}

await ctx.close();
server.close();

if (problems.length) {
  console.error('\nFEL:');
  for (const p of problems) console.error(' -', p);
  process.exit(1);
}
console.log('\nOK — an open AI tab gets a live sensor back by itself after the extension is updated');
