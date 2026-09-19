/**
 * Checks that a measured answer container beats the network headers to the duck.
 *
 * THE FAULT, reported 2026-08-29 from a real session on claude.ai: under
 * `duckAt: on-response-start` the music went down the moment Claude started a web search
 * and stayed down through the whole search. The requirement is the one Code and Cowork
 * already got — while the model works, the volume stays up; it may only come down for
 * the answer.
 *
 * Measured with tools/inspect-ai-provider.js over three turns, then again with a probe
 * mirroring `grewInside` branch for branch. The search turn, from Enter:
 *
 *     +25 ms    POST .../completion goes out
 *     +329 ms   the stop button appears
 *     +1293 ms  RESPONSE HEADERS          <- where Viblyy ducked
 *     +2844 ms  the tool row grows        <- the web search
 *     +7297 ms  the first character of the answer
 *
 * Six seconds of quiet for a search nobody was reading. The two other turns in the same
 * capture lagged by 1939 ms and 228 ms: the fault scales with how much work the turn
 * does, which is why it looked like "it happens when Claude does something".
 *
 * WHY THE REGISTRY FIELD ALONE WAS NOT THE FIX, and the reason this file exists. Until
 * now every provider carrying `dom.answerText` had no network pattern and every provider
 * with a network pattern had no `answerText` — the two had never met, so the code had no
 * rule for it and `onResponseBegan` fired regardless. Adding the selector to claude
 * without the rule below changes nothing at all: the headers still win, by four to
 * twenty seconds.
 *
 * THE SECOND HALF IS `responded`, and it is the half that is easy to get wrong. That
 * flag is what `noteDomWriting` reads to see whether this turn's answer is already
 * spoken for. Book it on the headers — which is what the code did — and the answer
 * container arrives six seconds later to find the turn taken, and then NOTHING ducks for
 * the whole turn. Deferring without also leaving the flag alone is not a partial fix; it
 * is a worse bug than the one being fixed, and case 3 holds it.
 *
 * THE THIRD HALF IS THE END OF THE TURN. Handing the duck to a selector buys the
 * behaviour and pays with a way to fail in silence: if the selector rots, nothing
 * announces the answer and under this mode nothing else ever would — the music simply
 * stays up for the life of the tab. That is the shape that took Cowork down on
 * 2026-08-26 while the console went on printing `sent: enter`. So a turn deferred to the
 * text that ends without the text speaking ducks at the end, degrading to
 * `on-response-end` rather than to silence.
 *
 *   node tools/verify-answer-outranks-network.mjs
 */

import { readFileSync } from 'node:fs';

const problems = [];
const url = p => new URL(p, import.meta.url);
const manifest = JSON.parse(readFileSync(url('../extension/manifest.json'), 'utf8'));
const registry = JSON.parse(readFileSync(url('../extension/src/registry/providers.json'), 'utf8'));

// ------------------------------------------------------------ the browser

const AI = { id: 11, url: 'https://chatgpt.com/c/x', active: true, audible: false };
/*
  The control for case 3 is a provider that has a network pattern and NO measured answer
  container, so the headers are still the best signal it has. It is chosen from the
  registry rather than named, because the named one keeps getting fixed: this was chatgpt
  until 2026-09-01, when chatgpt gained a container of its own and the case began failing
  for the best possible reason. Each candidate carries the two URLs the harness needs.
*/
const CONTROL_CANDIDATES = [
  {
    id: 'perplexity',
    url: 'https://www.perplexity.ai/search/x',
    completion: 'https://www.perplexity.ai/rest/sse/perplexity_ask',
  },
  {
    id: 'gemini',
    url: 'https://gemini.google.com/app/x',
    completion: 'https://gemini.google.com/_/BardChatUi/data/assistant.lamda.BardFrontendService/StreamGenerate',
  },
];

const headersOnly = CONTROL_CANDIDATES.find(c => {
  const p = (registry.ai ?? []).find(x => x.id === c.id);
  return p && p.network?.length && !p.dom?.answerText;
});

const GPT = { id: 13, url: headersOnly?.url ?? 'https://www.perplexity.ai/search/x', active: false, audible: false };
const MUSIC = { id: 21, url: 'https://open.spotify.com/x', active: false, audible: true };

const AI_COMPLETION = 'https://chatgpt.com/backend-api/f/conversation';
const GPT_COMPLETION = headersOnly?.completion ?? 'https://www.perplexity.ai/rest/sse/perplexity_ask';

const openTabs = [AI, GPT, MUSIC];
const commands = [];

const local = new Map();
const session = new Map();

function area(store) {
  return {
    async get(key) {
      if (key == null) return Object.fromEntries(store);
      const out = {};
      for (const k of [].concat(key)) if (store.has(k)) out[k] = store.get(k);
      return out;
    },
    async set(items) { for (const [k, v] of Object.entries(items)) store.set(k, v); },
    async remove(key) { for (const k of [].concat(key)) store.delete(k); },
    onChanged: { addListener() {} },
  };
}

const messageListeners = [];
const web = { start: [], responded: [], end: [] };

function autoStub(name) {
  return new Proxy(() => undefined, {
    get(_t, prop) {
      if (prop === 'then') return undefined;
      if (prop === 'addListener') return () => {};
      return autoStub(`${name}.${String(prop)}`);
    },
    apply() { return autoStub(`${name}()`); },
  });
}
const ns = (name, obj) => new Proxy(obj, {
  get: (t, prop) => (prop in t ? t[prop] : autoStub(`${name}.${String(prop)}`)),
});

globalThis.chrome = new Proxy({
  storage: ns('storage', { local: area(local), session: area(session) }),
  runtime: ns('runtime', {
    id: 'vibly-test',
    getURL: p => url(`../extension/${p}`).href,
    getManifest: () => manifest,
    onMessage: { addListener: l => messageListeners.push(l) },
    lastError: null,
  }),
  permissions: ns('permissions', {
    getAll: async () => ({ origins: manifest.host_permissions, permissions: [] }),
    contains: async () => false,
  }),
  scripting: ns('scripting', {
    getRegisteredContentScripts: async () => [],
    registerContentScripts: async () => {},
    unregisterContentScripts: async () => {},
    executeScript: async () => [],
  }),
  webRequest: ns('webRequest', {
    onBeforeRequest: { addListener: l => web.start.push(l) },
    onResponseStarted: { addListener: l => web.responded.push(l) },
    onCompleted: { addListener: l => web.end.push(l) },
    onErrorOccurred: { addListener: () => {} },
  }),
  tabs: ns('tabs', {
    query: async q => {
      let out = [...openTabs];
      if (q?.audible) out = out.filter(t => t.audible);
      if (q?.active) out = out.filter(t => t.active);
      return out;
    },
    get: async id => {
      const tab = openTabs.find(t => t.id === id);
      if (!tab) throw new Error('no such tab');
      return tab;
    },
    sendMessage: async (tabId, msg) => {
      if (msg?.channel === 'vibly/music-cmd') commands.push({ tabId, cmd: msg.cmd });
      return { ok: true, affected: 1 };
    },
  }),
}, { get: (t, p) => (p in t ? t[p] : autoStub(String(p))) });

globalThis.fetch = async u => {
  if (!String(u).startsWith('file:')) throw new Error('network disabled in the test');
  return { ok: true, json: async () => JSON.parse(readFileSync(new URL(u), 'utf8')) };
};

await import('../extension/src/background/index.js');
const detector = await import('../extension/src/background/ai-detector.js');

const wait = ms => new Promise(r => setTimeout(r, ms));
const control = (cmd, extra = {}) => new Promise(resolve => {
  for (const l of messageListeners) l({ channel: 'vibly/control', cmd, ...extra }, { id: 'vibly-test', url: chrome.runtime.getURL('src/ui/popup.html') }, resolve);
});

let reqId = 0;
const reset = () => { commands.length = 0; };
const shape = () => commands.filter(c => c.cmd === 'duck' || c.cmd === 'restore')
  .map(c => c.cmd).join(' → ') || '(nothing)';

function requestOut(tab, target) {
  const details = { tabId: tab.id, requestId: `r${++reqId}`, url: target };
  for (const l of web.start) l(details);
  return details;
}
const responseBegins = d => { for (const l of web.responded) l(d); };
const requestDone = d => { for (const l of web.end) l(d); };

await wait(120);
await control('settings', { patch: { enabled: true, duckAt: 'on-response-start' } });
await wait(60);

// ============================================================ 0: the premise

/*
  claude was the first provider to carry both, and stopped on 2026-09-19 when its chat
  left the completion endpoint for the stop button. chatgpt has carried both since
  2026-09-01 and stands in. If that ever stops being true the rule
  under test has nothing to bite on, and this file would go on passing while doing
  nothing — so the premise is asserted rather than assumed.
*/
const subject = registry.ai.find(p => p.id === 'chatgpt');
if (!(subject?.network?.length && subject?.dom?.answerText)) {
  problems.push('chatgpt no longer carries both a network pattern and a measured dom.answerText — this file tests nothing');
}

// ============================================================ 1: the headers stay quiet

/*
  The whole report, in four lines. Send, headers, and then a long silence standing in
  for the web search. Nothing may go down in it.
*/
reset();
const t1 = requestOut(AI, AI_COMPLETION);
await wait(120);
responseBegins(t1);
await wait(400);

if (shape() !== 'restore') {
  problems.push(`the headers still moved the music on chatgpt: expected restore alone, got ${shape()}`);
}

// ============================================================ 2: the text takes it down

/*
  The answer container finally speaks, six seconds in on the real page. This is the moment
  the duck belongs to, and reaching it at all is what `responded` decides.
*/
await detector.noteDomWriting(AI.id, 'chatgpt');
await wait(200);

if (shape() !== 'restore → duck') {
  problems.push(`the answer container did not take the music down: expected restore → duck, got ${shape()}`);
}

requestDone(t1);
await wait(1500);                                    // past GRACE_MS

if (shape() !== 'restore → duck') {
  problems.push(`the end of the turn moved the music after the answer had already ducked: ${shape()}`);
}

// ============================================================ 3: a provider without one

/*
  A provider without a measured container: the headers are the best thing it has and must
  go on ducking. A fix that quietened every provider would have been a regression dressed
  as a fix.

  If every provider carrying a network pattern has since been measured, this case has
  nothing left to assert. It says so and skips, rather than passing on an empty room —
  a green line for a case that ran no assertion is worse than no line at all.
*/
if (!headersOnly) {
  console.log('case 3 skipped: every provider with a network pattern now has dom.answerText');
} else {
/*
  Rule 5 first: only the tab you are looking at may touch the music. Without the switch
  the claude tab still holds control and the control tab is ignored for a reason that has
  nothing to do with what is being tested — the test would pass on the wrong grounds.
*/
reset();
AI.active = false;
GPT.active = true;

const t3 = requestOut(GPT, GPT_COMPLETION);
await wait(120);
responseBegins(t3);
await wait(400);

if (shape() !== 'restore → duck') {
  problems.push(`${headersOnly.id} stopped ducking on the headers it has nothing better than: got ${shape()}`);
}
requestDone(t3);
await wait(1500);

}

AI.active = true;
GPT.active = false;

// ============================================================ 4: the selector rots

/*
  The turn runs to its end and the answer container never speaks — which on the real page
  means the class was renamed. The music must come down at the end of the turn rather
  than never, so the mode degrades to `on-response-end` instead of to silence.
*/
reset();
const t4 = requestOut(AI, AI_COMPLETION);
await wait(120);
responseBegins(t4);
await wait(300);
requestDone(t4);
await wait(1500);

if (shape() !== 'restore → duck') {
  problems.push(`a turn whose answer never announced itself left the music up: expected ` +
                `restore → duck at the end of the turn, got ${shape()}`);
}

// ============================================================ report

if (problems.length) {
  console.error('verify-answer-outranks-network: FAIL');
  for (const p of problems) console.error(`  - ${p}`);
  process.exit(1);
}
console.log('verify-answer-outranks-network: ok');
process.exit(0);
