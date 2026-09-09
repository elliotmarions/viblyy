/**
 * Checks that an answer which MOUNTS is told apart from prose that STREAMS.
 *
 * Cowork answers a question you have not specified enough with a card of options. The
 * card does not stream: it arrives whole, in one mutation batch, and everything written
 * before it was the model talking on its way there. Counting characters as they
 * accumulate — `answerMinChars` — cannot see that, so the music went down on the prose
 * and the options turned up a quarter of a minute later.
 *
 * Measured with tools/probe-cowork-question.js over two turns, 2026-09-06:
 *
 *   turn 1   prose 111 692 → 128 159 ms   1 512 chars    card 130 367   +1 489   turn ends 131 006
 *   turn 2   prose 489 678 → 512 011 ms   3 029 chars    card 513 715   +3 047   turn ends 514 004
 *
 * The duck landed at 116 061 and ~492 800 — 14.3 s and 20.9 s before the card. Both
 * times the turn ended 639 ms and 289 ms AFTER it, which is why `on-response-end` was
 * already right and only `on-response-start` was not.
 *
 * THE NUMBERS THIS FILE ASSERTS ON. The largest single observer callback of streaming
 * prose carried 133 characters; the two cards carried 1 489 and 3 047, each in one
 * callback. `answerBlockChars` is 445, the geometric mean of 133 and 1 489. A per-record
 * size would not have worked: prose reached 132 in one record and the first card carried
 * records of 114 and 128. It is the BATCH that separates them.
 *
 *   node tools/verify-answer-block.mjs
 */

import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const problems = [];
const url = p => new URL(p, import.meta.url);

const ANSWER = '.standard-markdown';
const COMPOSER = 'div[data-testid="chat-input"]';

/**
 * Read out of the registry rather than written here. A test carrying its own copy of the
 * threshold keeps passing after someone changes the real one — the same reason
 * verify-duck-timing.mjs reads RESTORE_DELAY_MS out of index.js.
 */
const registry = JSON.parse(readFileSync(url('../extension/src/registry/providers.json'), 'utf8'));
const cowork = registry.ai.find(p => p.id === 'cowork');
const code = registry.ai.find(p => p.id === 'claude-code');

if (!cowork?.dom?.answerBlockChars) {
  problems.push('cowork has no dom.answerBlockChars — the card would be counted as prose');
}
if (code?.dom?.answerBlockChars) {
  problems.push('claude-code has dom.answerBlockChars; its answer streams and is measured by length');
}

/** Cowork without its stop button — the answer watcher does not depend on the tier. */
const providerFor = dom => ({ id: 'cowork', completion: 'dom', dom: { input: COMPOSER, ...dom } });

function boot(config) {
  const sent = [];
  const listeners = new Map();
  const observerCbs = new Set();
  const fireObservers = (records = []) => { for (const cb of [...observerCbs]) cb(records, null); };

  const composer = {
    tagName: 'DIV',
    isContentEditable: true,
    textContent: 'sort out the thing with the files',
    closest: s => (s === COMPOSER ? composer : null),
  };

  const container = {
    nodeType: 1,
    textContent: '',
    matches: s => s === ANSWER,
    querySelector: () => null,
    closest: s => (s === ANSWER ? container : null),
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
      querySelectorAll: s => (s === ANSWER ? [container] : []),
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

  return {
    sent,
    send() {
      listeners.get('keydown')?.({ key: 'Enter', shiftKey: false, isComposing: false, target: composer });
    },
    /**
     * ONE observer callback carrying `chars` characters, in the record pairing the probe
     * recorded: every batch of streaming text carried a characterData record and a
     * childList one together. A batch is a batch whether the page trickled it or mounted
     * it — which is exactly the distinction under test.
     */
    batch(chars) {
      fireObservers([
        {
          type: 'characterData',
          target: { data: 'x', parentElement: { closest: s => (s === ANSWER ? container : null) } },
          oldValue: '',
          addedNodes: [],
          removedNodes: [],
        },
        {
          type: 'childList',
          target: { closest: s => (s === ANSWER ? container : null) },
          addedNodes: [{ nodeType: 1, textContent: 'x'.repeat(chars - 1), matches: () => false, querySelector: () => null }],
          removedNodes: [],
        },
      ], null);
    },
  };
}

const wrote = h => h.sent.filter(m => m.channel === 'vibly/ai-writing');

/* ------------------------------------------------------------------------ turn 1 */

/*
  THE PROSE MUST NOT DUCK. 1 512 characters delivered the way the probe saw them —
  a long run of 15–21 character callbacks with the four larger ones the capture ended
  with. Under answerMinChars alone this crossed 320 at the twentieth callback.
*/
const cardCfg = providerFor({ answerText: ANSWER, answerMinChars: 320, answerBlockChars: cowork.dom.answerBlockChars });

const turn1 = boot(cardCfg);
turn1.send();

let written = 0;
while (written < 1250) { turn1.batch(19); written += 19; }
for (const n of [38, 61, 68, 133]) { turn1.batch(n); written += n; }   // 133 = the largest measured

if (wrote(turn1).length) {
  problems.push(`prose announced an answer: ${written} chars of streaming text ducked before the card`);
}

// The card. One callback, 1 489 characters — the first turn's measurement exactly.
turn1.batch(1489);

const t1 = wrote(turn1);
if (t1.length !== 1) {
  problems.push(`the card announced ${t1.length} answers, expected exactly 1`);
} else if (t1[0].signal !== 'dom-answer-block') {
  problems.push(`the card announced signal "${t1[0].signal}", expected "dom-answer-block"`);
}

/* ------------------------------------------------------------------------ turn 2 */

// The second turn is the wider one and guards the threshold from the other side: more
// prose before it, a bigger card. 3 029 and 3 047.
const turn2 = boot(cardCfg);
turn2.send();

written = 0;
while (written < 2900) { turn2.batch(21); written += 21; }
for (const n of [105, 102, 133, 103, 94]) { turn2.batch(n); written += n; }

if (wrote(turn2).length) {
  problems.push(`turn 2: ${written} chars of prose ducked before the card`);
}

turn2.batch(3047);
if (wrote(turn2).length !== 1) {
  problems.push(`turn 2: the card announced ${wrote(turn2).length} answers, expected exactly 1`);
}

/* ------------------------------------------------------- the surfaces that stream */

/*
  A PROVIDER WITHOUT THE FIELD IS UNCHANGED, and this is the case that would break Code.
  There the answer IS written a character at a time and length is the only thing that
  separates it from narration — 120 characters against 2 760. If the block rule leaked
  into providers that have not measured one, Code would stop ducking on ordinary answers
  entirely.
*/
const streaming = boot(providerFor({ answerText: ANSWER, answerMinChars: 400 }));
streaming.send();

written = 0;
while (written < 500) { streaming.batch(20); written += 20; }

const s1 = wrote(streaming);
if (s1.length !== 1) {
  problems.push(`a streaming provider announced ${s1.length} answers past its 400, expected 1`);
} else if (s1[0].signal !== 'dom-answer-text') {
  problems.push(`a streaming provider announced signal "${s1[0].signal}", expected "dom-answer-text"`);
}

/*
  AND A SHORT CARD STILL DOES NOT DUCK. Below the threshold is below the threshold: the
  failure mode is the same one answerMinChars accepts on purpose — something small enough
  that nobody needs quiet to read it.
*/
const small = boot(cardCfg);
small.send();
small.batch(300);
if (wrote(small).length) {
  problems.push('a 300-character batch announced an answer, under the 445 threshold');
}

/* ------------------------------------------------------------------------ verdict */

if (problems.length) {
  console.error('FAIL');
  for (const p of problems) console.error('  - ' + p);
  process.exit(1);
}
console.log(`OK — the card announces the answer (${cowork.dom.answerBlockChars} chars in one batch) and prose does not`);
