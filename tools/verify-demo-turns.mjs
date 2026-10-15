// The demo on the sign-in and the welcome of both desktop apps is viblyy.com's own
// (site/index.html, "demo window"; the apps' DemoStage): the same two questions and answers,
// at the same pace, and the same way to the extension.
//
//   node tools/verify-demo-turns.mjs
//
// The site holds them in its page and the apps in desktop/Viblyy.Core (WindowText.DemoTurns,
// DemoLoop). Nothing but this keeps the two alike: change a word or a pause on the site and
// the apps go on playing the old one, saying they show the site's.

import { readFileSync } from 'node:fs';

const root = new URL('..', import.meta.url);
let failed = 0;
function check(ok, what) {
  console.log(`${ok ? 'ok  ' : 'FAIL'} ${what}`);
  if (!ok) failed++;
}

const site = readFileSync(new URL('site/index.html', root), 'utf8');
const text = readFileSync(new URL('desktop/Viblyy.Core/WindowText.cs', root), 'utf8');
const loop = readFileSync(new URL('desktop/Viblyy.Core/DemoLoop.cs', root), 'utf8');

// ---- the turns: q and a on the site, a pair of strings in the app
const siteTurns = [...site.matchAll(/q:\s*"((?:[^"\\]|\\.)*)",\s*a:\s*"((?:[^"\\]|\\.)*)"/g)].map(m => [m[1], m[2]]);
const block = text.match(/DemoTurns\s*=\s*\[([\s\S]*?)\];/)?.[1] ?? '';
const appTurns = [...block.matchAll(/\("((?:[^"\\]|\\.)*)",\s*"((?:[^"\\]|\\.)*)"\)/g)].map(m => [m[1], m[2]]);

check(siteTurns.length >= 2, `the site has its turns (${siteTurns.length})`);
check(appTurns.length === siteTurns.length, `the apps have as many (${appTurns.length})`);
siteTurns.forEach(([q, a], i) => {
  check(appTurns[i]?.[0] === q, `turn ${i + 1}: the question is the site's`);
  check(appTurns[i]?.[1] === a, `turn ${i + 1}: the answer is the site's`);
});

// ---- what the window and the player say
const said = name => text.match(new RegExp(`const string ${name} = "([^"]*)"`))?.[1];
check(site.includes(`data-placeholder="${said('DemoReply')}"`), `the field asks as the site's does ("${said('DemoReply')}")`);
check(site.includes(`<strong>${said('DemoTrack')}</strong><span>${said('DemoTrackKind')}</span>`), `the player plays what the site's does ("${said('DemoTrack')}")`);
check(site.includes(`'${said('DemoPlaying')}'`) && site.includes(`'${said('DemoDown')}'`), `the readout says what the site's does ("${said('DemoPlaying')}", "${said('DemoDown')}")`);
check(site.includes(`<span id="host">${said('DemoHost')}</span>`), `the address is the site's ("${said('DemoHost')}")`);

// ---- the pace: the site's sleeps, in the order its loop takes them
const pace = name => Number(loop.match(new RegExp(`\\b${name} = (\\d+)`))?.[1]);
const sleeps = [...site.matchAll(/await sleep\(([\d.]+)(?: \+ Math\.random\(\) \* ([\d.]+))?, id\)/g)].map(m => [Number(m[1]), Number(m[2] ?? 0)]);
const [hold, letter, beforeSend, thinking, word, beforeDown, reading] = sleeps;
check(sleeps.length === 7, `the site's loop sleeps seven times (${sleeps.length})`);
check(hold?.[0] === pace('Hold'), `the first look (${pace('Hold')} ms)`);
check(letter?.[0] === pace('PerLetter'), `a letter of the question (${pace('PerLetter')} ms)`);
check(beforeSend?.[0] === pace('BeforeSend'), `the pause before it is sent (${pace('BeforeSend')} ms)`);
check(thinking?.[0] === pace('Thinking'), `the dots before the first word (${pace('Thinking')} ms)`);
check(word && word[0] + word[1] / 2 === pace('PerWord'), `a word of the answer: the middle of the site's lot (${pace('PerWord')} ms)`);
check(beforeDown?.[0] === pace('BeforeDown'), `the pause before the music steps back (${pace('BeforeDown')} ms)`);
check(reading?.[0] === pace('Reading'), `the reading (${pace('Reading')} ms)`);

// ---- the way to the extension
const url = said('ExtensionUrl');
check(typeof url === 'string' && site.includes(`href="${url}"`), `the button opens the page the site links to (${url})`);

if (failed) {
  console.error(`\n${failed} failed`);
  process.exit(1);
}
console.log('\nall good');
