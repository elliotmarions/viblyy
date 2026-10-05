#!/usr/bin/env node
/**
 * Viblyy — does the registry still describe the AI services as they are TODAY?
 *
 * Every `verify-*` file compares the registry against a measurement somebody took once.
 * That is the right test for an edit and no test at all for the other half of the
 * problem: the services rebuild their pages whenever they like, and a fixture from
 * September agrees with a registry from September for ever. docs say it in the registry
 * itself — `button[class~="group/row"]` matched nothing on claude.ai for a week and
 * "nothing reported it, because nothing can: a selector that matches nothing looks
 * exactly like a turn that ran no tools".
 *
 * So this goes and looks. Once a day it opens each service in a real Chrome that is
 * signed in, sends one harmless message, and watches the turn with the registry's own
 * selectors and patterns:
 *
 *   dom.input        is the composer on the page before anything is typed
 *   dom.stopButton   does it match while the answer is written, and stop matching after
 *   dom.answerText   does text grow inside it
 *   network          does a request matching the pattern go out, past networkExclude
 *
 * When one of them fails, tools/inspect-ai-provider.js — injected into the same turn — has
 * already recorded what the page offered instead, so the report names the candidate
 * rather than only the absence.
 *
 * WHAT IT CANNOT SEE, stated rather than discovered: `abort` (nothing is stopped),
 * `waitingForYou` (nothing asks a question), thresholds like `answerMinChars`, and any
 * turn that searches, thinks or runs tools. It is one short turn per service. A green
 * run says the handles are still there, not that every shape of turn still works.
 *
 * NOT part of the `verify-*` suite and never run in CI. It needs accounts, and a hosted
 * runner has none — and should have none. It runs on a machine where someone has signed
 * in by hand, in a Chrome profile of its own:
 *
 *   node tools/canary-providers.mjs --login       once: opens the profile, sign in yourself
 *   node tools/canary-providers.mjs               the check
 *   node tools/canary-providers.mjs --only claude,chatgpt
 *   node tools/canary-providers.mjs --self-test   the driver against a local fake, no accounts
 *
 * The profile is separate from the everyday one on purpose. Chrome refuses remote
 * debugging on the default profile, and a check that types into pages should not be able
 * to reach anything but the tabs it opened.
 *
 * A BOT CHECK IS AN ANSWER, NOT AN OBSTACLE. Measured 2026-10-01 on the first real runs,
 * signed out, fresh profile: claude.ai put a verification page in front of the driven
 * Chrome on three runs of three and it did not clear in 48 seconds; perplexity did on two
 * of three and let the third through. Such a run is reported `unknown` and nothing here
 * tries to get past the check — it is the site saying it does not want a driven browser,
 * and a canary that argues with that is a different kind of tool. Signed in, one
 * run on 2026-10-02, claude.ai let the profile through; docs/canary.md has the rest.
 *
 * No dependencies. Chrome is driven over the DevTools protocol with Node's own WebSocket,
 * for the reason probe-extension-reload.mjs gives: playwright is not a dependency chain
 * this repo owns, and a check that has to run unattended every morning should not start
 * by failing to find it.
 *
 * NOTHING THE MODEL WROTE IS KEPT. The page probe counts characters and records times;
 * the inspection script's stream tails are never read out of the page. What reaches the
 * report is selectors, structural paths and URLs with their ids removed.
 *
 * Exit codes, the same three as check-published-registry.mjs:
 *   0  every checked service matched the registry
 *   1  at least one field no longer matches the page
 *   2  could not tell — signed out, a bot check, the message never went out
 */

import { spawn } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import http from 'node:http';
import { homedir, tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = dirname(dirname(fileURLToPath(import.meta.url)));
const REGISTRY = join(ROOT, 'extension', 'src', 'registry', 'providers.json');
const INSPECTOR = join(ROOT, 'tools', 'inspect-ai-provider.js');
// `captures/` is already in .gitignore, for the inspection script's reports.
const OUT = join(ROOT, 'captures', 'canary');

/**
 * Long enough that the answer is written rather than mounted, and that it clears
 * copilot's answerMinChars; plain prose, so it lands in paragraphs and not in a list or a
 * code block — `.prose p` on perplexity only sees paragraphs.
 */
const PROMPT = 'Write four short sentences about the colour blue.';

/**
 * Where each provider is opened, which the registry does not say — a match pattern is
 * not an address.
 *
 * A provider in the registry and not in here is reported, not ignored: a new entry that
 * nobody gave a start address would otherwise be unchecked for ever and look green.
 */
export const PLAN = {
  claude: { url: 'https://claude.ai/new', turn: true },
  chatgpt: { url: 'https://chatgpt.com/', turn: true },
  gemini: { url: 'https://gemini.google.com/app', turn: true },
  perplexity: { url: 'https://www.perplexity.ai/', turn: true },
  copilot: { url: 'https://copilot.microsoft.com/', turn: true },

  // A turn on Code starts a cloud session against a repository. That is not a harmless
  // message, so only the composer is checked and the report says the rest was not run.
  'claude-code': {
    url: 'https://claude.ai/code',
    turn: false,
    why: 'a turn here starts a cloud session; only the composer is checked',
  },

  cowork: {
    skip: 'claude.ai/cowork redirects to the chat since 2026-09-19, and the chat runs on the same interface — the claude entry measures it',
  },
};

// ------------------------------------------------------------ patterns and urls

/**
 * A Chrome match pattern as a regular expression.
 *
 * The port is allowed and ignored, which is Chrome's reading too — and what lets the
 * self-test serve its fake from whatever port it was given.
 */
export function patternToRegExp(pattern) {
  const m = /^(\*|https?):\/\/([^/]+)(\/.*)?$/.exec(String(pattern));
  if (!m) throw new Error(`not a match pattern: ${pattern}`);
  const esc = s => s.replace(/[.+?^${}()|[\]\\]/g, '\\$&').replace(/\*/g, '.*');
  const scheme = m[1] === '*' ? 'https?' : m[1];
  const host = m[2].startsWith('*.') ? `(?:[^/]+\\.)?${esc(m[2].slice(2))}` : esc(m[2]);
  return new RegExp(`^${scheme}://${host}(?::\\d+)?${esc(m[3] ?? '/')}$`);
}

const hits = (patterns, url) => (patterns ?? []).some(p => patternToRegExp(p).test(url.split('#')[0]));

/** The first provider whose `match` takes the url — the rule providerForTabUrl applies. */
export function providerFor(registry, url) {
  return (registry.ai ?? []).find(p => hits(p.match, url))?.id ?? null;
}

/** Does this request count as the provider's completion request? */
export function isCompletion(provider, url) {
  return hits(provider.network, url) && !hits(provider.networkExclude, url);
}

/**
 * A url with everything personal taken out: ids in the path become `<id>` and the query
 * is dropped. What is left is the shape a pattern is written from.
 */
export function scrub(url) {
  try {
    const u = new URL(url);
    const path = u.pathname.split('/').map(seg =>
      /[0-9a-f]{8}-[0-9a-f]{4}/i.test(seg) || /^[0-9a-f]{12,}$/i.test(seg)
        || (seg.length > 20 && /\d/.test(seg)) ? '<id>' : seg).join('/');
    return `${u.origin}${path}${u.search ? '?…' : ''}`;
  } catch { return '<unreadable url>'; }
}

// ------------------------------------------------------------ the verdict

/**
 * What an observation says about one registry entry. Pure, so
 * tools/verify-canary-verdict.mjs can hold it without a browser.
 *
 * THREE ANSWERS AND NOT TWO. `changed` means the page was reached, a turn ran, and a
 * field did not match it. `unknown` means the canary could not put the question — signed
 * out, a bot check, a message that never went out. Folding the second into the first
 * would report a rebuild every time a session expires, and a check that cries wolf on
 * Monday is not read on Tuesday.
 */
export function judge(provider, plan, obs) {
  const checks = [];
  const add = (field, status, detail, seen) =>
    checks.push({ field, status, detail, ...(seen?.length ? { seen } : {}) });

  const result = () => ({
    id: provider.id,
    status: checks.some(c => c.status === 'changed') ? 'changed'
      : checks.some(c => c.status === 'unknown') ? 'unknown'
        : checks.some(c => c.status === 'skipped') ? 'skipped' : 'ok',
    checks,
  });

  if (!plan) {
    add('plan', 'unknown', 'the registry has this provider and PLAN in canary-providers.mjs has no start address for it');
    return result();
  }
  if (plan.skip) { add('plan', 'skipped', plan.skip); return result(); }

  if (obs.error) { add('run', 'unknown', obs.error); return result(); }
  if (obs.challenge) { add('page', 'unknown', 'the site answered with a bot check instead of the page'); return result(); }
  if (obs.loginWall) { add('page', 'unknown', `not signed in — run with --login and sign in to ${new URL(plan.url).host}`); return result(); }
  if (obs.landedAs !== provider.id) {
    add('page', 'unknown', `opened ${plan.url} and landed on ${obs.landedUrl}, which the registry reads as ${obs.landedAs ?? 'no provider'}`);
    return result();
  }

  const dom = provider.dom ?? {};

  if (dom.input) {
    if (obs.composer?.error) add('dom.input', 'changed', `${dom.input} is not a selector the page accepts: ${obs.composer.error}`);
    else if (!obs.composer?.found) add('dom.input', 'changed', `${dom.input} matched nothing on the page`);
    else add('dom.input', 'ok', dom.input);
  }

  if (!plan.turn) {
    add('turn', 'not-run', plan.why ?? 'no turn is run on this provider');
    return result();
  }
  if (!obs.composer?.found) return result();

  const turn = obs.turn ?? {};
  if (!turn.typed) { add('turn', 'unknown', 'the composer was found and nothing could be typed into it'); return result(); }
  if (!turn.active) { add('turn', 'unknown', 'the message was typed and nothing followed — no answer, no request, no stop button'); return result(); }

  /*
    THE PAGE MOVED AND THE MESSAGE NEVER LEFT. Seen on chatgpt.com on the first signed-in
    run, 2026-10-02: the stop button came up and stayed, the prompt was still in the
    composer, no completion request went out and no answer was written. That read as
    three fields changed at once, while the same registry entry turned the music down for
    real turns in an everyday Chrome the next morning. The page had not taken the send
    from the driven browser, so no field was put to the test.
  */
  if (turn.unsent && turn.networkAt == null && !(turn.answer?.chars > 0)) {
    add('turn', 'unknown', 'the message was typed and was still in the composer at the end, with no request and no answer — the page did not take the send');
    return result();
  }

  const ms = at => (at == null ? null : at - turn.sentAt);

  if (dom.stopButton) {
    const stop = turn.stop ?? {};
    if (stop.error) add('dom.stopButton', 'changed', `${dom.stopButton} is not a selector the page accepts: ${stop.error}`);
    else if (stop.before) add('dom.stopButton', 'changed', `${dom.stopButton} matched before anything was sent — it is not the stop button`);
    else if (stop.firstAt == null) add('dom.stopButton', 'changed', `${dom.stopButton} matched nothing while the answer was written`, turn.candidates?.stop);
    else if (stop.stuck) add('dom.stopButton', 'changed', `${dom.stopButton} still matched long after the page fell silent — the turn would never end`);
    else add('dom.stopButton', 'ok', `up +${ms(stop.firstAt)} ms, gone +${ms(stop.goneAt)} ms`);
  }

  if (dom.answerText) {
    const answer = turn.answer ?? {};
    if (answer.error) add('dom.answerText', 'changed', `${dom.answerText} is not a selector the page accepts: ${answer.error}`);
    else if (!(answer.chars > 0)) add('dom.answerText', 'changed', `no text grew inside ${dom.answerText}`, turn.candidates?.growth);
    else add('dom.answerText', 'ok', `first text +${ms(answer.firstAt)} ms, ${answer.chars} chars`);
  }

  if (provider.network?.length) {
    if (turn.networkAt == null) add('network', 'changed', `no request matched ${provider.network.join(' , ')}`, turn.candidates?.requests);
    else add('network', 'ok', `request +${ms(turn.networkAt)} ms`);
  }

  for (const field of ['abort', 'dom.waitingForYou']) {
    const value = field === 'abort' ? provider.abort?.length : dom.waitingForYou;
    if (value) add(field, 'not-run', 'one plain turn does not exercise it');
  }

  return result();
}

// ------------------------------------------------------------ chrome, over the protocol

function chromePath() {
  const local = process.env.LOCALAPPDATA ?? '';
  const candidates = [
    process.env.CHROME_PATH,
    join(local, 'Google', 'Chrome', 'Application', 'chrome.exe'),
    'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe',
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
    '/usr/bin/google-chrome',
    '/usr/bin/chromium',
  ];
  return candidates.find(p => p && existsSync(p)) ?? null;
}

function defaultProfile() {
  return process.env.LOCALAPPDATA
    ? join(process.env.LOCALAPPDATA, 'Viblyy', 'canary-profile')
    : join(homedir(), '.viblyy', 'canary-profile');
}

const sleep = ms => new Promise(r => setTimeout(r, ms));

/** One WebSocket to the browser; tabs are sessions on it. */
class Cdp {
  #ws; #seq = 0; #pending = new Map(); #listeners = new Set();

  static connect(url) {
    return new Promise((ok, fail) => {
      const cdp = new Cdp();
      const ws = cdp.#ws = new WebSocket(url);
      ws.addEventListener('open', () => ok(cdp));
      ws.addEventListener('error', () => fail(new Error(`could not connect to ${url}`)));
      ws.addEventListener('close', () => {
        for (const { fail: f } of cdp.#pending.values()) f(new Error('the browser closed'));
        cdp.#pending.clear();
      });
      ws.addEventListener('message', ev => {
        const msg = JSON.parse(ev.data);
        if (msg.id) {
          const p = cdp.#pending.get(msg.id);
          if (!p) return;
          cdp.#pending.delete(msg.id);
          if (msg.error) p.fail(new Error(`${p.method}: ${msg.error.message}`)); else p.ok(msg.result);
          return;
        }
        for (const fn of cdp.#listeners) fn(msg.method, msg.params, msg.sessionId);
      });
    });
  }

  send(method, params = {}, sessionId) {
    // A closed socket discards what it is given without a word, so a command sent after
    // the browser went away used to wait for ever — and a promise nothing will settle
    // does not keep Node alive. The process ended mid-run, silently, with exit code 0:
    // seen 2026-10-01 as a run that printed one line and reported nothing.
    if (this.#ws.readyState !== WebSocket.OPEN) {
      return Promise.reject(new Error(`${method}: the browser closed`));
    }
    const id = ++this.#seq;
    return new Promise((ok, fail) => {
      this.#pending.set(id, { ok, fail, method });
      this.#ws.send(JSON.stringify({ id, method, params, ...(sessionId ? { sessionId } : {}) }));
    });
  }

  on(fn) { this.#listeners.add(fn); return () => this.#listeners.delete(fn); }
  close() { try { this.#ws.close(); } catch { /* already gone */ } }
}

export async function launch({ profile, headless }) {
  const chrome = chromePath();
  if (!chrome) throw new Error('Chrome was not found. Set CHROME_PATH to chrome.exe.');
  mkdirSync(profile, { recursive: true });

  // The file is how the port is learned, so a stale one from the last run would be read
  // as this run's. Removed first; if it does not come back, Chrome did not start HERE —
  // usually because a window on this profile is still open and took the launch over.
  const portFile = join(profile, 'DevToolsActivePort');
  rmSync(portFile, { force: true });

  const child = spawn(chrome, [
    `--user-data-dir=${profile}`,
    '--remote-debugging-port=0',
    '--no-first-run',
    '--no-default-browser-check',
    '--window-size=1200,900',
    // A window nobody is looking at is throttled, and a throttled page streams its answer
    // in one-second steps. The check has to see the turn the way a watched tab runs it.
    '--disable-background-timer-throttling',
    '--disable-backgrounding-occluded-windows',
    '--disable-renderer-backgrounding',
    ...(headless ? ['--headless=new'] : []),
    'about:blank',
  ], { stdio: 'ignore' });

  for (let i = 0; i < 100 && !existsSync(portFile); i++) await sleep(200);
  if (!existsSync(portFile)) {
    child.kill();
    throw new Error('Chrome did not open a debugging port. Close any window still open on the canary profile ' +
      '(the one --login opened) and run again. If it persists, remote debugging is blocked by policy on this machine.');
  }
  const [port, path] = readFileSync(portFile, 'utf8').trim().split('\n');
  const cdp = await Cdp.connect(`ws://127.0.0.1:${port}${path}`);

  return {
    cdp,
    async close() {
      await cdp.send('Browser.close').catch(() => {});
      cdp.close();
      for (let i = 0; i < 25 && child.exitCode === null; i++) await sleep(200);
    },
  };
}

export async function openTab(cdp) {
  const { targetId } = await cdp.send('Target.createTarget', { url: 'about:blank' });
  const { sessionId } = await cdp.send('Target.attachToTarget', { targetId, flatten: true });
  const send = (method, params) => cdp.send(method, params, sessionId);
  await send('Page.enable');
  await send('Runtime.enable');
  await send('Network.enable');
  // Without it a page in a window that lacks OS focus reports itself unfocused, and some
  // composers do not take typed text then.
  await send('Emulation.setFocusEmulationEnabled', { enabled: true });

  const evaluate = async expression => {
    const r = await send('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true });
    if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description ?? r.exceptionDetails.text);
    return r.result.value;
  };

  return {
    send, evaluate, sessionId,
    on: fn => cdp.on((method, params, sid) => { if (sid === sessionId) fn(method, params); }),
    close: () => cdp.send('Target.closeTarget', { targetId }).catch(() => {}),
  };
}

// ------------------------------------------------------------ the probe in the page

/**
 * Runs in the page, as source. Watches the registry's own selectors and records WHEN and
 * HOW MUCH, never what: `textContent` is read for its length on the same line.
 *
 * It asks the question the way ai-sensor.js does — `querySelector` for the button,
 * "is there text inside the container" for the answer — so that a pass here means the
 * sensor has something to find. It does not reimplement the sensor's settle windows or
 * thresholds, and a pass says nothing about those.
 */
function probe(cfg) {
  if (window.__viblyCanary) return true;

  const s = window.__viblyCanary = {
    sentAt: null, lastChangeAt: Date.now(),
    stopError: null, stopNow: false, stopBefore: false, stopFirstAt: null, stopGoneAt: null,
    answerError: null, answerBase: 0, answerMax: 0, answerFirstAt: null,
    bodyBase: 0, bodyMax: 0,
  };

  const stopMatches = () => {
    if (!cfg.stopButton || s.stopError) return false;
    try { return !!document.querySelector(cfg.stopButton); }
    catch (e) { s.stopError = String(e?.message ?? e); return false; }
  };
  const answerChars = () => {
    if (!cfg.answerText || s.answerError) return 0;
    try {
      let n = 0;
      for (const el of document.querySelectorAll(cfg.answerText)) n += el.textContent.length;
      return n;
    } catch (e) { s.answerError = String(e?.message ?? e); return 0; }
  };

  let lastChars = answerChars();
  let lastBody = 0;

  function check() {
    const now = Date.now();
    const stop = stopMatches();
    if (stop !== s.stopNow) {
      s.stopNow = stop;
      s.lastChangeAt = now;
      if (!stop) s.stopGoneAt = now;
    }
    if (stop && s.sentAt !== null && s.stopFirstAt === null) { s.stopFirstAt = now; s.stopGoneAt = null; }

    const chars = answerChars();
    if (chars !== lastChars) { lastChars = chars; s.lastChangeAt = now; }
    if (s.sentAt !== null && chars > s.answerMax) {
      s.answerMax = chars;
      if (s.answerFirstAt === null) s.answerFirstAt = now;
    }
  }

  // The interval carries the whole-page count, which is too dear to take per mutation and
  // only exists to answer "did anything happen at all" when both selectors are dead.
  function tick() {
    check();
    const body = document.body?.textContent.length ?? 0;
    if (body !== lastBody) { lastBody = body; s.lastChangeAt = Date.now(); }
    if (s.sentAt !== null && body > s.bodyMax) s.bodyMax = body;
  }

  s.markSent = () => {
    check();
    s.sentAt = Date.now();
    s.stopBefore = s.stopNow;
    s.answerBase = s.answerMax = lastChars;
    s.bodyBase = s.bodyMax = lastBody = document.body?.textContent.length ?? 0;
    s.lastChangeAt = s.sentAt;
  };

  new MutationObserver(check).observe(document.documentElement, {
    childList: true, subtree: true, characterData: true,
    attributes: true, attributeFilter: ['class', 'aria-label', 'data-testid'],
  });
  setInterval(tick, 250);
  return true;
}

const PAGE_STATE = `(() => ({
  url: location.href,
  title: document.title,
  // By address and markup, not by title: the title is translated — claude.ai answered
  // "Vänta..." on the first real run, 2026-10-01, and read as a missing composer.
  challenge: /challenge_redirect|\\/cdn-cgi\\/challenge/i.test(location.href)
    || !!document.querySelector('#challenge-form, [name="cf-turnstile-response"], script[src*="challenges.cloudflare.com"], iframe[src*="challenges.cloudflare.com"]')
    || /just a moment|attention required|verify you are human|are you a robot/i.test(document.title),
  loginWall: !!document.querySelector('input[type="password"]')
    || /\\/(login|signin|sign-in|sign_in|auth|oauth)(\\/|$)/i.test(location.pathname)
    || /^(accounts\\.google\\.com|login\\.microsoftonline\\.com|login\\.live\\.com|auth\\.openai\\.com)$/.test(location.hostname),
}))()`;

const q = sel => JSON.stringify(sel);

// ------------------------------------------------------------ one provider, observed

async function observe(browser, registry, provider, plan, inspector, log) {
  const tab = await openTab(browser.cdp);
  const obs = {};

  // Every request the tab makes after the send, with the time it was seen. Urls stay in
  // memory for the matching and reach the report only through scrub().
  const requests = [];
  const streams = new Set();
  const byId = new Map();
  tab.on((method, p) => {
    if (method === 'Network.requestWillBeSent') {
      byId.set(p.requestId, p.request.url);
      requests.push({ at: Date.now(), url: p.request.url, method: p.request.method });
    } else if (method === 'Network.responseReceived' && /event-stream|x-ndjson/i.test(p.response?.mimeType ?? '')) {
      streams.add(byId.get(p.requestId) ?? p.response.url);
    } else if (method === 'Network.webSocketCreated') {
      requests.push({ at: Date.now(), url: p.url, method: 'WS' });
      streams.add(p.url);
    }
  });

  try {
    const loaded = new Promise(r => tab.on(m => { if (m === 'Page.loadEventFired') r(); }));
    await tab.send('Page.navigate', { url: plan.url });
    await Promise.race([loaded, sleep(45000)]);

    // The composer is rendered by the application, some time after the document. Waiting
    // for it is also what waits out a redirect to a login page.
    const input = provider.dom?.input;
    obs.composer = { found: false };
    for (let i = 0; i < 50; i++) {
      try {
        if (input && await tab.evaluate(`!!document.querySelector(${q(input)})`)) { obs.composer.found = true; break; }
      } catch (e) {
        if (/not a valid selector/i.test(e.message)) { obs.composer.error = e.message.split('\n')[0]; break; }
        // Otherwise the page navigated under the question; ask again.
      }
      await sleep(500);
    }

    const state = await tab.evaluate(PAGE_STATE);
    obs.landedUrl = scrub(state.url);
    obs.landedAs = providerFor(registry, state.url);
    obs.challenge = state.challenge;
    // A login form only counts when the composer is missing. Some services show the
    // composer signed out, and that page is still the provider's page.
    obs.loginWall = !obs.composer.found && state.loginWall;
    log(`landed on ${obs.landedUrl} ("${state.title}"), composer ${obs.composer.found ? 'found' : 'missing'}`);

    if (!plan.turn || !obs.composer.found || obs.challenge || obs.landedAs !== provider.id) return obs;

    // ---- the turn

    const turn = obs.turn = { typed: false, active: false };
    const install = `(${probe})(${JSON.stringify({
      stopButton: provider.dom?.stopButton ?? null,
      answerText: provider.dom?.answerText ?? null,
    })})`;
    await tab.evaluate(inspector).catch(() => {});
    await tab.evaluate(install);

    // A click rather than focus(): `dom.input` may name a wrapper, and the click lands on
    // whatever editable thing is inside it — which is what a person's click does.
    const at = await tab.evaluate(`(() => {
      const el = document.querySelector(${q(input)});
      el.scrollIntoView({ block: 'center' });
      const r = el.getBoundingClientRect();
      return { x: r.x + r.width / 2, y: r.y + r.height / 2 };
    })()`);
    for (const type of ['mousePressed', 'mouseReleased']) {
      await tab.send('Input.dispatchMouseEvent', { type, x: at.x, y: at.y, button: 'left', clickCount: 1 });
    }
    await sleep(300);
    await tab.send('Input.insertText', { text: PROMPT });
    await sleep(500);

    const composerHasText = `(() => {
      const el = document.querySelector(${q(input)});
      return !!(el && ((typeof el.value === 'string' ? el.value : el.textContent) ?? '').trim());
    })()`;
    turn.typed = await tab.evaluate(composerHasText);
    if (!turn.typed) return obs;

    await tab.evaluate('window.__viblyCanary.markSent()');
    turn.sentAt = Date.now();
    const enter = { key: 'Enter', code: 'Enter', windowsVirtualKeyCode: 13, nativeVirtualKeyCode: 13 };
    await tab.send('Input.dispatchKeyEvent', { type: 'keyDown', text: '\r', unmodifiedText: '\r', ...enter });
    await tab.send('Input.dispatchKeyEvent', { type: 'keyUp', ...enter });
    log('sent, watching the turn');

    const wantsNetwork = !!provider.network?.length;
    let s = null;
    let stuck = false;

    for (;;) {
      await sleep(400);
      const now = Date.now();

      let read = null;
      try { read = JSON.parse(await tab.evaluate('JSON.stringify(window.__viblyCanary ?? null)')); } catch { /* navigating */ }
      if (read) s = read;
      // A document load took the probe with it. What it had seen is kept in `s`; a fresh
      // one goes in so the rest of the turn is still watched.
      else await tab.evaluate(`${install}; window.__viblyCanary.markSent()`).catch(() => {});

      turn.networkAt ??= requests.find(r => r.at >= turn.sentAt && isCompletion(provider, r.url))?.at ?? null;

      if (!s) { if (now - turn.sentAt > 40000) break; continue; }

      const answered = s.answerMax > s.answerBase;
      turn.active = s.stopFirstAt !== null || answered || turn.networkAt !== null || s.bodyMax - s.bodyBase >= 120;

      const quiet = now - s.lastChangeAt;
      const everything = (!provider.dom?.stopButton || s.stopFirstAt !== null)
        && (!provider.dom?.answerText || answered)
        && (!wantsNetwork || turn.networkAt !== null);

      // A healthy turn ends here, a few seconds after the last character. An unhealthy
      // one is given the long silence, because the signal that is missing may simply be
      // late — perplexity searches before it writes a word.
      if (everything && !s.stopNow && quiet > 3000) break;
      if (turn.active && !s.stopNow && quiet > 20000) break;
      if (s.stopNow && !s.stopBefore && quiet > 30000) { stuck = true; break; }
      if (!turn.active && now - turn.sentAt > 40000) break;
      if (now - turn.sentAt > 150000) { stuck = s.stopNow && !s.stopBefore; break; }
    }

    // A sent message leaves the composer. One that is still there when the watching ends
    // was never taken by the page, whatever else moved meanwhile — see `judge`.
    turn.unsent = await tab.evaluate(composerHasText).catch(() => false);

    turn.stop = { error: s?.stopError ?? null, before: !!s?.stopBefore, firstAt: s?.stopFirstAt ?? null, goneAt: s?.stopGoneAt ?? null, stuck };
    turn.answer = { error: s?.answerError ?? null, firstAt: s?.answerFirstAt ?? null, chars: s ? s.answerMax - s.answerBase : 0 };

    // What the page offered, for the fields that failed. Only the two lists are read out
    // of the inspection report — its timeline holds stream tails, and those stay there.
    let seen = null;
    try {
      seen = JSON.parse(await tab.evaluate(`window.VIBLY ? JSON.stringify((r => ({
        stop: r.stopButtonCandidates.map(c => ({ selector: c.selector, ariaLabel: c.ariaLabel, testid: c.testid })),
        growth: r.growth.slice(0, 6).map(g => ({ path: g.path, chars: g.chars })),
      }))(JSON.parse(window.VIBLY.report()))) : 'null'`));
    } catch { /* the page reloaded and took the inspector with it */ }

    const after = requests.filter(r => r.at >= turn.sentAt);
    const streamed = after.filter(r => streams.has(r.url));
    turn.candidates = {
      stop: (seen?.stop ?? []).map(c => `${c.selector}${c.ariaLabel ? `  (aria-label "${c.ariaLabel}")` : ''}`),
      growth: (seen?.growth ?? []).map(g => `${g.path}  (+${g.chars} chars)`),
      requests: [...new Set((streamed.length ? streamed : after.filter(r => r.method === 'POST'))
        .map(r => `${r.method} ${scrub(r.url)}`))].slice(0, 8),
    };
    return obs;
  } catch (e) {
    obs.error = `the canary itself failed: ${e?.message ?? e}`;
    return obs;
  } finally {
    await tab.close();
  }
}

// ------------------------------------------------------------ the run and its report

async function run({ registry, plan, profile, headless, only, log = console.log }) {
  const inspector = readFileSync(INSPECTOR, 'utf8');
  const providers = (registry.ai ?? []).filter(p => !only || only.includes(p.id));
  const results = [];

  const browser = await launch({ profile, headless });
  try {
    for (const provider of providers) {
      const p = plan[provider.id];
      if (!p || p.skip) { results.push(judge(provider, p, {})); continue; }
      log(`${provider.id}: opening ${p.url}`);
      const obs = await observe(browser, registry, provider, p, inspector, m => log(`${provider.id}: ${m}`));
      results.push(judge(provider, p, obs));
    }
  } finally {
    await browser.close();
  }
  return results;
}

export function summarise(results, registry, when = new Date()) {
  const label = { ok: 'ok      ', changed: 'CHANGED ', unknown: 'unknown ', skipped: 'skipped ' };
  const lines = [`Viblyy canary — ${when.toISOString().slice(0, 16).replace('T', ' ')} UTC — registry v${registry.version}`, ''];

  for (const r of results) {
    lines.push(`${label[r.status]} ${r.id}`);
    for (const c of r.checks) {
      const mark = c.status === 'changed' ? '!!' : c.status === 'unknown' ? ' ?' : c.status === 'ok' ? '  ' : ' -';
      lines.push(`   ${mark} ${c.field.padEnd(18)} ${c.detail ?? ''}`);
      for (const seen of c.seen ?? []) lines.push(`         the page offered: ${seen}`);
    }
  }

  const changed = results.filter(r => r.status === 'changed').map(r => r.id);
  const unknown = results.filter(r => r.status === 'unknown').map(r => r.id);
  lines.push('');
  if (changed.length) {
    lines.push(`CHANGED: ${changed.join(', ')}. Measure the page with tools/inspect-ai-provider.js before editing the`);
    lines.push('registry — "the page offered" is a candidate, not a measurement. docs/canary.md has the steps.');
  }
  if (unknown.length) lines.push(`Could not tell: ${unknown.join(', ')}.`);
  if (!changed.length && !unknown.length) lines.push('Every checked service still matches the registry.');
  return lines.join('\n');
}

const exitCodeFor = results =>
  results.some(r => r.status === 'changed') ? 1 : results.some(r => r.status === 'unknown') ? 2 : 0;

/**
 * Is this run worth opening on somebody's screen? Pure, for verify-canary-verdict.mjs.
 *
 * A change always is. An `unknown` is when it is new: a session that expired overnight
 * has to be heard about, or the canary is blind to that service from then on and looks
 * no different. The same `unknown` as yesterday is not — chatgpt.com answers the driven
 * Chrome with a bot check on every run (2026-10-02), and a summary opened every morning
 * for that is the one nobody reads on the day it says CHANGED.
 *
 * `previous` is the results of the run before, or null when there was none.
 */
export function worthTelling(results, previous) {
  const was = new Map((previous ?? []).map(r => [r.id, r.status]));
  return results.some(r => r.status === 'changed' || (r.status === 'unknown' && was.get(r.id) !== 'unknown'));
}

/** The results of the last run that left a report, or null. */
function lastResults() {
  try {
    const last = readdirSync(OUT).filter(f => f.endsWith('.json')).sort().pop();
    return last ? JSON.parse(readFileSync(join(OUT, last), 'utf8')).results ?? null : null;
  } catch { return null; }
}

// ------------------------------------------------------------ the self-test

/**
 * The driver against a page that behaves like a provider, served from this process.
 *
 * Two copies of the same fake. One matches the stub registry; the other has been
 * "rebuilt" — the stop button relabelled, the answer container renamed, the stream moved.
 * The run has to call the first ok and the second changed on exactly those three fields,
 * and name the new stop button. A canary that cannot tell them apart says nothing on the
 * day it reports green.
 */
async function selfTest() {
  const fake = v => `<!doctype html><meta charset=utf8><title>fake ${v.name}</title>
<div id=feed></div><div id=bar></div><div id=composer contenteditable style="border:1px solid;min-height:2em"></div>
<script>
const c = document.getElementById('composer');
c.addEventListener('keydown', async ev => {
  if (ev.key !== 'Enter' || ev.shiftKey) return;
  ev.preventDefault();
  if (!c.textContent.trim()) return;
  c.textContent = '';
  const stop = document.createElement('button');
  stop.setAttribute('aria-label', ${JSON.stringify(v.label)});
  ${v.testid ? `stop.setAttribute('data-testid', ${JSON.stringify(v.testid)});` : ''}
  stop.textContent = 'x';
  document.getElementById('bar').append(stop);
  const box = document.createElement('div'); box.className = ${JSON.stringify(v.answer)};
  const p = document.createElement('p'); box.append(p); document.getElementById('feed').append(box);
  const res = await fetch(${JSON.stringify(v.stream)}, { method: 'POST' });
  const reader = res.body.getReader(); const dec = new TextDecoder();
  for (;;) { const { done, value } = await reader.read(); if (done) break; p.append(dec.decode(value)); }
  stop.remove();
});
</script>`;

  const variants = {
    '/ok': { name: 'ok', label: 'Stop response', answer: 'standard-markdown', stream: '/stream' },
    '/changed': { name: 'changed', label: 'Stop generating', testid: 'halt-button', answer: 'markdown-v2', stream: '/api/v2/answer' },
  };

  const server = http.createServer((req, res) => {
    const v = variants[req.url];
    if (v) { res.writeHead(200, { 'content-type': 'text/html' }); res.end(fake(v)); return; }
    if (req.method !== 'POST') { res.writeHead(404); res.end(); return; }
    res.writeHead(200, { 'content-type': 'text/event-stream' });
    let n = 0;
    const timer = setInterval(() => {
      res.write('twenty-five characters.. ');
      if (++n === 12) { clearInterval(timer); res.end(); }
    }, 150);
  });
  await new Promise(r => server.listen(0, '127.0.0.1', r));
  const origin = `http://127.0.0.1:${server.address().port}`;

  const dom = { stopButton: 'button[aria-label="Stop response"]', input: '#composer', answerText: '.standard-markdown' };
  const registry = {
    version: 0,
    ai: [
      { id: 'fake-ok', match: ['*://127.0.0.1/ok*'], network: ['*://127.0.0.1/stream*'], dom },
      { id: 'fake-changed', match: ['*://127.0.0.1/changed*'], network: ['*://127.0.0.1/stream*'], dom },
    ],
  };
  const plan = {
    'fake-ok': { url: `${origin}/ok`, turn: true },
    'fake-changed': { url: `${origin}/changed`, turn: true },
  };

  const profile = mkdtempSync(join(tmpdir(), 'viblyy-canary-'));
  let results;
  try {
    results = await run({ registry, plan, profile, headless: true });
  } finally {
    server.close();
    rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 300 });
  }

  console.log(`\n${summarise(results, registry)}\n`);

  const problems = [];
  const [ok, changed] = results;
  if (ok.status !== 'ok') problems.push(`the healthy fake was reported ${ok.status}`);
  const failed = changed.checks.filter(c => c.status === 'changed').map(c => c.field).sort().join(',');
  if (failed !== 'dom.answerText,dom.stopButton,network') problems.push(`the rebuilt fake failed on [${failed}], expected all three`);
  const offered = changed.checks.find(c => c.field === 'dom.stopButton')?.seen?.join(' ') ?? '';
  if (!offered.includes('halt-button')) problems.push('the report did not name the new stop button');
  const moved = changed.checks.find(c => c.field === 'network')?.seen?.join(' ') ?? '';
  if (!moved.includes('/api/v2/answer')) problems.push('the report did not name the request the stream moved to');

  if (problems.length) {
    console.error('canary self-test: FAIL');
    for (const p of problems) console.error(`  - ${p}`);
    process.exitCode = 1;
  } else {
    console.log('canary self-test: ok — a healthy page passes, a rebuilt one is caught and described');
  }
}

// ------------------------------------------------------------ main

async function main() {
  const args = process.argv.slice(2);
  const value = name => { const i = args.indexOf(name); return i === -1 ? null : args[i + 1]; };
  const profile = resolve(value('--profile') ?? defaultProfile());

  if (args.includes('--self-test')) return selfTest();

  const registry = JSON.parse(readFileSync(REGISTRY, 'utf8'));
  const only = value('--only')?.split(',').map(s => s.trim()).filter(Boolean) ?? null;

  if (args.includes('--login')) {
    // An ordinary window with no debugging port: nothing is driven, and a sign-in page
    // sees the same Chrome it would see anywhere else. Signing in is done by a person.
    const chrome = chromePath();
    if (!chrome) throw new Error('Chrome was not found. Set CHROME_PATH to chrome.exe.');
    mkdirSync(profile, { recursive: true });
    const urls = Object.entries(PLAN).filter(([id, p]) => p.url && (!only || only.includes(id))).map(([, p]) => p.url);
    spawn(chrome, [`--user-data-dir=${profile}`, '--no-first-run', '--no-default-browser-check', ...new Set(urls)],
      { detached: true, stdio: 'ignore' }).unref();
    console.log(`Opened the canary profile (${profile}).`);
    console.log('Sign in to each service in that window, then CLOSE the window before running the check.');
    return;
  }

  // Unknown until a report says otherwise. Whatever ends this process before the report
  // is written — the fault above, or the next one of its kind — must not end it green:
  // the scheduler reads the exit code, and 0 means every service was checked.
  let reported = false;
  process.exitCode = 2;
  process.on('exit', () => {
    if (!reported) console.error('canary: ended without a report — nothing was checked');
  });

  const results = await run({ registry, plan: PLAN, profile, headless: false, only });
  reported = true;
  const when = new Date();
  const text = summarise(results, registry, when);
  console.log(`\n${text}`);

  mkdirSync(OUT, { recursive: true });
  const previous = lastResults();
  const stamp = when.toISOString().slice(0, 19).replace(/:/g, '');
  writeFileSync(join(OUT, `${stamp}.json`), JSON.stringify({ at: when.toISOString(), registry: registry.version, results }, null, 2));
  writeFileSync(join(OUT, 'latest.txt'), `${text}\n`);

  process.exitCode = exitCodeFor(results);

  // Unattended, a red run that nobody is told about is the same as no run. The summary
  // is opened where it will be seen; a green run opens nothing, and neither does one that
  // only repeats yesterday's `unknown` (`worthTelling`).
  if (args.includes('--notify') && worthTelling(results, previous)) {
    const [cmd, ...rest] = process.platform === 'win32' ? ['notepad.exe']
      : process.platform === 'darwin' ? ['open', '-t'] : ['xdg-open'];
    spawn(cmd, [...rest, join(OUT, 'latest.txt')], { detached: true, stdio: 'ignore' }).unref();
  }
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main().catch(e => {
    console.error(`canary: ${e?.message ?? e}`);
    process.exitCode = 2;
  });
}
