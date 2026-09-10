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
const WORK = 'p.pl-1.text-muted';

/**
 * Read out of the registry rather than written here. A test carrying its own copy of the
 * threshold keeps passing after someone changes the real one — the same reason
 * verify-duck-timing.mjs reads RESTORE_DELAY_MS out of index.js.
 */
const registry = JSON.parse(readFileSync(url('../extension/src/registry/providers.json'), 'utf8'));
const code = registry.ai.find(p => p.id === 'claude-code');

/*
  THE MECHANISM STAYS, THE ENTRIES LEFT IT. Since 2026-09-10 no provider carries
  answerBlockChars or answerMinCharsWithoutTools — cowork and claude announce on the first
  character, see the requirement at the bottom of this file. The sensor still supports both
  rules, so the cases below go on proving them with the values they were measured at: 445,
  the geometric mean of the 133-character prose callback and the 1 489-character card, and 1.
*/
const BLOCK_CHARS = 445;
const WITHOUT_TOOLS_MIN = 1;

if (code?.dom?.answerBlockChars) {
  problems.push('claude-code has dom.answerBlockChars; its answer streams and is measured by length');
}

/*
  AND THE PAIR HOLDS FOR EVERY ENTRY, not just the two written about here.

  The sensor refuses `answerMinCharsWithoutTools` without a `workingText` — the case the
  `contradictory` fixture at the bottom of this file covers. That refusal is silent by
  design: the rule simply never fires, which looks exactly like a floor nobody lowered.
  So the registry is checked for the same mistake here, where it is one line and a name.

  claude joined on 2026-09-09 and is the reason this loop exists rather than a third
  hand-written pair of ifs.
*/
for (const provider of registry.ai) {
  if (!provider.dom?.answerMinCharsWithoutTools) continue;
  if (!provider.dom.workingText) {
    problems.push(`${provider.id}: dom.answerMinCharsWithoutTools without a dom.workingText — it can ` +
                  'never observe a tool, so the rule would fire on the first character of every turn');
  }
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

  const workRow = { nodeType: 1, closest: sel => (sel === WORK ? workRow : null) };

  return {
    sent,
    send() {
      listeners.get('keydown')?.({ key: 'Enter', shiftKey: false, isComposing: false, target: composer });
    },
    /**
     * The tool row growing — `p.pl-1.text-muted` on the real surface. Deliberately NOT
     * inside the answer container: the sensor asks about the answer first and only reaches
     * the working branch for a record that grew somewhere else, which is exactly the shape
     * the capture of 2026-09-09 shows.
     */
    work(chars) {
      fireObservers([
        {
          type: 'characterData',
          target: { data: 'x'.repeat(chars), parentElement: { closest: sel => workRow.closest(sel) } },
          oldValue: '',
          addedNodes: [],
          removedNodes: [],
        },
      ]);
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
  THE PROSE DUCKS, and that reverses the decision this file was written to hold.

  It said the prose leading to an option card must stay quiet until the card mounts, and
  it was asked for in those words. What it could not know is what an ordinary answer looks
  like here, because both captures behind it ended in a card. Reported 2026-09-09 from the
  surface itself, once the sensor was finally running cowork's own configuration: prose
  never reaches 445 in one callback, so a turn that simply answers announced nothing at all
  and the music waited for the stop button to go. In `as it arrives` that is the whole mode
  failing to happen.

  The two cannot be told apart while the prose is being written — the largest single
  callback is 133 characters in both — so serving both was never on offer. Asked again
  2026-09-09 with that cost stated: duck when the answer starts, on both. On a turn that
  ends in a card the music now goes down 14–21 s before the options appear, which is what
  those seconds are for — the prose is the answer, and the card is where it stops.

  1 512 characters delivered the way the probe saw them: a long run of 15–21 character
  callbacks with the four larger ones the capture ended with. 320 is crossed at the
  twentieth.
*/
const cardCfg = providerFor({ answerText: ANSWER, answerMinChars: 320, answerBlockChars: BLOCK_CHARS });

const turn1 = boot(cardCfg);
turn1.send();

let written = 0;
while (written < 1250) { turn1.batch(19); written += 19; }
for (const n of [38, 61, 68, 133]) { turn1.batch(n); written += n; }   // 133 = the largest measured

const prose1 = wrote(turn1);
if (prose1.length !== 1) {
  problems.push(`${written} chars of prose announced ${prose1.length} answers, expected exactly 1`);
} else if (prose1[0].signal !== 'dom-answer-text') {
  problems.push(`prose announced signal "${prose1[0].signal}", expected "dom-answer-text"`);
}

/*
  And the card that follows must not announce a SECOND time. The turn has already been
  called, and two announcements in one turn is a duck on top of a duck — the flicker rule 3
  exists for, arriving from inside the sensor where the worker's debounce is the only thing
  left to catch it.
*/
turn1.batch(1489);

if (wrote(turn1).length !== 1) {
  problems.push(`the card announced again after the prose had: ${wrote(turn1).length} in one turn`);
}

/* ------------------------------------------------------------------------ turn 2 */

// The second turn is the wider one and guards the threshold from the other side: more
// prose before it, a bigger card. 3 029 and 3 047.
const turn2 = boot(cardCfg);
turn2.send();

written = 0;
while (written < 2900) { turn2.batch(21); written += 21; }
for (const n of [105, 102, 133, 103, 94]) { turn2.batch(n); written += n; }

if (wrote(turn2).length !== 1) {
  problems.push(`turn 2: ${written} chars of prose announced ${wrote(turn2).length} answers, expected exactly 1`);
}

turn2.batch(3047);
if (wrote(turn2).length !== 1) {
  problems.push(`turn 2: the card announced again after the prose had: ${wrote(turn2).length} in one turn`);
}

/* --------------------------------------------------- the turn that was reported */

/*
  AN ORDINARY ANSWER, WITH NO CARD AT THE END. The reported case, and the one neither
  capture behind this file contained. Nothing here ever reaches 445 in one callback, so
  under the block rule alone the turn passed in silence.
*/
const prose = boot(cardCfg);
prose.send();

written = 0;
while (written < 900) { prose.batch(23); written += 23; }

const p1 = wrote(prose);
if (p1.length !== 1) {
  problems.push(`a prose answer of ${written} chars announced ${p1.length} answers, expected exactly 1 — this is the reported turn`);
} else if (p1[0].signal !== 'dom-answer-text') {
  problems.push(`the prose answer announced signal "${p1[0].signal}", expected "dom-answer-text"`);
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
  problems.push('a 300-character batch announced an answer, under both 445 and 320');
}

/*
  AND THE BLOCK RULE STILL EARNS ITS KEEP. A card that mounts before the prose has had a
  chance to accumulate is announced by its batch, not by its length — 445 in one callback
  with only 445 counted all turn. Without this the field could be deleted and the file
  would not notice.
*/
const straightToCard = boot(cardCfg);
straightToCard.send();
straightToCard.batch(1489);

const c1 = wrote(straightToCard);
if (c1.length !== 1) {
  problems.push(`a card arriving first announced ${c1.length} answers, expected exactly 1`);
} else if (c1[0].signal !== 'dom-answer-block') {
  problems.push(`a card arriving first announced signal "${c1[0].signal}", expected "dom-answer-block"`);
}

/* -------------------------------------------- a turn that ran no tools at all */

/*
  THE FLOOR IS THERE FOR THE NARRATION, AND A TURN WITHOUT TOOLS HAS NONE.

  320 is the smallest number clearing what an agentic turn writes on its way to the
  answer. A turn that answers straight out has nothing in front of it, so the floor buys
  no safety and costs a paragraph: reported 2026-09-09 with 263 characters of a complete
  answer on screen before the music moved.

  Measured on the surface the same day, two turns in one capture:

    with tools     p.pl-1.text-muted and [data-testid="tool-row-caret"] grew at +6 981,
                   +7 741 and +20 526 ms after the send, and the answer's first character
                   came at +23 171 — 2 645 ms after they stopped, and neither grew again
                   during the 19.5 s the answer took
    without tools  neither grew once, in the whole turn

  That second line is what this rule stands on: the absence is real, not merely unobserved.
*/
const withWork = providerFor({
  answerText: ANSWER,
  answerMinChars: 320,
  answerBlockChars: BLOCK_CHARS,
  workingText: WORK,
  answerMinCharsWithoutTools: WITHOUT_TOOLS_MIN,
});

const straight = boot(withWork);
straight.send();
straight.batch(20);

const f1 = wrote(straight);
if (f1.length !== 1) {
  problems.push(`a turn with no tool work announced ${f1.length} answers on the first 20 characters, ` +
                'expected exactly 1 — this is the reported turn');
} else if (f1[0].signal !== 'dom-answer-text') {
  problems.push(`the first growth announced signal "${f1[0].signal}", expected "dom-answer-text"`);
}

/*
  AND THE FLOOR COMES BACK THE MOMENT THE TOOLS SPEAK. Same provider, same first 20
  characters — but with a tool row growing first, which is the narration case the 320 was
  measured for. Without this the rule would duck on the sentence an agentic turn writes
  before it goes to work, which is the fault answerMinChars exists to prevent.
*/
const agentic = boot(withWork);
agentic.send();
agentic.work(9);
agentic.batch(20);

if (wrote(agentic).length) {
  problems.push('a turn that had already run tools ducked on 20 characters — the narration floor is gone');
}

agentic.batch(300);
if (wrote(agentic).length !== 1) {
  problems.push(`after the tools, 320 characters announced ${wrote(agentic).length} answers, expected exactly 1`);
}

/*
  AND IT MUST NOT LEAK. Two ways it could, and both are shut by the same line.

  A provider with no workingText cannot see its tools, so "no tools seen" there is a blind
  spot rather than an observation — chatgpt, gemini, perplexity and copilot are all in that
  position. And a provider that HAS a workingText but no measured floor of its own has not
  been asked the question at all: claude and claude-code both watch their tools, and
  claude was asked on 2026-09-09, carried the
  field for one registry version, and then took a floor of 1 instead — with the length route
  firing on the first character the no-tools route can never be reached, and a field that
  cannot fire reads like a measurement. claude-code was never asked, and on 2026-09-10 gave up its floor and its tool handle under the first-character rule. Opting in is a
  registry field, per the rule at
  the top of providers.json that everything site-specific lives there and never in code.
*/
const blind = boot(providerFor({ answerText: ANSWER, answerMinChars: 400, workingText: WORK }));
blind.send();
blind.batch(20);

if (wrote(blind).length) {
  problems.push('a provider with no workingText ducked on 20 characters — absence of tool work was ' +
                'read as an observation on a surface that cannot make it');
}

/*
  AND THE CONTRADICTORY ENTRY MUST REFUSE ITSELF. A provider naming the lower floor but no
  workingText is asking to duck on the first character of every turn, because it can never
  see a tool speak and so never leaves the no-tools state. That is a registry mistake
  rather than a surface, and the rule has to decline it rather than obey it.

  Written after the fix, not before it: run against the sensor with only the field checked
  and the workingText condition deleted, the suite stayed green — the case did not exist.
*/
const contradictory = boot(providerFor({
  answerText: ANSWER,
  answerMinChars: 400,
  answerMinCharsWithoutTools: 1,
}));
contradictory.send();
contradictory.batch(20);

if (wrote(contradictory).length) {
  problems.push('an entry naming answerMinCharsWithoutTools without a workingText ducked on 20 ' +
                'characters — it can never observe a tool, so it would do that on every turn');
}

/* ------------------------------------------- the requirement, as the entries ship */

/*
  FIRST CHARACTER, NO EXCEPTIONS, on claude and cowork — stated 2026-09-10 after the floors
  on these two had been retuned three times in two weeks and each fix had moved the fault
  somewhere else. Under "as it arrives" the music goes down when the first word of the answer
  is on screen, however long the answer, and stays down until the next send.

  Reported the same day on the build of the moment: claude chat ducked only once the message
  was finished (a short answer under its 160 floor, caught by the end-of-turn fallback), and
  cowork ducked several lines in (320, the floor that applies once the tools have spoken).

  So this is asserted against the registry AS SHIPPED rather than against a configuration
  written here — a floor put back into either entry fails the lines below, whatever number it
  is argued with. And workingText is part of it: on these two entries its only remaining job
  would be raising the music mid-turn, which the rule has no exception for.
*/
/*
  claude-code joined the same day, asked in the same words. Its answer container is
  `.prose > .contents` rather than `.standard-markdown`, and the stub below only knows the
  latter — so the behaviour half runs with the stub's selector swapped in. The field half
  reads the entry exactly as shipped, and the fields are what decide when.
*/
for (const id of ['claude', 'cowork', 'claude-code']) {
  const entry = registry.ai.find(p => p.id === id);
  if (!entry?.dom?.answerText) {
    problems.push(`${id}: no dom.answerText — the first character has nothing to be seen in`);
    continue;
  }
  for (const field of ['answerMinChars', 'answerBlockChars', 'answerMinCharsWithoutTools', 'workingText']) {
    if (entry.dom[field] !== undefined) {
      problems.push(`${id}: dom.${field} is set — under "as it arrives" the music must go down on the ` +
                    'first character of the answer and stay down, with no floor and no mid-turn restore');
    }
  }

  // The tool row grows first, the way an agentic turn opens; then one character of answer.
  const h = boot(providerFor({ ...entry.dom, answerText: ANSWER }));
  h.send();
  h.work(9);
  h.batch(1);
  if (wrote(h).length !== 1) {
    problems.push(`${id}: the first character of the answer announced ${wrote(h).length} answers, expected exactly 1`);
  }

  // And nothing after it announces again: more prose, more tool work, a card.
  h.batch(200);
  h.work(9);
  h.batch(1489);
  if (wrote(h).length !== 1) {
    problems.push(`${id}: ${wrote(h).length} announcements in one turn, expected exactly 1`);
  }
  if (h.sent.some(m => m.channel === 'vibly/ai-working')) {
    problems.push(`${id}: the tools raised the music mid-turn after the answer had begun`);
  }
}

/* ------------------------------------------------------------------------ verdict */

if (problems.length) {
  console.error('FAIL');
  for (const p of problems) console.error('  - ' + p);
  process.exit(1);
}
console.log(`OK — claude and cowork announce on the first character of the answer and never again `
  + `in the turn; the block rule (${BLOCK_CHARS} in one batch) and the no-tools floor still hold where `
  + `an entry opts in`);
