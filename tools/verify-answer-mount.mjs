/**
 * Checks that a re-mounted answer does not read as an answer arriving.
 *
 * Cowork's transcript is virtualised. `div[data-testid="transcript-row"]` mounts and
 * unmounts as the feed re-renders, and an OLDER turn's `.standard-markdown` therefore
 * arrives in the DOM again, whole, seconds after a send. `grewInside`'s third branch —
 * the one that counts a container arriving with its text, added 2026-08-28 so that a
 * short answer built detached and attached in one go still announces — cannot tell that
 * apart from a real answer. So it announced one, and the music went down while the
 * model was still working.
 *
 * Reported from a real session 2026-08-28 and measured the same evening with a probe
 * that mirrors `grewInside` branch for branch and records the position of the container
 * each mutation touched.
 *
 * THE FIRST RUN, on a turn whose answer began at 40 076 ms:
 *
 *   at 13 095   BEHALLARE-ANLANDE      3
 *   at 14 285   BEHALLARE-ANLANDE    885  +  1043
 *   at 16 980   BEHALLARE-ANLANDE    885  +  1043      <- the same two, again
 *   at 40 076   inuti / text          25, 15, 19, 20 …
 *
 * 885 and 1043 arriving twice with identical sizes is the whole diagnosis: text being
 * written never grows by the same amount twice. Under the registry of the day Viblyy
 * ducked at 13 095, twenty-seven seconds before a single character of the answer.
 *
 * THE SECOND RUN added the position of the container, and settled what to do:
 *
 *   at 19 882   BEHALLARE-ANLANDE      3   sist: true     <- this turn's, still empty
 *   at 19 935   BEHALLARE-ANLANDE   1043   sist: false    <- an older turn, re-mounted
 *   at 20 603   text / inuti      17,19,18,15,76          <- narration, 149 chars
 *   at 21 198   BEHALLARE-ANLANDE     76   sist: true     <- its own paragraph, again
 *   (9.75 s of tool work)
 *   at 30 951   text / inuti      24,10,10,12,20 …        <- the answer, 462 chars
 *
 * 1043 and 44 came four times each in that run, every one of them `sist: false`. The
 * answer being written is always the LAST container in document order; a re-mounted
 * older turn never is. That is the difference, and it is a fact about the page rather
 * than a threshold to guess.
 *
 * The narration is a separate fault in the same turn and needs the separate instrument:
 * 225 characters against the answer's 462. `answerMinChars` sits between them.
 *
 *   node tools/verify-answer-mount.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const problems = [];
const url = p => new URL(p, import.meta.url);
const wait = ms => new Promise(r => setTimeout(r, ms));

const ANSWER = '.standard-markdown';
const COMPOSER = 'div[data-testid="chat-input"]';

/**
 * Cowork without its stop button, deliberately: `watchStopButton` would register a
 * second observer over the same stub and its idle branch would post signals this test
 * is not about. The answer watcher is independent of the tier — see applyConfig.
 */
const COWORK = {
  id: 'cowork',
  completion: 'dom',
  dom: { input: COMPOSER, answerText: ANSWER, answerMinChars: 320 },
};

/** An element that reads as one of the answer containers. */
function makeContainer(name) {
  const el = {
    name,
    nodeType: 1,
    textContent: '',
    matches: s => s === ANSWER,
    querySelector: () => null,
    closest: s => (s === ANSWER ? el : null),
  };
  return el;
}

function boot(config) {
  const sent = [];
  const listeners = new Map();
  const containers = [];
  const observerCbs = new Set();
  const fireObservers = (records = []) => { for (const cb of [...observerCbs]) cb(records, null); };

  const composer = {
    tagName: 'DIV',
    isContentEditable: true,
    textContent: 'what does a season ticket in the Premier League cost',
    closest: s => (s === COMPOSER ? composer : null),
  };

  const context = {
    console: { log() {}, warn() {} },
    setTimeout,
    clearTimeout,
    location: { origin: 'https://claude.ai', pathname: '/cowork/cse_test', href: 'https://claude.ai/cowork/cse_test' },
    document: {
      addEventListener: (type, fn) => listeners.set(type, fn),
      removeEventListener: () => {},
      querySelector: s => (s === COMPOSER ? composer : null),
      // The fix reads this. It is furniture for the unchanged code, which is the point:
      // the test must run against both.
      querySelectorAll: s => (s === ANSWER ? containers : []),
      documentElement: {},
    },
    MutationObserver: class {
      // A page carries SEVERAL. The sensor watches the answer container, the stop button
      // and — since 2026-09-09 — the path the tab is on, so a stub holding only the last
      // one registered fired whichever happened to be created most recently rather than
      // the one under test. Every callback is kept, and disconnect drops only its own.
      constructor(cb) { this.cb = cb; observerCbs.add(cb); }
      observe() {}
      disconnect() { observerCbs.delete(this.cb); }
    },
    chrome: {
      runtime: {
        id: 'vibly-test',
        lastError: null,
        sendMessage(msg, cb) {
          if (msg?.channel === 'vibly/ai-config') { cb?.(config); return; }
          sent.push(msg);
        },
        onMessage: { addListener() {} },
      },
    },
  };
  context.window = context;
  vm.createContext(context);
  vm.runInContext(readFileSync(url('../extension/src/content/ai-sensor.js'), 'utf8'), context);

  const feed = records => fireObservers(records);

  return {
    sent,
    containers,
    /** Puts a container on the page. Document order is the order they are added. */
    mount(name) {
      const el = makeContainer(name);
      containers.push(el);
      return el;
    },
    /** A send. Opens the turn — nothing below counts until one has happened. */
    send() {
      listeners.get('keydown')?.({ key: 'Enter', shiftKey: false, isComposing: false, target: composer });
    },
    /**
     * A container arriving whole, with `chars` of text in it. Branch 3.
     * This is both a short answer attached in one go and an older turn being re-mounted;
     * only its position tells them apart.
     */
    arrive(el, chars) {
      el.textContent = 'x'.repeat(chars);
      feed([{ type: 'childList', target: { closest: () => null }, addedNodes: [el], removedNodes: [] }]);
    },
    /**
     * Text being written into a container already on the page. Branches 1 and 2, in the
     * pairing the probe recorded: every batch carried both.
     */
    write(el, chars) {
      feed([
        {
          type: 'characterData',
          target: { data: 'x', parentElement: { closest: s => (s === ANSWER ? el : null) } },
          oldValue: '',
          addedNodes: [],
          removedNodes: [],
        },
        {
          type: 'childList',
          target: { closest: s => (s === ANSWER ? el : null) },
          addedNodes: [{ nodeType: 1, textContent: 'x'.repeat(chars), matches: () => false, querySelector: () => null }],
          removedNodes: [],
        },
      ]);
    },
  };
}

const writingSignals = page => page.sent.filter(m => m.channel === 'vibly/ai-writing');

// ==================================================== the reported turn, as measured

{
  const page = boot(COWORK);

  // Three older turns are already on the page. The last of them is the one the probe
  // saw arrive again carrying 1043 characters.
  const old1 = page.mount('old-1');
  const old2 = page.mount('old-2');
  page.send();

  // 19 882 ms — this turn's container arrives, still empty but for three characters.
  const turn = page.mount('this-turn');
  page.arrive(turn, 3);

  if (writingSignals(page).length) {
    problems.push('a container arriving with 3 characters announced the answer — it had not started');
  }

  // 19 935 ms — an older turn is re-mounted by the virtualised feed. Whole, 1043 chars.
  page.arrive(old2, 1043);
  page.arrive(old1, 44);

  if (writingSignals(page).length) {
    problems.push(
      'a re-mounted OLDER answer (1043 chars, not the last container) announced the answer — ' +
      'this is the reported fault: the music went down 27 s before the answer existed');
  }

  // 20 603 – 21 060 ms — narration. 149 characters written into this turn's container.
  for (const n of [17, 19, 18, 15, 76]) page.write(turn, n);
  // 21 198 ms — and the paragraph it just wrote is re-mounted, 76 chars, last on the page.
  page.arrive(turn, 76);

  if (writingSignals(page).length) {
    problems.push(
      '225 characters of narration announced the answer — measured at 20.6 s in a turn ' +
      'whose answer began at 31.0 s, so the music went down ten seconds early');
  }

  // 21 094 and 30 993 ms — the same two older turns, re-mounted twice more. Four times
  // each across the run, byte-identical every time.
  page.arrive(old2, 1043);
  page.arrive(old1, 44);
  page.arrive(old2, 1043);
  page.arrive(old1, 44);

  if (writingSignals(page).length) {
    problems.push('a re-mounted older answer announced the answer on a later repeat');
  }

  // 30 951 – 34 899 ms — the answer. 462 characters, in the increments the probe recorded.
  const answer = [24, 10, 10, 12, 20, 19, 15, 20, 19, 18, 16, 19, 10, 21, 10, 13, 19, 16, 20, 20, 19, 21, 11, 10, 15, 17, 15];
  for (const n of answer) page.write(turn, n);

  const announced = writingSignals(page);
  if (announced.length !== 1) {
    problems.push(`the answer of 462 characters gave ${announced.length} vibly/ai-writing, expected exactly 1`);
  }
}

// ==================================================== what must NOT be broken

/*
  The short answer attached in one go. This is why branch 3 exists at all — measured
  2026-08-28, "exactly what a trivial question in Cowork did on the real page". The
  container arrives carrying the whole answer, and it is the newest one on the page,
  which is what separates it from a re-mount.
*/
{
  const page = boot(COWORK);
  page.mount('old-1');
  page.send();

  const turn = page.mount('this-turn');
  page.arrive(turn, 462);

  if (!writingSignals(page).length) {
    problems.push(
      'a complete short answer arriving in one go was not announced — branch 3 was ' +
      'measured into existence for this case and must survive the fix');
  }
}

/*
  And nothing at all before a send. The observer runs for the life of the tab, and
  scrolling an old conversation back into view mounts containers by the dozen.
*/
{
  const page = boot(COWORK);
  const old = page.mount('old-1');
  const newest = page.mount('newest');
  page.arrive(old, 1043);
  page.arrive(newest, 900);

  if (writingSignals(page).length) {
    problems.push('containers mounted with no turn running announced an answer — scrolling would duck the music');
  }
}

await wait(0);

// ====================================================================== the verdict

if (problems.length) {
  console.log(`\n${problems.length} problem:\n`);
  for (const p of problems) console.log(`  - ${p}`);
  process.exit(1);
}
console.log('verify-answer-mount: green');
