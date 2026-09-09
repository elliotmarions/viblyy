/**
 * The sensor must notice when the tab moves under it.
 *
 * claude.ai serves three providers from one origin, and which one applies is decided by
 * the path: /cowork is `cowork`, /code is `claude-code`, everything else falls through to
 * the broad `claude` entry. The sensor asks for its configuration ONCE, at injection, and
 * the worker's push is the only thing that ever corrected it afterwards.
 *
 * That push does not arrive on this route. Reported 2026-09-09 from a real session, with
 * the whole of the tab's console as evidence:
 *
 *   [Vibly/sensor] active on /new (claude) — composer: div[data-testid="chat-input"]
 *   [Vibly/sensor] sent: enter
 *   [Vibly/sensor] the answer is being written (173 chars past 160)
 *
 * The session had moved to /cowork/cse_… by the second line — claude.ai creates the
 * session and routes to it without loading a document. There is no `tab switched service`
 * line anywhere in that console, so no push was ever received, and one reload of the same
 * tab announced `active on /cowork/… (cowork)` with the tier 2 line beside it.
 *
 * WHY THE PUSH CANNOT BE THE FIX HERE. `tabs.onUpdated` drops every url change carrying
 * `status`, and index.js records the measurement that guard was built on: on claude.ai
 * every reachable url change carries `status: "loading"`, so the page was assumed to be
 * reloading and the injection assumed to handle identity. On this route it does not
 * reload — and verify-provider-identity.mjs asserts that a `status` event pushes nothing,
 * because pushing on top of a real load was its own bug once. Both are right. The gap is
 * between them.
 *
 * So the sensor watches for itself. It is the one party that always knows where it is:
 * `location.pathname` is read from the page rather than reported by an event, and it
 * cannot be raced by an asynchronous lookup resolving out of order.
 *
 * The second assertion is the one that keeps the first honest. An answer being written
 * mutates the DOM continuously, and a watcher that re-asked on every mutation would flood
 * the worker for the length of every turn.
 *
 *   node tools/verify-sensor-follows-navigation.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const url = p => new URL(p, import.meta.url);
const problems = [];
const wait = ms => new Promise(r => setTimeout(r, ms));

// The two entries the reported session moved between. Only the fields the sensor reads.
const CLAUDE = {
  id: 'claude',
  completion: 'network',
  dom: { stopButton: 'button[aria-label="Stop response"]', input: 'div[data-testid="chat-input"]', answerText: '.standard-markdown', answerMinChars: 160 },
};
const COWORK = {
  id: 'cowork',
  completion: 'dom',
  dom: { stopButton: 'button[aria-label="Stop response"]', input: 'div[data-testid="chat-input"]', answerText: '.standard-markdown', answerMinChars: 320, answerBlockChars: 445 },
};

/** The worker answers from the TAB's url, so the stub answers from the path. */
const configForPath = path => (path.startsWith('/cowork') ? COWORK : CLAUDE);

const asked = [];          // one entry per vibly/ai-config request, with the path it carried
const observers = [];      // every MutationObserver callback the sensor registered

const location = { origin: 'https://claude.ai', pathname: '/new', href: 'https://claude.ai/new' };

const context = {
  console: { log() {}, warn() {} },
  setTimeout,
  clearTimeout,
  location,
  document: {
    addEventListener() {},
    removeEventListener() {},
    querySelector: () => null,
    documentElement: {},
  },
  MutationObserver: class {
    constructor(cb) { observers.push(cb); }
    observe() {}
    disconnect() {}
  },
  chrome: {
    runtime: {
      id: 'vibly-test',
      lastError: null,
      sendMessage(msg, cb) {
        if (msg?.channel === 'vibly/ai-config') {
          asked.push(location.pathname);
          cb?.(configForPath(location.pathname));
        }
      },
      onMessage: { addListener() {} },
    },
  },
};
context.window = context;
vm.createContext(context);
vm.runInContext(readFileSync(url('../extension/src/content/ai-sensor.js'), 'utf8'), context);

await wait(50);

if (asked.length !== 1 || asked[0] !== '/new') {
  problems.push(`the sensor asked ${JSON.stringify(asked)} at injection, expected exactly ["/new"]`);
}

const fire = () => { for (const cb of [...observers]) cb([], null); };

// ---------------------------------------------------------------- 1: the page is busy, the tab has not moved

/*
  An answer being written, before any navigation. Nothing has changed about where the tab
  is, so nothing may be asked again.
*/
const beforeIdleMutations = asked.length;
fire(); fire(); fire();
await wait(50);

if (asked.length !== beforeIdleMutations) {
  problems.push(
    `mutations on a tab that never moved asked for configuration ${asked.length - beforeIdleMutations} ` +
    'more time(s) — a turn would flood the worker');
}

// ---------------------------------------------------------------- 2: the reported navigation

/*
  /new becomes /cowork/cse_… with no document load. The next DOM change is the sensor's
  chance to notice, and it is the only chance it gets for the life of the tab.
*/
location.pathname = '/cowork/cse_01Va8UZq5wyat1sUvgPJ95dA';
location.href = `${location.origin}${location.pathname}`;

fire();
await wait(80);

if (asked.length < 2) {
  problems.push(
    'the tab moved from /new to /cowork and the sensor never asked again — it keeps ' +
    "claude's thresholds on a cowork page for the life of the tab");
} else if (asked.at(-1) !== location.pathname) {
  problems.push(`the sensor asked for ${JSON.stringify(asked.at(-1))}, not the path the tab is now on`);
}

// ---------------------------------------------------------------- 3: and it settles

/*
  Having moved once, it must go quiet again. A watcher that re-asks while the path stays
  put is the flood from case 1 arriving one navigation later.
*/
const afterMove = asked.length;
fire(); fire();
await wait(50);

if (asked.length !== afterMove) {
  problems.push(`the sensor kept asking after it had arrived (${asked.length - afterMove} extra) — it is not comparing, it is polling`);
}

// ---------------------------------------------------------------- outcome

if (problems.length) {
  for (const p of problems) console.error(`FAIL: ${p}`);
  process.exit(1);
}
console.log('OK — the sensor follows the tab across a client-side navigation, and only then');
process.exit(0);
