/**
 * Checks that each tier 2 provider's stop button selector matches the markup that was
 * actually measured on the page.
 *
 * This is the layer `verify-stop-settle.mjs` stubs away. That test asks whether the
 * watcher reacts once the button is up, and it answers with a `querySelector` that
 * compares the selector to itself — `sel === config.dom.stopButton`. A selector that
 * matches nothing on the real page passes it every time.
 *
 * The failure that produced this file, measured on Cowork 2026-08-27: the registry
 * asked for `button[data-testid="chat-input-stop"]` and the button carries no
 * `data-testid` at all. Under tier 2 there is no network signal to fall back on, and
 * Cowork's `confirmWithinMs: 0` means no undo either — so the completion signal simply
 * disappeared. The music went up on send and never came down again, for the whole life
 * of the tab, with `sent: enter` still in the console looking healthy.
 *
 * A fixture is a measurement, not a guess. Providers without one are reported as
 * unmeasured and are NOT asserted — a fabricated fixture would turn this test into a
 * copy of the registry that agrees with itself, which is the very thing that let the
 * fault through.
 *
 *   node tools/verify-stop-selectors.mjs
 */

import { readFileSync } from 'node:fs';

const problems = [];
const url = p => new URL(p, import.meta.url);
const registry = JSON.parse(readFileSync(url('../extension/src/registry/providers.json'), 'utf8'));

/**
 * Stop buttons as they were found on the page, attribute for attribute.
 *
 * `at` is the day it was read off a live turn. Anything not measured is absent rather
 * than approximated.
 */
const FIXTURES = {
  cowork: {
    at: '2026-08-27',
    how: 'read off a live turn in the page console while the answer was being written',
    tag: 'button',
    attrs: {
      'type': 'button',
      'data-cds': 'Button',
      'data-cds-icon-only': '',
      'data-cds-ghost': '',
      'class': 'cds-reset group/btn relative isolate inline-flex shrink-0 items-center justify-center gap-1.5 whitespace-nowrap select-none cursor-[var(--cds-cursor-interactive)] aria-disabled:cursor-default data-[disabled]:cursor-default border-0 outline-none focus-visible:outline-hidden [&[data-initial-focus]:focus]:outline-hidden rounded h-control font-sans text-body [&:disabled:not([aria-busy])]:opacity-disabled disabled:pointer-events-none transition-shadow duration-fast text-primary font-normal aria-pressed:text-accent focus-visible:shadow-focus [&[data-initial-focus]:focus]:shadow-focus aspect-square w-control px-0',
      'aria-label': 'Stop response',
      // Generated per render — `_r_p2_` on the turn that was measured. Never selectable.
      'id': '_r_p2_',
      'data-trigger-disabled': '',
    },
    // Seven anonymous divs up to the composer, not one carrying a data-testid. There is
    // no structural anchor to hang a selector on, which is why the label is the handle.
    ancestors: 'button < div < div < div < div < div < div',
  },

  /*
    Read off the live element on 2026-09-01, and it settles what the entry had argued
    from a single earlier sighting: the label is Swedish. `Avbrottsmeddelande` is both
    localised and a poor description of the button, so `data-testid` is the only sane
    handle — which is what the entry already said, now with the markup behind it.
  */
  copilot: {
    at: '2026-09-01',
    how: 'read off four live turns with tools/inspect-ai-provider.js, Swedish interface',
    tag: 'button',
    attrs: {
      'type': 'button',
      'data-testid': 'stop-button',
      'aria-label': 'Avbrottsmeddelande',
      'title': 'Avbrottsmeddelande',
      'class': 'relative flex items-center text-accent-550 fill-accent-550 active:text-accent-450/80 active:fill-accent-450/80 dark:text-accent-850 dark:fill-accent-850 dark:ac',
    },
    // Truncated by the instrument at 160 characters, which is why the class string ends
    // mid-token. It is recorded as read; no selector here leans on it.
    ancestors: 'button < div.flex.items-center < div.relative.bottom-0',
  },
};

// ------------------------------------------------------------ a small matcher

/**
 * Matches `tag[attr="value"]`, `tag[attr]` and `tag[attr*="value"]`, and refuses
 * everything else out loud.
 *
 * Refusing is the point. A matcher that silently returns false on a selector shape it
 * does not understand reports every provider as broken; one that silently returns true
 * reports none. Both are worse than stopping.
 */
function matches(selector, fixture) {
  const m = /^([a-z]+)((?:\[[^\]]+\])*)$/i.exec(selector.trim());
  if (!m) throw new Error(`the matcher does not understand the selector ${selector}`);

  const [, tag, rest] = m;
  if (tag.toLowerCase() !== fixture.tag.toLowerCase()) return false;

  for (const clause of rest.match(/\[[^\]]+\]/g) ?? []) {
    const body = clause.slice(1, -1);
    const eq = /^([A-Za-z0-9_:-]+)(\*?=)"([^"]*)"$/.exec(body);
    const bare = /^([A-Za-z0-9_:-]+)$/.exec(body);

    if (bare) {
      if (!(bare[1] in fixture.attrs)) return false;
      continue;
    }
    if (!eq) throw new Error(`the matcher does not understand the clause ${clause} in ${selector}`);

    const [, name, op, value] = eq;
    if (!(name in fixture.attrs)) return false;
    const actual = fixture.attrs[name];
    if (op === '=' && actual !== value) return false;
    if (op === '*=' && !actual.includes(value)) return false;
  }
  return true;
}

// ------------------------------------------------------------ the check

const tier2 = (registry.ai ?? []).filter(p => p.completion === 'dom');
if (!tier2.length) problems.push('no provider has completion "dom" — this test has nothing to guard');

const unmeasured = [];

for (const provider of tier2) {
  const selector = provider.dom?.stopButton;
  if (!selector) {
    problems.push(`${provider.id} has completion "dom" but no dom.stopButton — tier 2 has no signal at all`);
    continue;
  }

  // A bare tag selector matches every button on the page, which is not detection but
  // noise wearing its clothes. It would also turn this test green without fixing
  // anything, so it is refused before the fixture is consulted.
  if (!selector.includes('[')) {
    problems.push(`${provider.id}: dom.stopButton is ${selector}, with no attribute to tell that button from any other on the page`);
    continue;
  }

  const fixture = FIXTURES[provider.id];
  if (!fixture) { unmeasured.push(provider.id); continue; }

  if (!matches(selector, fixture)) {
    const has = Object.keys(fixture.attrs).join(', ');
    problems.push(
      `${provider.id}: the registry asks for ${selector}, and the button measured ` +
      `${fixture.at} does not match it.\n` +
      `      the element is <${fixture.tag}> with: ${has}\n` +
      `      aria-label = ${JSON.stringify(fixture.attrs['aria-label'] ?? null)}\n` +
      `      data-testid = ${JSON.stringify(fixture.attrs['data-testid'] ?? null)}\n` +
      `      ancestors: ${fixture.ancestors}`);
  }
}

// ------------------------------------------------------------ report

if (unmeasured.length) {
  console.log(`unmeasured, not asserted: ${unmeasured.join(', ')}`);
}

// ------------------------------------------------- the answer container

/*
  `dom.answerText` says where the ANSWER is written, as opposed to where the turn is
  running. It is the signal duckAt:on-response-start acts on, and it can fail in two
  directions that look nothing alike:

  - matching nothing, and the music never goes down at all;
  - matching the working phase, and it goes down fifty seconds early, which is the
    fault this field was added to fix.

  So both directions are asserted against the same measurement. The fixture is the DOM
  paths recorded by tools/inspect-ai-provider.js on cowork, 2026-08-28, split by which
  phase of the turn they grew in. A path is not markup, so this is a narrower check than
  the one above — it can tell whether the selector's class appears where the answer was
  and not where the tools were, which is exactly the mistake worth catching.
*/
/**
 * Does `selector` match anywhere in a recorded DOM path?
 *
 * A path is what tools/inspect-ai-provider.js records: three levels of ancestry, each
 * written as `tag.class.class` or `tag[attr="value"]`. That is less than the real tree,
 * so this can only answer for the levels captured — a selector matching an ancestor
 * further up is neither confirmed nor refuted here, and the registry note says so.
 *
 * Substring matching was the first version and was wrong twice over: `.prose` would have
 * matched `a.prose-link`, and `.prose > .contents` would have matched nothing at all.
 * Both mattered — claude-code's answer container IS `.prose > .contents`, and the class
 * `.contents` alone also appears fifteen seconds earlier in the working phase, on an
 * element whose parent is not `.prose`. Telling those two apart is the entire job.
 */
function classesOf(segment) {
  // Attributes are not classes, with one exception: `[class~="x"]` IS a class, and it is
  // how a class carrying a slash is written without escaping it three times over —
  // `group/tool` reaches CSS through JSON and JS, and every layer wants its own backslash.
  const [head] = segment.split('[');
  const parts = head.split('.');
  const classes = parts.slice(1).filter(Boolean);
  for (const m of segment.matchAll(/\[class~="([^"]+)"\]/g)) classes.push(m[1]);

  /*
    Every other attribute is kept as an attribute. Added 2026-09-01 with copilot, whose
    answer container has no class worth naming — the handles on that surface are
    data-testid, which is also what makes them language-independent. Until then every
    answerText was class-based and this half of the comparison did not exist, so an
    attribute selector matched nothing at all and looked like a broken selector.

    `class~=` is excluded by the regex itself: it needs the `~`, and this one does not
    allow it.
  */
  const attrs = {};
  for (const m of segment.matchAll(/\[([a-zA-Z-]+)="([^"]*)"\]/g)) attrs[m[1]] = m[2];

  return { tag: parts[0], classes, attrs, raw: segment };
}

/**
 * Every class and attribute the compound asks for is present, and the tag agrees if one
 * was given.
 */
function compoundMatches(compound, segment) {
  const want = classesOf(compound);
  const have = classesOf(segment);
  if (want.tag && want.tag !== have.tag) return false;
  const wantsAttrs = Object.keys(want.attrs).length;
  if (!want.classes.length && !want.tag && !wantsAttrs) return false;
  if (!want.classes.every(c => have.classes.includes(c))) return false;
  return Object.entries(want.attrs).every(([k, v]) => have.attrs[k] === v);
}

/**
 * `A > B` is an adjacent pair; `A B` is a descendant at any depth within the path.
 *
 * The descendant form arrived with perplexity on 2026-09-01, and it is the selector
 * doing real work rather than a convenience: `.prose` alone matches an older turn's
 * lazily-hydrating maths, and `.prose p` does not. A matcher that could not express the
 * difference could not hold the measurement that forced it.
 *
 * Both forms are still limited by what a path holds — three levels — so a chain reaching
 * further up is neither confirmed nor refuted here. That is stated per fixture where it
 * applies, exactly as claude-code's answer list already does.
 */
function parseChain(alternative) {
  const raw = alternative.trim().split(/\s*(>)\s*|\s+/).filter(Boolean);
  const chain = [{ compound: raw[0], child: false }];
  for (let i = 1; i < raw.length; i++) {
    if (raw[i] === '>') chain.push({ compound: raw[++i], child: true });
    else chain.push({ compound: raw[i], child: false });
  }
  return chain;
}

function pathMatches(selector, path) {
  const segments = path.split('>').map(s => s.trim());

  for (const alternative of selector.split(',').map(s => s.trim()).filter(Boolean)) {
    const chain = parseChain(alternative);

    const step = (ci, si) => {
      if (ci === chain.length) return true;
      const { compound, child } = chain[ci];
      if (child) {
        return si < segments.length
          && compoundMatches(compound, segments[si])
          && step(ci + 1, si + 1);
      }
      for (let k = si; k < segments.length; k++) {
        if (compoundMatches(compound, segments[k]) && step(ci + 1, k + 1)) return true;
      }
      return false;
    };

    if (step(0, 0)) return true;
  }
  return false;
}

const ANSWER_FIXTURES = {
  cowork: {
    measuredAt: '2026-08-28',
    // Everything that grew from 50820 ms onwards — the answer itself.
    answer: [
      'div._blocks_fp3b6_47.standard-markdown > p.font-claude-response-body.break-words > span._animating_fp3b6_10',
      'div > div._blocks_fp3b6_47.standard-markdown > p.font-claude-response-body.break-words',
      'div > div._blocks_fp3b6_47.standard-markdown > ul.[li_&]:mb-0.[li_&]:mt-1',
      'div._blocks_fp3b6_47.standard-markdown > ul.[li_&]:mb-0.[li_&]:mt-1 > li.font-claude-response-body.whitespace-normal',
      'div._blocks_fp3b6_47.standard-markdown > p.font-claude-response-body.break-words > strong',
    ],
    // Everything that grew between the stop button at 273 ms and the answer — the tools.
    working: [
      'div.mt-6.flex > div[data-testid="session-status-line"] > div.ml-2.pb-1.5',
      'span.inline-flex.items-center > span.inline-grid.min-w-0 > span.timeline-status-layer.timeline-status-enter',
      'div.flex.flex-row > div.flex.items-center > span[data-testid="tool-row-caret"]',
      'button.group/row.flex > div.flex.flex-row > p.pl-1.text-muted',
      'div.row-start-1.col-start-1 > div.relative > div.absolute.inset-x-0',
      'div[role="feed"] > div[data-testid="transcript-sizer"] > div[data-testid="transcript-row"]',
    ],
  },

  /*
    Measured 2026-08-29 with tools/inspect-ai-provider.js over three turns, the first of
    them a web search, and confirmed with a probe mirroring `grewInside`. On that turn
    the response headers landed at 1293 ms, the tool row grew at 2844 ms and the first
    character of the answer arrived at 7297 ms — six seconds of ducked music for a search
    nobody was reading, which is the fault the entry exists to fix.

    claude.ai shares `.standard-markdown` with cowork and nothing with claude-code, which
    is the opposite of what the Code entry warns about and worth stating: the surfaces
    have to be measured one at a time, and two of these three happen to agree.
  */
  claude: {
    measuredAt: '2026-09-01',
    // Everything that grew from 7297 ms onwards — the answer itself.
    answer: [
      'div._blocks_fp3b6_47.standard-markdown > p.font-claude-response-body.break-words > span._animating_fp3b6_10',
      'div > div._blocks_fp3b6_47.standard-markdown > p.font-claude-response-body.break-words',
      'div > div._blocks_fp3b6_47.standard-markdown > ul.[li_&]:mb-0.[li_&]:mt-1',
      'div._blocks_fp3b6_47.standard-markdown > p.font-claude-response-body.break-words > strong',
      'div._blocks_fp3b6_47.standard-markdown > p.font-claude-response-body.break-words > em',
      // 2026-09-01: headings, lists and tables from the agentic turn, all answer content.
      'div.prose > div._blocks_fp3b6_47.standard-markdown > h3',
      'div._blocks_fp3b6_47.standard-markdown > h3 > span._animating_fp3b6_10',
      'div._blocks_fp3b6_47.standard-markdown > ul > li',
      'div._blocks_fp3b6_47.standard-markdown > ol > li',
      'div.prose > div._blocks_fp3b6_47.standard-markdown > div.md-table-scroll.prose-scroll',
      /*
        2026-09-09, and the hashes moved exactly as the entry says they would:
        _blocks_fp3b6_47 is now _blocks_4za3l_47 and _animating_fp3b6_10 is
        _animating_4za3l_10. Both spellings are kept — the old one is a real reading of
        a real build, and a fixture is a record rather than a description of today.
        `.standard-markdown` is what survived, which is the whole argument for it.
      */
      'div.prose > div._blocks_4za3l_47.standard-markdown > p',
      'div._blocks_4za3l_47.standard-markdown > p > span._animating_4za3l_10',
      'div._blocks_4za3l_47.standard-markdown > p > strong',
      'div.prose > div._blocks_4za3l_47.standard-markdown > div.md-table-scroll.prose-scroll',
    ],
    /*
      Everything that grew between the stop button at 329 ms and the answer — the search.
      THE TRAP IS `timeline-status-layer`, which grew at 6573 ms, 700 ms BEFORE the answer
      began. As a working handle it would raise the music exactly as it needed to come
      down, which is what [data-testid="session-status-line"] already was on cowork twice.
    */
    working: [
      'div.flex.flex-col > div > div.flex.flex-row',
      'button.group/row.flex > div.flex.flex-row > p.pl-1.text-muted',
      'div.flex.flex-row > div.flex.items-center > span.truncate.min-w-0',
      'div.font-claude-response.relative > div.pt-4.pb-4 > div.relative.font-ui',
      'span.inline-flex.items-center > span.inline-grid.min-w-0 > span.timeline-status-layer',
      'div.group.relative > div.font-claude-response.relative > div.message-fade-up',
      'div[role="feed"] > div[data-testid="transcript-sizer"] > div[data-testid="transcript-row"]',
      /*
        THE AGENTIC TURN of 2026-09-01: half a minute of tool work before a single
        character of answer, and these are the paths that carried it.

        THE LAST ONE IS THE NEAR MISS. `a.group/row.flex` is a chat-history link in the
        sidebar and it grew 65 characters mid-turn. It carries the same Tailwind group
        name as the tool row, so `.group/row` on its own would match it — which is why
        `dom.workingText` says `button[class~="group/row"]` and the tag is not decoration.
        Sidebar links grow when the conversation list updates, and that is not bound to
        the working phase; workingText raises the music.
      */
      'div.group.relative > div.font-claude-response.relative > div',
      'div > div.flex.flex-col > div',
      'span.inline-flex.items-center > span.inline-grid.min-w-0 > span.timeline-status-layer.timeline-status-enter',
      'div.row-start-1.col-start-1 > div.relative > div.absolute.inset-x-0',
      'div.flex.items-center > span.relative.truncate > span',
      'div.group/titem.flex > div.flex-1.min-w-0 > a.group/row.flex',
      /*
        2026-09-09, and the reason the entry moved to a testid. Not one path in this
        capture carries `group/row` — on the live page `[class~="group/row"]` matched
        zero elements in every tag, so the two selectors above had been matching nothing
        since some rebuild after 2026-09-01. The suite did not notice, and could not:
        the fixture it checks against is the older capture, where they did match.

        `div[data-testid="TurnStatus"]` is the handle now, and it covers more than the
        old one did — the status text carries tool work AND the extended-thinking
        summary, growing nine times on the search turn and five on the thinking turn.
        The text itself sits four levels under it, which is why only the paths that
        literally hold the testid can hold the selector here.
      */
      'div[data-testid="TurnStatus"] > div.flex.min-w-0 > button.cds-reset.-ms-1',
      'div.min-w-0.[--msg-block-radius:initial] > div[data-testid="TurnStatus"] > span[role="status"]',
      'div[data-testid="TurnStatus"] > div.flex.min-w-0 > span.inline-flex.min-w-0',
      'span.flex.min-w-0 > span.group/morph.inline-grid > span.col-start-1.row-start-1',
      'span.inline-flex.min-w-0 > span.inline-flex.min-w-0 > span.shrink-0.text-muted',
      'div[data-testid="transcript-trailing"] > div.flow-root > div.mb-1.mt-[var(--msg-gap,1.5rem)]',
      'div.relative.w-full > div[data-testid="chat-column"] > div[role="status"]',
    ],
  },

  'claude-code': {
    measuredAt: '2026-08-28',
    /*
      Only the paths that carry the whole `.prose > .contents` pair within the three
      levels the instrument records. The answer also grows in places like
      `div.contents > p > span._wordAnimating_fp3b6_12`, where `.prose` is a level above
      what was captured — `closest` finds it on the real page, but this fixture cannot
      say so and must not pretend to.
    */
    answer: [
      'div.prose > div.contents > p',
      'div.prose > div.contents > h3',
      'div.prose > div.contents > ul',
      'div.prose > div.contents > ol',
    ],
    /*
      THE FIRST ENTRY IS THE TRAP. A second `.contents` grows at 7544 ms, fifteen seconds
      before the answer, and it is what a selector of `.contents` alone would fire on.
      Its parent is `div.flex.flex-col`, not `.prose`, and that is the only thing telling
      the two apart.
    */
    working: [
      'div.flex.flex-col > div.contents > div.flex.flex-col',
      'button.relative.group/tool > span.group/morph.inline-grid > span.col-start-1.row-start-1',
      'span.group/morph.inline-grid > span.col-start-1.row-start-1 > span.text-body.epitaxy-text-shine',
      'div.flex.flex-col > button.relative.group/tool > span.sr-only',
      'div[data-testid="transcript-sizer"] > div > div[data-testid="transcript-row"]',
      'span.inline-flex.items-center > span.inline-flex.items-center > span.inline-flex',
    ],
  },

  /*
    Measured 2026-09-01 with tools/inspect-ai-provider.js over three turns, the last of
    them a web search that ended in a chart. The response headers landed 767 ms after the
    send and the first character of the answer at 3227 ms — two and a half seconds of
    ducked music for a search, against 632 and 277 ms on the two turns that ran no tools.

    CHATGPT IS THE ONE SURFACE WHERE THE CONTAINER IS CLEAN, and it is why this entry
    carries no answerMinChars. On cowork and claude the narration shares markup with the
    answer, which is why both carried a threshold until 2026-09-10 — they now announce on
    the first character by requirement, see verify-answer-block.mjs.
    Here the working phase is a shimmer in a sibling
    subtree and the search result is a recharts widget that labels itself `not-prose`;
    nothing measured writes into the answer container before the answer does.
  */
  /*
    Measured 2026-09-01 over three turns. Perplexity searches before every answer, so
    every turn has a working phase and the fault never hides: headers at 2366 ms against
    an answer at 6148 ms on a plain question, and 2131 ms against 30366 ms on a
    multi-step one.

    THE SELECTOR IS `.prose p` AND NOT `.prose`, and `lateGrowth` below is what holds it. KaTeX hydrates lazily long after its own turn closed — `span.katex-display`
    inside an EARLIER turn's `.prose` gained 96 characters at a time, seventeen times over
    39 seconds, and one of those landed 101 ms after the next send. `.prose` would duck
    there: earlier than the headers it replaces, on a turn whose answer was half a minute
    away. The maths is not in a paragraph, so a paragraph-scoped selector cannot see it.

    The re-mount guard does not help. It asks whether an arriving container is the newest
    on the page; this is growth inside a container that was already there.
  */
  /*
    Measured 2026-09-01 over four turns, and copilot is the only tier 2 surface with an
    answer container. With no network to fall back on the stop button WAS the response
    signal, and it appeared 330, 688, 672 and 867 ms after the send against answers at
    1567, 944, 3640 and 3880 ms.

    THE SELECTOR IS SCOPED TO `highlighted-chats`, and `working` below is why. Copilot
    moves a finished turn into `backstage-chats` when the next one starts: a whole
    `ai-message` arrived there carrying 3436 characters 85 ms after the third send. An
    unscoped `[data-testid="ai-message-body"]` finds a container inside that arriving
    node. The newest-container rule would probably catch it — probably, because it holds
    only if backstage precedes highlighted in document order, and nothing in the capture
    reads that. Scoping makes the question moot.

    THE ANSWER PATHS ARE JOINED from four the instrument recorded separately, overlapping
    on `div.pt-3.pb-6`, `ai-message` and `ai-message-body`. The real ancestry is six
    levels and the instrument records three, so the chain is a reading of four
    measurements rather than one path anybody saw whole.
  */
  /*
    Measured 2026-09-01 over four turns, the last of them stopped during thinking. Gemini
    has the longest silent stretch of any surface here that is not agentic: a thinking
    phase runs before every answer, and the first character arrived 7996, 13360 and
    14607 ms after the send.

    THE THINKING TEXT IS OUTSIDE THE PANEL, which is why there is no answerMinChars.
    `thinking-overlay` is a sibling of `structured-content-container`, not an ancestor of
    the markdown panel, so nothing measured writes into the container before the answer.

    THE SELECTOR NAMES THE STREAMING MARKER, and `lateGrowth` below is why. Gemini tags
    text as it arrives — `p.pending`, `span.pending`, `p.animating` — and drops those
    classes when the turn finishes. A bare `.markdown-main-panel` reaches the re-render of
    the PREVIOUS answer, which lands 64 ms after the next send carrying thousands of
    characters. The fourth surface to need this care, and the fourth shape it takes.
  */
  gemini: {
    measuredAt: '2026-09-01',
    // Everything that grew from 7996, 13360 and 14607 ms onwards — the answer itself.
    answer: [
      'message-content.ng-star-inserted > div.markdown.markdown-main-panel > p.pending',
      'message-content.ng-star-inserted > div.markdown.markdown-main-panel > ul.pending',
      'div.markdown.markdown-main-panel > p.first-token.animating > span.pending',
      'div.markdown.markdown-main-panel > p.animating > span.pending',
      'div.markdown.markdown-main-panel > p.pending > span.pending',
      'div.markdown.markdown-main-panel > p.animating > b.pending',
      'div.markdown.markdown-main-panel > ul.animating > li.pending',
    ],
    /*
      The thinking phase, and the user's own query echoing back into the transcript. None
      of it is in the markdown panel; the point of listing it is that the selector cannot
      reach any of it.
    */
    working: [
      'div.thinking-container.gds-body-l > div[data-testid="thinking-overlay-content"] > span.ng-star-inserted',
      'html > body.enable-lm-loading-animation.lr26 > div.cdk-live-announcer-element.cdk-visually-hidden',
      'div.response-content.ng-tns-c873965239-12 > div > h6.cdk-visually-hidden.ng-star-inserted',
      'span.horizontal-container.ng-star-inserted > div.query-text.gds-body-l > p.query-text-line.ng-star-inserted',
      'infinite-scroller[data-testid="chat-history-container"] > pending-request.conversation-container.ng-star-inserted > user-query.ng-star-inserted',
    ],
    /*
      The previous answer being re-rendered into the persistent conversation container as
      the next turn starts: 6368 characters 64 ms after the third send, 2230 characters
      121 ms after the fourth, and 3184 more when the second turn finished.

      Every one of them landed in a PLAIN `p` — no `.pending`, no `.animating`. That is
      the whole difference between this path and the answer paths above, and it is why a
      bare `.markdown-main-panel` fails here while the selector passes.
    */
    lateGrowth: [
      'message-content.ng-star-inserted > div.markdown.markdown-main-panel > p',
    ],
  },

  copilot: {
    measuredAt: '2026-09-01',
    // Everything that grew from 1567, 944, 3640 and 3880 ms onwards.
    answer: [
      'div[data-testid="highlighted-chats"] > div.pt-3.pb-6 > div[data-testid="ai-message"] > div[data-testid="ai-message-body"] > div.space-y-3.mt-3 > div.group/ai-message-item.space-y-3',
      'div[data-testid="highlighted-chats"] > div.pt-3.pb-6 > div[data-testid="ai-message"] > div[data-testid="ai-message-body"] > div.space-y-3.mt-3 > p',
    ],
    /*
      The working phase, and the last entry is the trap. `backstage-chats` is where a
      finished turn goes when the next one begins, and it arrives whole and huge — 3436
      characters 85 ms after a send, 3779 more 163 ms after the next. It carries no
      `highlighted-chats` ancestor, which is the whole reason the selector names one.

      The tool status row is the reason for `answerMinChars`, not for a `workingText`:
      it sits INSIDE the message body, so it counts toward the threshold rather than
      resetting it.
    */
    working: [
      'div.group/ai-message-item.space-y-3 > div.relative.isolate > div.overflow-hidden.pb-1',
      'div.pt-3.pb-6 > div[data-testid="ai-message"] > div.mt-3',
      'div.sr-only > div > div[aria-label="Genererar svar..."]',
      'div[data-testid="backstage-chats"] > div.pt-16.mb-8 > div[data-testid="ai-message"]',
      /*
        The same arrival, one level deeper, and it is the entry that actually fails an
        unscoped selector. Joined from the path above and
        `div[data-testid="ai-message"] > div[data-testid="ai-message-body"] > div.pt-1`
        recorded on the live side of the same capture: an `ai-message` contains an
        `ai-message-body`, and backstage holds the same component the live turn does.
        A reading of two measurements about one component, not a guess about a fourth level.
      */
      'div[data-testid="backstage-chats"] > div.pt-16.mb-8 > div[data-testid="ai-message"] > div[data-testid="ai-message-body"]',
    ],
  },

  perplexity: {
    measuredAt: '2026-09-01',
    // Everything that grew from 6148 ms (turn 1) and 30366 ms (turn 2) onwards.
    /*
      Only the paths that carry both halves of `.prose p` within the three levels the
      instrument records. The answer also grows in list items —
      `ol.marker:text-secondary.list-decimal > li.py-0.my-0 > p.my-2.[&+p]:mt-4` and the
      `ul` beside it — where `.prose` sits a level above what was captured. `closest`
      finds it on the real page; this fixture cannot say so and must not pretend to.
    */
    answer: [
      'div > div.prose.dark:prose-invert > p.my-2.[&+p]:mt-4',
      'div.prose.dark:prose-invert > p.my-2.[&+p]:mt-4 > strong',
      'div.prose.dark:prose-invert > p.my-2.[&+p]:mt-4 > span.citation.inline',
    ],
    /*
      The search phase, plus the KaTeX trap. The last entry grew 101 ms after the third
      send, with no answer for the rest of the capture — the turn was stopped. It is the
      reason the selector names `p`.

      The search step labels sit in `_sharedDuration_orhia_1._defaultShimmer_orhia_9`,
      a CSS module hash, so that wrapper is not a handle for anything either.
    */
    working: [
      'div._sharedDuration_orhia_1._defaultShimmer_orhia_9 > div.flex.min-w-0 > span.min-w-0.truncate',
      'div.flex.h-5 > div._sharedDuration_orhia_1._defaultShimmer_orhia_9 > div.flex.min-w-0',
      'div.flex.items-center > div.flex.min-w-0 > div.flex.h-5',
      'div.flex.items-center > div.ml-auto.shrink-0 > div.flex-none.text-xs',
      'div.flex.flex-col > div.flex.flex-col > div.contents',
      'div.overflow-hidden.relative > div.relative.min-w-0 > div',
      'div.overflow-x-auto > div > span.katex-display',
    ],
    /*
      Growth INSIDE the answer container that is not an answer arriving, which no
      `working` path can express: it belongs to a turn that already finished.

      The path is joined from two the instrument recorded separately in the same capture
      — `div > div.prose.dark:prose-invert > div.overflow-x-auto` at 58149 ms and
      `div.overflow-x-auto > div > span.katex-display` at 59091 ms. They overlap on
      `div.overflow-x-auto`, so the chain is a reading of two measurements rather than a
      guess; the instrument records three levels and this ancestry is four.
    */
    lateGrowth: [
      'div.prose.dark:prose-invert > div.overflow-x-auto > div > span.katex-display',
    ],
  },

  chatgpt: {
    measuredAt: '2026-09-01',
    // Everything that grew from 3227 ms onwards — the answer itself.
    answer: [
      'div.flex.w-full > div.streaming-animation.markdown > p',
      'div.min-h-8.text-message > div.flex.w-full > div.streaming-animation.markdown',
      'div.streaming-animation.markdown > p > strong',
      'div.streaming-animation.markdown > p > span.contents',
      // Second capture, 2026-09-01: maths and tables are answer content and land inside.
      'div.flex.w-full > div.streaming-animation.markdown > h3',
      'div.flex.w-full > div.streaming-animation.markdown > span[role="math"]',
      'div.streaming-animation.markdown > span[role="math"] > span.katex-display',
      'div.flex.w-full > div.streaming-animation.markdown > div.group.TyagGW_tableContainer',
    ],
    /*
      Everything that grew between the stop button at 316 ms and the answer at 3227 ms.
      `.text-message` is the near miss worth keeping: it is an ancestor of the answer on
      one path and grew on its own at 3174 ms on another, so a selector reaching for it
      fires 53 ms early and on every user message besides.

      NOT A WORKING PATH, and recorded here because no list on this fixture can hold it:
      the finished answer is swapped into `div.markdown.prose` at 5547 ms, and every
      earlier turn in the transcript sits in one of those. `.markdown` alone therefore
      matches answers this turn never wrote — which is the cowork re-mount fault, and
      the reason the selector names `.streaming-animation` instead.
    */
    working: [
      'div.flex.min-h-0 > div > div',
      'div.mx-auto.flex-1 > div.flex.max-w-full > div.flex.flex-col',
      'div.flex.flex-col > div.inline-flex.items-center > span.loading-shimmer-tertiary.text-token-text-tertiary',
      'div.YlkxtG_TransitionItem.w-full > div.flex.items-start > div.block.relative',
      'div.mx-auto.flex-1 > div.flex.max-w-full > div.min-h-8.text-message',
      'body > div[role="status"] > span',
      /*
        THE THINKING PHASE, from the second capture of 2026-09-01 — a reasoning turn that
        thought and searched for 10.3 seconds before answering. These are the paths that
        carried it, and the point of listing them is that NONE holds `.streaming-animation`:
        that is the whole argument for this entry shipping without an answerMinChars.

        The containers are CSS module hashes and are not handles for anything. The cot-v5
        testids beside them are the unhashed names, for whoever measures workingText.
      */
      'div.flex.flex-col > div.fKQ0lq_Layout.w-full > div.fKQ0lq_TransitionItem.w-full',
      'div.YlkxtG_TransitionItem.w-full > div.flex.items-start > span[data-testid="cot-v5-tool-icon-pile"]',
      'div.flex.items-start > span[data-testid="cot-v5-tool-icon-pile"] > img[data-testid="cot-v5-favicon"]',
      'div.text-token-text-tertiary.flex > div.pointer-events-none.contents > div.flex.flex-col',
      'div.fKQ0lq_TransitionItem.WlXitW_TransitionGroupChild > div.select-none.active:select-auto > button.flex.items-center',
    ],
  },
};

for (const provider of registry.ai ?? []) {
  const selector = provider.dom?.answerText;
  const fixture = ANSWER_FIXTURES[provider.id];

  /*
    Absent is allowed — the field only exists where it has been measured. PRESENT AND
    EMPTY is not: it reads as a decision that was made and then lost, and it disables the
    signal in exactly the way an absent field does, silently.
  */
  if (selector === undefined) {
    if (fixture) problems.push(`${provider.id} has a measured answer container but no dom.answerText`);
    continue;
  }
  if (!String(selector).trim()) {
    problems.push(`${provider.id}: dom.answerText is present but empty`);
    continue;
  }
  if (!fixture) {
    problems.push(`${provider.id} carries dom.answerText with no measurement behind it — ` +
                  'a selector nobody has seen match is a guess in the clothes of a measurement');
    continue;
  }

  /*
    A hashed class is the trap this repo has already walked into once. `_blocks_fp3b6_47`
    and `_animating_fp3b6_10` are CSS module output and change on any rebuild; the day
    they do, detection stops with nothing in the log to say why.
  */
  for (const cls of selector.split(/[\s,>]+/).filter(Boolean)) {
    if (/^\._[a-z0-9]+_[a-z0-9]{4,}_\d+$/i.test(cls)) {
      problems.push(`${provider.id}: ${cls} is a CSS module hash and will not survive a rebuild`);
    }
  }

  /*
    A bare tag is never a handle. `button` matches every button on the page — the stop
    button, the send button, every tool row — and the fixture cannot say so, because it
    holds ten paths and not the whole document. So this is a rule about the selector
    rather than a comparison against the measurement.
  */
  for (const [field, value] of [['answerText', selector], ['workingText', provider.dom?.workingText]]) {
    if (!value) continue;
    for (const alt of String(value).split(',')) {
      for (const compound of alt.split('>')) {
        const c = compound.trim();
        if (c && !/[.\[]/.test(c)) {
          problems.push(`${provider.id}: ${field} contains the bare tag \`${c}\` — ` +
                        'a selector with no class or attribute matches far more than was measured');
        }
      }
    }
  }

  const hits = p => pathMatches(selector, p);

  if (!fixture.answer.some(hits)) {
    problems.push(`${provider.id}: ${selector} matches none of the ${fixture.answer.length} ` +
                  `paths the answer grew in on ${fixture.measuredAt} — the music would never go down`);
  }
  /*
    Growth inside the container that is NOT the answer arriving. Perplexity is the first
    provider to need this: a finished turn'''s maths keeps hydrating into its own container
    for half a minute, and one such arrival landed 101 ms into the NEXT turn. A selector
    matching it ducks before the turn it belongs to has written anything.
  */
  const late = (fixture.lateGrowth ?? []).filter(hits);
  if (late.length) {
    problems.push(`${provider.id}: ${selector} matches ${late[0]}, which grew after its own ` +
                  'turn had ended — it would duck on an older answer re-rendering');
  }

  const early = fixture.working.filter(hits);
  if (early.length) {
    problems.push(`${provider.id}: ${selector} also matches the working phase (${early[0]}) — ` +
                  'the music would go down while the tools are still running');
  }

  /*
    And its mirror. `workingText` is what brings the music back mid-turn on a surface
    where the answer is interleaved — Code writes a sentence, runs commands, writes the
    real answer. It has to match the working phase and must NOT match the answer, or the
    volume would come back up while the answer is being read, which is the opposite of
    the whole mode.

    Optional by design: cowork has none, because its obvious candidate also grows after
    the answer is finished. A provider without one keeps announcing the answer once per
    turn, which is right where a turn does not interleave.
  */
  const working = provider.dom?.workingText;
  if (working === undefined) continue;
  if (!String(working).trim()) {
    problems.push(`${provider.id}: dom.workingText is present but empty`);
    continue;
  }

  const worksIn = p => pathMatches(working, p);
  if (!fixture.working.some(worksIn)) {
    problems.push(`${provider.id}: workingText ${working} matches none of the ` +
                  `${fixture.working.length} paths the tools grew in on ${fixture.measuredAt} — ` +
                  'the music would never come back mid-turn');
  }
  const inAnswer = fixture.answer.filter(worksIn);
  if (inAnswer.length) {
    problems.push(`${provider.id}: workingText ${working} also matches the answer ` +
                  `(${inAnswer[0]}) — the music would come back while it is being read`);
  }
}

// ------------------------------------------------- the answer-length threshold

/*
  `answerMinChars` is what separates the model narrating its work from the model
  answering, on a surface where the two are the same markup. It is a number and not a
  selector, so the fixtures above say nothing about it — but the two ways it goes wrong
  are worth naming, and both are visible from the value alone.

  Too low and narration ducks: on Code the opening sentence measured about 120
  characters. Too high and the answer never does, or does so late that the point is lost —
  the paragraph reached 482 characters 4.1 seconds in, so every 100 characters is roughly
  another second of the answer read over music.

  A provider without the field announces the first character, which is right wherever the
  answer is the only prose in the turn. Present and not a number is not a choice, it is a
  typo that disables nothing and silently rounds to 1.
*/
for (const provider of registry.ai ?? []) {
  const min = provider.dom?.answerMinChars;
  if (min === undefined) continue;

  if (typeof min !== 'number' || !Number.isFinite(min)) {
    problems.push(`${provider.id}: answerMinChars is ${JSON.stringify(min)}, not a number`);
    continue;
  }
  if (min < 150) {
    problems.push(`${provider.id}: answerMinChars is ${min}, under the ~120 characters ` +
                  'narration was measured at — the volume would dip while it narrates');
  }
  if (min > 1000) {
    problems.push(`${provider.id}: answerMinChars is ${min}, which is most of a measured ` +
                  'answer — the duck would arrive after the part worth reading quietly');
  }
  if (!provider.dom?.answerText) {
    problems.push(`${provider.id}: answerMinChars without answerText — a threshold on a ` +
                  'signal that does not exist');
  }
}

if (problems.length) {
  console.error('verify-stop-selectors: FAIL');
  for (const p of problems) console.error(`  - ${p}`);
  process.exit(1);
}

console.log(`verify-stop-selectors: ok (${tier2.length - unmeasured.length} of ${tier2.length} tier 2 providers measured)`);
