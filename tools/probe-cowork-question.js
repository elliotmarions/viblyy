/**
 * Viblyy — probe for a Cowork turn that answers with a question
 *
 * Paste the whole file into the devtools console on claude.ai/cowork, then reproduce
 * the turn that failed: send something under-specified enough that Cowork comes back
 * with options rather than an answer, and then ANSWER THE QUESTION the way you did.
 * Finally run:  copy(VIBLY_Q.report())
 * and paste the result back.
 *
 * It answers the two questions the fix is blocked on, and nothing else:
 *
 *   1. WHERE DID 320 GET CROSSED? The registry sets `answerMinChars: 320` for cowork as
 *      the geometric mean of 225 characters of narration and a 462-character answer —
 *      a factor of 1.42 either way, and the entry says in writing that a turn which
 *      narrates twice as much ducks early. This records the running count exactly as
 *      ai-sensor.js counts it, so the crossing can be read against the moment the
 *      question card actually appeared.
 *
 *   2. WHAT IS THE CONTROL THAT HANDS THE ANSWER BACK? On Code it is `type="button"`
 *      with no aria-label, no data-testid and no title — only its text, "Submit", and
 *      that is why ai-sensor.js has a whole-text branch. Whether Cowork's is the same
 *      element is NOT known, and guessing at it is the mistake that removed the only
 *      working stop-button selector on 2026-08-26.
 *
 * PRIVACY. Lengths, not content — the same rule inspect-ai-provider.js follows. The one
 * exception is a control's own text, because that is the handle being measured, and it
 * is kept only when it is short enough to be a label (<= 40 chars). Anything longer is
 * reported as a length and a set of verdicts. The question Cowork asked you and the
 * message you sent are never recorded.
 *
 * Uninstall with VIBLY_Q.stop().
 */
(() => {
  if (window.VIBLY_Q) {
    console.warn('[Vibly/q] Already installed. Run VIBLY_Q.stop() first.');
    return;
  }

  // Straight out of the registry entry for cowork, so the numbers below mean the same
  // thing the extension means by them. If these ever disagree with providers.json the
  // report is measuring a different sensor than the one that shipped.
  const ANSWER_TEXT = '.standard-markdown';
  const MIN_CHARS = 320;
  const STOP_BUTTON = 'button[aria-label="Stop response"]';
  const COMPOSER = 'div[data-testid="chat-input"]';

  const T0 = performance.now();
  const now = () => Math.round(performance.now() - T0);
  const events = [];
  const MAX_EVENTS = 3000;

  // One record adding this much text is a block mounting rather than prose streaming.
  // Set from the measurement of 2026-09-06 — see the call site.
  const BIG_MOUNT_CHARS = 200;
  const MAX_SNAPSHOTS = 6;

  const log = (type, detail) => {
    if (events.length >= MAX_EVENTS) return;
    events.push({ at: now(), type, ...detail });
  };

  /* ------------------------------------------------------------------ counting */

  /*
    A copy of ai-sensor.js `grewInside`, branch for branch, including the newest-container
    rule that keeps a virtualised re-mount from counting. A probe that counted differently
    would produce a number nobody could act on.
  */
  function grewInside(r, selector) {
    if (r.type === 'characterData') {
      if (!r.target.parentElement?.closest?.(selector)) return 0;
      return Math.max(0, (r.target.data?.length ?? 0) - (r.oldValue?.length ?? 0));
    }
    if (!r.addedNodes.length) return 0;

    let added = 0;
    let removed = 0;

    if (r.target?.closest?.(selector)) {
      for (const node of r.removedNodes) removed += node.textContent?.length ?? 0;
      for (const node of r.addedNodes) added += node.textContent?.length ?? 0;
      return Math.max(0, added - removed);
    }

    let last;
    const newest = () => {
      if (last === undefined) {
        const all = document.querySelectorAll(selector);
        last = all[all.length - 1] ?? null;
      }
      return last;
    };

    let grew = 0;
    for (const node of r.addedNodes) {
      if (node.nodeType !== 1) continue;
      const container = node.matches?.(selector) ? node : node.querySelector?.(selector);
      if (!container) continue;
      const len = container.textContent?.length ?? 0;
      if (!len) continue;
      if (container !== newest()) {
        log('remount-ignored', { chars: len });   // an older turn arriving again
        continue;
      }
      grew += len;
    }
    return grew;
  }

  /* ------------------------------------------------------- describing controls */

  /*
    WHAT THE CONTROLS AROUND THE NEWEST ANSWER LOOK LIKE.

    The click path alone was not enough: a capture on 2026-09-06 caught a row being
    clicked mid-turn — BUTTON, no aria-label, no data-testid, no title, 141 characters of
    own text — but the turn ended before the question was answered, so the control that
    hands an answer back was never in it. This describes the candidates without needing
    the click, so one capture can settle both.

    Scoped to the newest `.standard-markdown` and its nearest sizeable ancestor, because
    the whole document would return the sidebar, the composer and every earlier turn.

    Shapes only. A control's own text is kept exactly under the rule the click path uses:
    verbatim at 40 characters or fewer, a length otherwise.
  */
  function describeControl(el) {
    const own = (el.textContent ?? '').trim();
    const chain = [];
    let node = el.parentElement;
    for (let i = 0; i < 5 && node; i += 1) {
      chain.push({
        tag: node.tagName,
        testid: node.getAttribute('data-testid'),
        role: node.getAttribute('role'),
        classes: (node.className ?? '').toString().slice(0, 80),
      });
      node = node.parentElement;
    }
    return {
      tag: el.tagName,
      role: el.getAttribute('role'),
      type: el.type ?? null,
      ariaLabel: el.getAttribute('aria-label'),
      testid: el.getAttribute('data-testid'),
      title: el.getAttribute('title'),
      ownTextLength: own.length,
      ownText: own.length <= 40 ? own : null,
      classes: (el.className ?? '').toString().slice(0, 160),
      ancestors: chain,
    };
  }

  let snapshots = 0;
  function snapshotControls(reason) {
    if (snapshots >= MAX_SNAPSHOTS) return;

    const all = document.querySelectorAll(ANSWER_TEXT);
    const newest = all[all.length - 1];
    if (!newest) return;

    // Two levels up from the answer container is where the card's own controls sat in
    // every shape looked at; falling back to the container keeps this from returning
    // the whole page when the structure is different.
    const scope = newest.parentElement?.parentElement ?? newest;
    const controls = [...scope.querySelectorAll('button,[role="button"]')]
      .slice(0, 20)
      .map(describeControl);

    snapshots += 1;
    log('controls', { reason, scopeTag: scope.tagName, count: controls.length, controls });
  }

  let answerChars = 0;
  let crossed = false;

  const answerObserver = new MutationObserver(records => {
    for (const r of records) {
      let grew = 0;
      try { grew = grewInside(r, ANSWER_TEXT); } catch { continue; }
      if (grew <= 0) continue;

      // A card mounts whole. Measured 2026-09-06: the option block arrived as one batch
      // carrying 241, 266, 220, 114 and 128 characters while streaming prose had been
      // running at 14–21 per tick. So a single record this large is the question card
      // appearing, and it is the only moment at which its controls can be described
      // without waiting for a click that may never come.
      if (grew >= BIG_MOUNT_CHARS) snapshotControls('big-mount');

      const before = answerChars;
      answerChars += grew;
      log('answer-grew', { grew, total: answerChars });

      if (!crossed && before < MIN_CHARS && answerChars >= MIN_CHARS) {
        crossed = true;
        log('CROSSED', { total: answerChars, threshold: MIN_CHARS });
        console.log(`[Vibly/q] ${MIN_CHARS} crossed at ${now()} ms (${answerChars} chars)`);
      }
    }
  });

  answerObserver.observe(document.documentElement, {
    characterData: true, characterDataOldValue: true, childList: true, subtree: true,
  });

  /* -------------------------------------------------------------- the controls */

  /*
    Every click, described the way ai-sensor.js `onClick` describes it — the same three
    attributes joined the same way, and the same two verdicts. The point is not to find
    a selector but to see what the existing matcher makes of the real element, so the
    report says whether the current code would have called this a send.
  */
  const SEND_WORDS = /\b(send|skicka|submit)\b/i;
  const IS_LABEL = /^(send|skicka|submit)$/i;
  const STOP_WORDS = /\b(stop|stoppa|avbryt|cancel)\b/i;

  function onClick(ev) {
    const button = ev.target?.closest?.('button,[role="button"]');
    if (!button) return;

    const attrs = {
      ariaLabel: button.getAttribute('aria-label'),
      testid: button.getAttribute('data-testid'),
      title: button.getAttribute('title'),
    };
    const label = [attrs.ariaLabel, attrs.testid, attrs.title].filter(Boolean).join(' ');
    const own = (button.textContent ?? '').trim();

    // Short enough to be a label is kept verbatim; a paragraph is a question, and a
    // question is conversation content.
    const ownText = own.length <= 40 ? own : null;

    log('click', {
      tag: button.tagName,
      role: button.getAttribute('role'),
      type: button.type ?? null,
      ...attrs,
      ownTextLength: own.length,
      ownText,
      // What ai-sensor.js would conclude, today, about this exact element.
      wouldReadAsStop: STOP_WORDS.test(label),
      wouldReadAsSend: SEND_WORDS.test(label) || button.type === 'submit' || IS_LABEL.test(own),
      // Whether `closest` landed on the card rather than a control inside it — on Code
      // the card is a [role="button"] whose text runs to a paragraph, and that is the
      // case the whole-text rule exists to survive.
      matchedElementIsCard: button.getAttribute('role') === 'button' && button.tagName !== 'BUTTON',
      classes: (button.className ?? '').toString().slice(0, 120),
      // One level up, because on Code the submit control's ancestors were anonymous
      // divs without a testid, and that was the finding.
      parent: button.parentElement
        ? {
            tag: button.parentElement.tagName,
            testid: button.parentElement.getAttribute('data-testid'),
            role: button.parentElement.getAttribute('role'),
          }
        : null,
    });
  }

  /*
    Two things the report needs in order to read the clicks: whether answering the
    question went through the composer after all — then the Enter path applies and the
    click path does not — and whether the turn was still running when it was answered.
  */
  function onKeydown(ev) {
    if (ev.key !== 'Enter' || ev.shiftKey || ev.isComposing) return;
    const el = document.activeElement;
    log('enter', {
      insideComposer: !!el?.closest?.(COMPOSER),
      activeTag: el?.tagName ?? null,
      activeTestid: el?.getAttribute?.('data-testid') ?? null,
    });
  }

  const sample = () => log('state', {
    stopButtonUp: !!document.querySelector(STOP_BUTTON),
    composerOnPage: !!document.querySelector(COMPOSER),
    answerContainers: document.querySelectorAll(ANSWER_TEXT).length,
  });

  /*
    THE STOP BUTTON, PER MUTATION RATHER THAN PER SECOND.

    Once-a-second sampling was enough to see a turn begin and end, and it is not enough
    for the question this is now asked: after the card is answered, does the button come
    BACK? That transition is what the worker turns into `vibly/ai-generating`, and
    `onGenerating` restores the music immediately on a provider with a measured
    `answerText`. So if the button returns and the music does not, the fault is in the
    worker; if the button never returns, there is no signal to fault.

    The one-second timer also cannot answer it honestly in a tab that has been in the
    background — Chrome throttles the interval to once a minute, which is visible as the
    60-second gaps in the capture of 2026-09-06. A MutationObserver is not throttled.
  */
  let stopVisible = !!document.querySelector(STOP_BUTTON);
  const stopObserver = new MutationObserver(() => {
    const up = !!document.querySelector(STOP_BUTTON);
    if (up === stopVisible) return;
    stopVisible = up;
    log('stop-button', { up });
    console.log(`[Vibly/q] stop button ${up ? 'back — working' : 'gone — turn over'} at ${now()} ms`);
  });
  stopObserver.observe(document.documentElement, { childList: true, subtree: true });

  document.addEventListener('click', onClick, true);
  document.addEventListener('keydown', onKeydown, true);
  const timer = setInterval(sample, 1000);
  sample();

  window.VIBLY_Q = {
    // Run this by hand while the question card is on screen if the automatic snapshot
    // did not fire — a card that arrives in several smaller pieces never trips it.
    describeOptions() {
      snapshotControls('manual');
      console.log('[Vibly/q] controls described; include the report as usual');
    },
    report() {
      return JSON.stringify({
        probe: 'cowork-question',
        url: location.origin + location.pathname,   // no query, no session id
        registry: { answerText: ANSWER_TEXT, answerMinChars: MIN_CHARS, stopButton: STOP_BUTTON },
        durationMs: now(),
        answerCharsTotal: answerChars,
        crossedThreshold: crossed,
        events,
      }, null, 2);
    },
    stop() {
      document.removeEventListener('click', onClick, true);
      document.removeEventListener('keydown', onKeydown, true);
      answerObserver.disconnect();
      stopObserver.disconnect();
      clearInterval(timer);
      delete window.VIBLY_Q;
      console.log('[Vibly/q] stopped');
    },
  };

  console.log('[Vibly/q] installed. Reproduce the turn, ANSWER the question, then run: copy(VIBLY_Q.report())');
})();
