// The Viblyy Desktop switch in the extension's settings, on each system the app runs on
// (2026-09-29, when the Mac app got the link). The switch shows only where there is an app to
// link with, and each way the link can be missing is explained in that system's own words:
// a Mac has no Start menu, and Windows has no Applications folder.
//
//   node tools/verify-desktop-systems.mjs
//
// Read from the source, since options.js runs against the page as it loads.

import { readFileSync } from 'node:fs';

const source = readFileSync(new URL('../extension/src/ui/options.js', import.meta.url), 'utf8');
let failed = 0;
function check(ok, what) {
  console.log(`${ok ? 'ok  ' : 'FAIL'} ${what}`);
  if (!ok) failed++;
}

function literal(name) {
  const start = source.indexOf(`const ${name} = {`);
  if (start < 0) return null;
  let depth = 0;
  for (let i = source.indexOf('{', start); i < source.length; i++) {
    if (source[i] === '{') depth++;
    if (source[i] === '}' && --depth === 0) return Function(`return (${source.slice(source.indexOf('{', start), i + 1)});`)();
  }
  return null;
}

const help = literal('DESKTOP_HELP');
const steps = literal('DESKTOP_STEPS');
check(help && steps, 'DESKTOP_HELP and DESKTOP_STEPS are in options.js');

// The systems as chrome.runtime.getPlatformInfo names them.
const systems = ['win', 'mac'];
check(steps && JSON.stringify(Object.keys(steps)) === JSON.stringify(systems), `steps are given for exactly ${systems.join(' and ')}`);

// Every "on, but" line has its steps on every system, and nothing else does.
const missing = Object.keys(help ?? {}).filter(k => k.startsWith('not-') || k === 'failed');
for (const os of systems) {
  const given = Object.keys(steps?.[os] ?? {}).sort();
  check(JSON.stringify(given) === JSON.stringify([...missing].sort()), `${os}: steps for ${missing.join(', ')}`);
}

const words = {
  win: /Applications|menu bar|Finder/,
  mac: /Start menu|viblyy\.exe|by the clock|viblyy\.com\/windows/,
};
for (const os of systems) {
  const text = Object.values(steps?.[os] ?? {}).flat().join(' ');
  check(!words[os].test(text), `${os}: no steps in the other system's words`);
}

// The switch is shown on those systems, and hidden elsewhere (Linux, ChromeOS).
check(/if \(!DESKTOP_SYSTEMS\.includes\(os\)\) return;/.test(source), 'the switch is shown only where Viblyy Desktop runs');
check(/DESKTOP_STEPS\[os\]\[error\]/.test(source), 'the steps shown are the system\'s own');
check(!/os !== 'win'/.test(source), 'no Windows-only gate is left');

if (failed) {
  console.error(`\n${failed} failed`);
  process.exit(1);
}
console.log('\nall good');
