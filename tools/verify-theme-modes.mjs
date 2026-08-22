/**
 * Flow — prövar att de tre ljuslägena hänger ihop i theme.css.
 *
 * Varför det behöver en egen kontroll: ett uttryckligt val kräver att den mörka
 * paletten står på TVÅ ställen — en gång bakom `prefers-color-scheme` för
 * systemläget, en gång bakom `[data-theme="dark"]` för det manuella valet. CSS har
 * ingen väg att skriva den en gång och använda den på båda, och två kopior glider
 * isär. En färg som bara rättas på ett ställe är osynlig tills någon byter läge,
 * och då ser felet ut som "temat är trasigt" i stället för "en rad saknas".
 *
 * Provet fångar också det som faktiskt fanns i filen före 2026-08-22: en färg vars
 * ENDA definition satt inuti en media-fråga. Så länge lägena bara följde systemet
 * fungerade det; i samma stund ett manuellt val fanns hade greppet i strömbrytaren
 * blivit vitt på vit grund. Regeln är därför att varje färg ska komma ur en token
 * som är definierad i basblocket.
 *
 *   node tools/verify-theme-modes.mjs
 */

import { readFileSync } from 'node:fs';

const css = readFileSync(new URL('../extension/src/ui/theme.css', import.meta.url), 'utf8');
const problems = [];

// ---------------------------------------------------------------- 1. tre lägen

const harSystem = /@media\s*\(prefers-color-scheme:\s*dark\)\s*\{\s*:root:not\(\[data-theme="light"\]\)/.test(css);
const harMorkt = /:root\[data-theme="dark"\]\s*\{/.test(css);

if (!harSystem) {
  problems.push('systemläget saknar spärren :root:not([data-theme="light"]) — ' +
                'ett uttryckligt ljust val skulle förlora mot ett mörkt system');
}
if (!harMorkt) {
  problems.push(':root[data-theme="dark"] saknas — ett uttryckligt mörkt val ' +
                'skulle inte gälla på ett ljust system');
}

// ---------------------------------------------------------------- 2. samma palett

/** Tokenraderna ur ett block, normaliserade så indrag inte räknas som skillnad. */
function tokens(block) {
  return (block.match(/--[a-z0-9-]+\s*:\s*[^;]+;/gi) ?? [])
    .map(rad => rad.replace(/\s+/g, ' ').trim());
}

const märkt = css.match(/DARK-BLOCK-START([\s\S]*?)DARK-BLOCK-SLUT/);
if (!märkt) {
  problems.push('markörerna DARK-BLOCK-START/SLUT saknas — provet kan inte hitta paletterna');
} else {
  const [system, manuellt] = märkt[1].split(/:root\[data-theme="dark"\]/);
  if (!manuellt) {
    problems.push('hittade bara ett mörkt block mellan markörerna');
  } else {
    const a = tokens(system);
    const b = tokens(manuellt);

    if (!a.length) problems.push('systemets mörka block innehåller inga tokens');

    const bara = (x, y) => x.filter(t => !y.includes(t));
    const iSystem = bara(a, b);
    const iManuellt = bara(b, a);

    for (const t of iSystem) problems.push(`finns bara i systemets mörka block: ${t}`);
    for (const t of iManuellt) problems.push(`finns bara i det manuella mörka blocket: ${t}`);
  }
}

// ---------------------------------------------------------------- 3. inga lösa färger

/*
  Varje färg ska komma ur en token. En literal utanför tokenblocken gäller i båda
  lägena, och den som ser rätt ut i det ena ser fel ut i det andra — det var precis
  vad greppet i strömbrytaren gjorde.

  Undantagen är medvetna: #fff på en fylld indigoknapp ger 6,3:1 i båda lägena, och
  svart med alfa är skugga, inte färg.
*/
// Kommentarerna rensas ur HELA texten först. Rad för rad räcker inte: en
// blockkommentar spänner över flera rader, och en färg som nämns i prosa
// — som märkets #4F46E5 i filhuvudet — hade då lästs som kod.
const kropp = css.replace(/\/\*[\s\S]*?\*\//g, '');

// En rad som DEFINIERAR en token är tokenlagret, oavsett var i filen den står.
// Det är färger i vanliga egenskaper som är felet: `background: #94a0b8` gäller i
// båda lägena och kan bara se rätt ut i ett av dem.
const ÄR_TOKEN = /^\s*--[a-z0-9-]+\s*:/i;
const OK_LITERALER = /#fff\b|#ffffff\b|rgb\(0 0 0/i;

for (const rad of kropp.split('\n')) {
  if (ÄR_TOKEN.test(rad)) continue;
  if (!/#[0-9a-f]{3,8}\b/i.test(rad)) continue;
  if (OK_LITERALER.test(rad)) continue;
  problems.push(`färg utanför tokenlagret: ${rad.trim()}`);
}

// ---------------------------------------------------------------- 4. color-scheme

if (!/:root\s*\{[^}]*color-scheme:\s*light\s*;/.test(css)) {
  problems.push(':root saknar color-scheme: light — Chrome ritar då sina egna ' +
                'delar efter systemet även när användaren valt ljust');
}
const mörkaSchemas = (css.match(/color-scheme:\s*dark\s*;/g) ?? []).length;
if (mörkaSchemas < 2) {
  problems.push(`color-scheme: dark står ${mörkaSchemas} gång(er), väntat 2 — ` +
                'både systemläget och det manuella valet behöver den');
}

// ----------------------------------------------------------------

if (problems.length) {
  for (const p of problems) console.error(`FEL: ${p}`);
  process.exit(1);
}

console.log('OK — tre ljuslägen, och de två mörka paletterna är identiska');
console.log('     systemet stämplar ingenting; ett val vinner åt båda hållen');
console.log('     varje färg utanför tokenlagret är ett medvetet undantag');
