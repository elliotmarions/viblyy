// The file the Mac app asks once a day whether a newer Viblyy is out (desktop/Viblyy.Core/
// Updates.cs): site/mac/latest.json, served as https://viblyy.com/mac/latest.json.
//
//   node tools/verify-mac-update-feed.mjs
//
// It must read the way Updates.Parse reads it, or every Mac app quietly stops hearing about
// new versions: an object with a three-part version and a link on viblyy.com. And it must
// never name a version newer than the one the repository builds, or every copy would be told
// to download something that is not there yet. Raise it when a version is out, not before.

import { readFileSync } from 'node:fs';

const root = new URL('..', import.meta.url);
let failed = 0;
function check(ok, what) {
  console.log(`${ok ? 'ok  ' : 'FAIL'} ${what}`);
  if (!ok) failed++;
}

let feed = null;
try {
  feed = JSON.parse(readFileSync(new URL('site/mac/latest.json', root), 'utf8'));
} catch (e) {
  check(false, `site/mac/latest.json is JSON (${e.message})`);
}

check(feed && typeof feed === 'object' && !Array.isArray(feed), 'the file is one object');
check(feed && JSON.stringify(Object.keys(feed).sort()) === '["url","version"]', 'it holds a version and a url, nothing else');
check(/^\d+\.\d+\.\d+$/.test(feed?.version ?? ''), `the version has three parts (${feed?.version})`);
check(typeof feed?.url === 'string' && feed.url.startsWith('https://viblyy.com/'), `the link is on viblyy.com (${feed?.url})`);

const project = readFileSync(new URL('desktop/Viblyy.Mac/Viblyy.Mac.csproj', root), 'utf8');
const built = project.match(/<Version>(\d+\.\d+\.\d+)<\/Version>/)?.[1];
const parts = v => v.split('.').map(Number);
const notNewer = (a, b) => {
  for (let i = 0; i < 3; i++) if (a[i] !== b[i]) return a[i] < b[i];
  return true;
};
check(built && feed?.version && notNewer(parts(feed.version), parts(built)),
  `the version out (${feed?.version}) is not newer than the one built (${built})`);

if (failed) {
  console.error(`\n${failed} failed`);
  process.exit(1);
}
console.log('\nall good');
