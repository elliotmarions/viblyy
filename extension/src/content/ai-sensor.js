/**
 * Viblyy — AI sensor (isolated world)
 *
 * Catches the moment the user sends a message, so the music can come back right
 * away instead of waiting for the network request to go out.
 *
 * Why it's needed: measured time from Enter to the completion request on claude.ai
 * was 71, 80 and 71 ms in three cases — but 4081 ms in the fourth. If we wait for
 * the request, you sit with the music turned down for four seconds after pressing
 * Enter.
 *
 * The signal is deliberately credulous. An Enter that led to no send is revoked by
 * the service worker after ten seconds. Having the music on a few seconds too early
 * is a far milder failure than missing it once you've started typing again.
 */
(() => {
  'use strict';
  if (window.__viblyAiSensor) return;
  window.__viblyAiSensor = true;

  // Two sends within this window count as one. Guards against both a button click
  // and Enter firing for the same message.
  const DEDUPE_MS = 700;

  // The stop button is swapped out in the DOM, not merely hidden, so it can vanish
  // and come back within a couple of frames. We wait until the state settles before
  // saying anything. Measured in Claude Code it stayed up through the whole turn
  // including tool calls, so the window doesn't need to be long.
  const STOP_SETTLE_MS = 800;

  // The question card mounts whole, in one callback, so its window only has to outlast a
  // swap. Shorter than the stop button's on purpose: when the card goes and the stop
  // button comes up in the same frame, the answer has to reach the worker as a send
  // before the button reaches it as a turn starting.
  const WAITING_SETTLE_MS = 300;

  let lastSentAt = 0;
  let config = null;
  let stopObserver = null;
  let stopTimer = null;
  // What the stop button watcher last settled on. Module-level rather than inside
  // `watchStopButton` because the question card below needs to know it: on Code the
  // button stands through the question, and the watcher then never says the turn
  // resumed after the answer to it.
  let stopVisible = false;

  /*
    The question card: a turn that stops to ask you something, with options. Measured
    2026-09-19 on the chat and on Code, and on neither does it write answer text or end
    the turn the way an answer does. On the chat the stop button goes about 600 ms after
    the card; on Code it stays up for as long as the card waits. Without this watcher a
    question never brought the music down in either mode.
  */
  let waitingObserver = null;
  let waitingTimer = null;
  let waitingVisible = false;
  let waitingPath = null;

  /*
    The writing watcher. Separate from the stop button because they answer different
    questions: the button says the TURN is running, this says the ANSWER is being
    written. On an agentic surface those are minutes apart — measured on cowork
    2026-08-28, the button at 273 ms after the send and the first character of the
    answer at 50820 ms.

    `answerArmed` is what keeps it to once per turn and stops it firing on a page that
    is merely rendering an old conversation: only a send or a turn starting arms it.
  */
  let answerObserver = null;

  /*
    THREE FLAGS, because a turn on Code is not prose-then-done. It writes a sentence, runs
    commands, then writes the real answer — so the answer signal has to be able to fire
    more than once, and something has to bring the music back in between. That something
    is the tools starting again.

    `turnActive`  a turn is running at all. Set by a send or the stop button appearing,
                  cleared when it goes. Without it, an old conversation scrolling into
                  view announces an answer.
    `answerArmed` the next growth in the answer container may be announced. Cleared when
                  it is, and set again by the tools, which is what makes the alternation
                  work.
    `workingSeen` a stretch of work has already been announced. Holds it to one message
                  per stretch — a tool block growing for twenty seconds would otherwise
                  post a hundred times.
  */
  let turnActive = false;
  let answerArmed = false;
  let workingSeen = false;

  /*
    Whether the tools have spoken AT ALL this turn, which is a different question from
    `workingSeen` — that one is a debounce and is cleared again the moment an answer is
    announced. This is what the narration floor is really conditioned on, so it is only
    cleared where a turn begins.
  */
  let toolsSeenThisTurn = false;

  /*
    Characters accumulated in the answer container since the turn began or since the tools
    last spoke. The threshold it is measured against is `dom.answerMinChars` in the
    registry, and it is the whole difference between "it is writing" and "it is
    answering".

    Reset by the tools, so an opening sentence never adds up with the answer that comes
    after the commands.
  */
  let answerChars = 0;

  /*
    WHAT THE TURN'S BIGGEST BATCH WAS, kept only so that a turn which never announced can
    say why.

    A provider on `answerBlockChars` announces when one observer callback carries enough
    text at once. When a card is smaller than the threshold nothing happens, and nothing
    is exactly what it looks like from the outside: reported 2026-09-06 as "sometimes it
    ducks when the options come up and sometimes it does not". The console said nothing
    either way, because there is no event in "below a threshold".

    So the miss reports itself. These three are printed once, when a turn ends without an
    answer, and they are what sets the next threshold — measured rather than guessed, the
    same as the two numbers already in the registry. Records as well as characters: a card
    with short options still mounts many nodes, and if that turns out to separate them
    better than length does, this is the line that will show it.
  */
  let announcedThisTurn = false;
  let biggestBatchChars = 0;
  let biggestBatchRecords = 0;

  /**
   * The provider's id, or null if this tab is not a known AI service.
   *
   * Its own variable and not `config !== null`, even though every entry in the
   * registry has a `dom` block today. The two questions are different — "which
   * service is this?" and "which selectors apply?" — and a provider that one day
   * lacks `dom` should make the fallback below blunter, not silence the sensor.
   */
  let providerId = null;

  /**
   * Silence is the wrong answer here.
   *
   * If the extension is reloaded while the page is open, the content script lives
   * on but loses its channel to the worker, and sendMessage throws "Extension
   * context invalidated". With a silent catch the sensor keeps logging as usual in
   * the page console while nothing arrives — it looks healthy and is deaf. That
   * cost a debugging round on 2026-07-31.
   */
  /**
   * Orphaned: the extension was reloaded while this page stayed open.
   *
   * The script lives on — its listeners are attached to the page's `document` and no
   * extension can take them off from the outside — but its channel to the worker is
   * gone, and every `sendMessage` from here on throws. The tab is not deaf: the worker
   * injects a fresh sensor into every open AI tab at startup, and that copy lands in a
   * NEW isolated world where `__viblyAiSensor` is unset, so it takes. Measured in a real
   * Chromium 2026-08-26 — see tools/probe-sensor-reinjection.mjs.
   *
   * Which leaves this copy with nothing to do and every keystroke to shout about. It
   * used to warn on each one, and those warnings land in the errors list on
   * chrome://extensions, where they are indistinguishable from a fault that matters —
   * that list is how the deafness was reported in the first place. So it says it once
   * and then gets out of the page: listeners off, observer disconnected, `dead` set so
   * anything still holding a reference returns immediately.
   *
   * The live sensor is untouched by this. It is in its own world with its own copy of
   * every variable here, so a stand-down cannot silence the copy that works.
   */
  let dead = false;

  function standDown(reason) {
    unwatchAnswerText();
    if (dead) return;
    dead = true;

    console.warn('[Vibly/sensor]', reason,
      '— this copy is orphaned and has stood down. A fresh sensor was injected when the',
      'extension started; reload the page if the music stops responding.');

    document.removeEventListener('keydown', onKeydown, true);
    document.removeEventListener('click', onClick, true);
    unwatchStopButton();
    unwatchWaiting();
  }

  /**
   * Is this copy still connected to the extension?
   *
   * `chrome.runtime.id` is the reliable tell: it reads `undefined` in an orphaned
   * content script, before any call is attempted. The thrown message is checked too,
   * for the ordering where the context dies between the check and the call.
   *
   * "Receiving end does not exist" is deliberately NOT treated as death. That one means
   * the worker is merely asleep or has no listener yet, and it recovers on its own —
   * standing down on it would turn a hiccup into a sensor that never speaks again.
   */
  const orphaned = e => !chrome.runtime?.id || /context invalidated/i.test(e?.message ?? '');

  function post(message) {
    if (dead) return;
    try {
      chrome.runtime.sendMessage({ ...message, origin: location.origin });
    } catch (e) {
      if (orphaned(e)) {
        standDown(`could not reach the extension: ${e?.message ?? e}`);
        return;
      }
      console.warn('[Vibly/sensor] could not reach the extension:', e?.message ?? e,
        '— reload the page if the extension was just updated.');
    }
  }

  function report(reason) {
    const now = Date.now();
    if (now - lastSentAt < DEDUPE_MS) {
      console.log('[Vibly/sensor] send ignored (duplicate):', reason);
      return;
    }
    lastSentAt = now;
    console.log('[Vibly/sensor] sent:', reason);
    post({ channel: 'vibly/ai-sent', reason });
  }

  /**
   * Is this tab an AI service at all?
   *
   * The sensor is registered on EVERY origin Viblyy has host permission to — which
   * includes open.spotify.com, www.youtube.com and everything the user allowed
   * themselves. The comment at the bottom used to promise it "stays passive" on an
   * unknown site; that wasn't true, and the difference was audible. Enter in a notes
   * field counted as a send, and ten seconds later the undo in `noteUserSent` turned
   * down music no AI turn had touched. A click on a button labelled "Cancel" — they
   * are in every other dialog — turned it down immediately, with no grace period.
   *
   * The answer arrives asynchronously at injection, so a keystroke in the first few
   * milliseconds of the page's life is lost. That is the right way to fail: what's
   * lost is bringing the music back a few hundred milliseconds early, and the
   * network signal carries the turn anyway.
   */
  function isAiTab() {
    return providerId !== null;
  }

  /** Does the node sit inside or below the composer field? */
  function inComposer(node) {
    if (!config?.input || !node?.closest) return false;
    try { return !!node.closest(config.input); } catch { return false; }
  }

  /**
   * Is the registry's composer field on the page right now?
   *
   * That's the question deciding whether the fallback below may fire. If the field
   * is there, the selector is current, and an Enter somewhere else is an Enter
   * somewhere else — not a send.
   */
  function composerExists() {
    if (!config?.input) return false;
    try { return !!document.querySelector(config.input); } catch { return false; }
  }

  /**
   * What is actually written in the composer right now.
   *
   * A textarea keeps it in `value` and a contenteditable in `textContent`, and the
   * registry has both kinds — chatgpt's composer is a ProseMirror div, claude's an
   * ordinary field. A placeholder is not text: it is drawn in CSS and the node behind it
   * is empty, which is why reading the node is safe where reading the rendering would
   * not be.
   */
  function composerText(node) {
    if (!node) return '';
    if (typeof node.value === 'string') return node.value;
    return node.textContent ?? '';
  }

  function onKeydown(ev) {
    if (dead || !isAiTab()) return;
    if (ev.key !== 'Enter' || ev.shiftKey || ev.isComposing) return;

    const el = ev.target;
    if (!el) return;

    // The registry's composer field first. If that falls away — the site changed its
    // markup — any editable field will do. Worse precision, but better than ceasing
    // to work entirely until the registry is updated.
    //
    // Two guards around that fallback, both because it otherwise applied far outside
    // its purpose. `isAiTab()` above keeps it on the AI services: without it, "any
    // editable field" hit exactly what that sounds like — every textarea on every
    // origin Viblyy has access to, including the music sites in the manifest.
    //
    // And here: the fallback assumes the selector is outdated. If the field is found
    // on the page it isn't, and then an Enter in another box — renaming a chat, a
    // search field, a notes field — is not a send. That was the path by which the
    // music got turned down because you typed in a scratch tab: the undo in
    // `noteUserSent` announces a send immediately and turns the music down ten
    // seconds later when no request arrived, and that duck reads as if it came out
    // of nowhere.
    if (!inComposer(el)) {
      const stale = !composerExists();
      const editable = el.isContentEditable || /^(textarea)$/i.test(el.tagName ?? '');
      if (!stale || !editable) {
        console.log('[Vibly/sensor] Enter outside the composer, ignored:', el.tagName);
        return;
      }
      console.log('[Vibly/sensor] composer not found —', config?.input,
        '— falling back to any editable field. The registry may need updating.');

      // The same sentence, somewhere it survives the tab being closed. A console line is
      // read by whoever is already looking; this is the one thing worth knowing when a
      // report says "the music goes down when I type in the wrong box", and by then
      // nobody is looking. The worker records the domain — never the selector, never the
      // field, and nothing that was typed in it.
      post({ channel: 'vibly/selector-miss' });
    }

    /*
      AN EMPTY COMPOSER SENDS NOTHING, so this Enter is not a send.

      The signal is deliberately credulous and `noteUserSent` revokes it after
      `confirmWithinMs` when no request follows. That was cheap under on-response-end,
      where the music was up anyway. Under on-response-start it is not: the restore is
      immediate, so an Enter on an empty field lifted the volume and the undo did not
      arrive for ten seconds. Reported 2026-08-28, and correctly — nothing was sent.

      Emptiness is a fact about the field rather than a guess about intent, which is what
      makes it safe to act on where a heuristic would not be. It is also nearly free: the
      DOM send exists to buy a head start over the request, and on a real send the
      network signal announces the same turn 5–25 ms later on chatgpt. Suppressing this
      one costs those milliseconds and nothing else.

      NOT GUARDED: an attachment with no text, which is a real send from an empty field.
      It restores on the network signal instead, so the cost is the head start, not the
      restore. And not the send BUTTON either — there the event target is the button, not
      the field, so the same check would need a second lookup with its own way to be
      wrong, and on every provider measured the button is not a send button when the
      composer is empty.
    */
    if (!composerText(el.closest?.(config?.input) ?? el).trim()) {
      console.log('[Vibly/sensor] Enter in an empty composer, ignored');
      return;
    }

    // A send opens a turn, and the answer to it has not been written yet.
    turnActive = true;
    answerArmed = true;
    workingSeen = false;
    toolsSeenThisTurn = false;
    answerChars = 0;
    report('enter');
  }

  function onClick(ev) {
    if (dead || !isAiTab()) return;

    const button = ev.target?.closest?.('button,[role="button"]');
    if (!button) return;

    const label = [
      button.getAttribute('aria-label'),
      button.getAttribute('data-testid'),
      button.getAttribute('title'),
    ].filter(Boolean).join(' ');

    // The stop button sits in the same place as the send button and replaces it
    // during generation. A click on it is the opposite of a send — and the fastest
    // signal there is that the turn is over, faster than both the stop_response
    // request and the stream closing.
    //
    // The Swedish words stay in the pattern: the label comes from the page, not from
    // us, and a Swedish user interface on an AI service still says "Avbryt".
    if (/\b(stop|stoppa|avbryt|cancel)\b/i.test(label)) {
      console.log('[Vibly/sensor] stop button clicked');
      post({ channel: 'vibly/ai-stopped' });
      return;
    }
    /*
      THE BUTTON'S OWN TEXT, and only when the text IS the label.

      Claude Code asks questions with options, and the button that hands the answer back
      carries nothing this matcher could see: measured 2026-08-28 on claude.ai/code, it
      is `type="button"` with no aria-label, no data-testid and no title. The only thing
      identifying it is its text, "Submit". So answering a question was not a send, and
      under on-response-start the music stayed down while Code went back to work — which
      is the second half of what was reported.

      Whole-text equality rather than a search inside it, because `closest` here also
      matches `[role="button"]`, and on this surface the question CARD is one of those.
      Its text runs to a paragraph, and a card containing the word "skicka" somewhere in
      an option would otherwise read as a send. A label is the whole text or it is not a
      label. The cost is a button reading "Send message" rather than "Send", and that is
      the trade for having no length threshold to guess at.
    */
    const ownLabel = (button.textContent ?? '').trim();
    const textIsTheLabel = /^(send|skicka|submit)$/i.test(ownLabel);

    if (!/\b(send|skicka|submit)\b/i.test(label) && button.type !== 'submit' && !textIsTheLabel) return;

    report('send-button');
  }

  /**
   * SignalStack tier 2 — the stop button as the completion signal.
   *
   * Only for providers without a usable network signal. Claude Code streams over
   * WebSocket, and chrome.webRequest does not see WebSocket traffic: without this
   * there is no signal at all that the answer finished.
   *
   * For providers that do have a network signal this must never be turned on. The
   * network is measured 0.5–8.9 s ahead of the DOM, and two signals saying the same
   * thing at different times are worse than one.
   */
  function watchStopButton() {
    if (stopObserver) return;                 // already running, don't replace it
    stopVisible = !!document.querySelector(config.stopButton);

    function check() {
      const now = !!document.querySelector(config.stopButton);
      if (now === stopVisible) return;

      // ONE re-read per change, not one per mutation. `clearTimeout` here read like
      // the same thing and was not: `check` is the MutationObserver's callback, and
      // an answer being written mutates the DOM continuously. Every mutation pushed
      // the window forward, so it only ever elapsed if the page happened to fall
      // silent for 800 ms mid-answer — and on a fast surface it never did.
      //
      // The second half is what made it permanent. `visible` stayed false, so when
      // the button disappeared at the end of the turn the state agreed with the one
      // it had never left, `check` returned at the line above, and the watcher was
      // deaf for the rest of the tab's life. No generating, no idle, no error.
      //
      // Measured on Cowork 2026-08-26: the button was up for 4.6 s in one turn and
      // 56.1 s in the next, and neither produced a single event.
      if (stopTimer) return;

      stopTimer = setTimeout(() => {
        stopTimer = null;
        // Read again: if it swung back during the window it was a swap in the DOM,
        // not the turn starting or ending.
        const settled = !!document.querySelector(config.stopButton);
        if (settled === stopVisible) return;
        stopVisible = settled;

        // Arming here as well as on the send: a turn can start without an Enter this
        // sensor saw — the send button, a queued message, a session resumed from
        // another device. Disarmed at the end so a re-render of the finished answer
        // cannot announce a second one.
        // The miss, printed before the counters are cleared. Only on a turn that ran and
        // announced nothing — a turn with no growth at all is an abort, not a threshold
        // that was too high, and saying "0 chars" about it would be noise.
        if (!settled && !announcedThisTurn && biggestBatchChars > 0) {
          console.log(
            `[Vibly/sensor] the turn ended without an answer — biggest batch was ` +
            `${biggestBatchChars} chars in ${biggestBatchRecords} record(s), ` +
            `threshold ${Math.max(0, Number(config.answerBlockChars) || 0) || 'n/a'}`,
          );
        }

        turnActive = settled;
        answerArmed = settled;
        workingSeen = false;
        toolsSeenThisTurn = false;
        answerChars = 0;
        announcedThisTurn = false;
        biggestBatchChars = 0;
        biggestBatchRecords = 0;

        console.log('[Vibly/sensor] stop button', settled ? 'visible — generating' : 'gone — done');
        post({
          channel: settled ? 'vibly/ai-generating' : 'vibly/ai-idle',
          signal: 'dom-stopbutton',
        });
      }, STOP_SETTLE_MS);
    }

    stopObserver = new MutationObserver(check);
    stopObserver.observe(document.documentElement, { childList: true, subtree: true });
  }

  /**
   * A question card: the turn has stopped to ask you something, and it is your move.
   *
   * That is what the duck is for — the moment you stop listening for the answer and start
   * reading — so the card is announced as `vibly/ai-waiting`, and the worker ducks on it in
   * both modes. Measured 2026-09-19: a turn that asks with options writes no answer text,
   * so "as it arrives" had nothing to act on; and on Code the stop button stands for as
   * long as the card waits, so "when it's done" never heard the turn end either.
   *
   * The card going away is you answering it, and counts as a send — the option buttons
   * carry no label the click matcher could read, and on the chat the card IS the whole
   * of what is clicked. Two exceptions. A card that was already on the page when the
   * watcher started is an old question in a conversation opened again, not a turn that
   * just stopped, so it is never announced. And a card that goes because the tab moved to
   * another conversation was not answered, so that is not a send.
   *
   * On Code the stop button never went away, so the stop button watcher will not say the
   * turn resumed. It is said here instead, or the end of the turn after the answer would
   * find no turn to end.
   */
  function watchWaiting() {
    if (waitingObserver) return;
    waitingVisible = !!document.querySelector(config.waitingForYou);
    waitingPath = location.pathname;

    function check() {
      const now = !!document.querySelector(config.waitingForYou);
      if (now === waitingVisible || waitingTimer) return;

      waitingTimer = setTimeout(() => {
        waitingTimer = null;
        const settled = !!document.querySelector(config.waitingForYou);
        if (settled === waitingVisible) return;
        waitingVisible = settled;

        if (settled) {
          waitingPath = location.pathname;
          // The question is this turn's answer. Nothing written after it in the same
          // turn may announce a second one.
          answerArmed = false;
          announcedThisTurn = true;
          console.log('[Vibly/sensor] a question is waiting for you');
          post({ channel: 'vibly/ai-waiting' });
          return;
        }

        if (location.pathname !== waitingPath) {
          console.log('[Vibly/sensor] the question went with the conversation — not an answer');
          return;
        }

        turnActive = true;
        answerArmed = true;
        workingSeen = false;
        toolsSeenThisTurn = false;
        answerChars = 0;
        report('question answered');
        if (stopVisible) post({ channel: 'vibly/ai-generating', signal: 'dom-stopbutton' });
      }, WAITING_SETTLE_MS);
    }

    waitingObserver = new MutationObserver(check);
    waitingObserver.observe(document.documentElement, { childList: true, subtree: true });
  }

  function unwatchWaiting() {
    if (!waitingObserver) return;
    waitingObserver.disconnect();
    waitingObserver = null;
    clearTimeout(waitingTimer);
    waitingTimer = null;
  }

  /**
   * The answer has started being written, as opposed to the turn having started.
   *
   * Growth inside the registry's `answerText` container, once per turn. NEVER what the
   * text says: the branch below asks which element a mutation landed in and nothing
   * about its content, and no text leaves this function or reaches the worker.
   *
   * No settle window here, unlike the stop button. That one guards against a control
   * being swapped out for a few frames and swinging back; text does not appear and then
   * un-appear. What this needs instead is `answerArmed`, because the same growth
   * happens when a conversation is scrolled back into view.
   */
  function watchAnswerText() {
    if (answerObserver || !config?.answerText) return;

    answerObserver = new MutationObserver(records => {
      if (!turnActive) return;

      /*
        A threshold of 0 or 1 means "announce the first character", which is the old
        behaviour and what cowork still wants — there the answer is the only prose in the
        turn. Code sets it, because there it is not.
      */
      const minChars = Math.max(1, Number(config.answerMinChars) || 1);

      /*
        TWO WAYS TO BE AN ANSWER, and a provider picks one.

        Counting characters as they accumulate is the original, and it assumes the answer
        is written the way prose is written: a character at a time, growing. On a surface
        that answers with a CARD — a set of options to choose between — that assumption
        breaks, because the card does not stream. It mounts, whole, in a single mutation
        batch, and everything before it was the model talking on its way there.

        Measured on cowork over two turns, 2026-09-06:

          turn 1   prose 111 692 → 128 159 ms, 1 512 chars    card at 130 367, +1 489
          turn 2   prose 489 678 → 512 011 ms, 3 029 chars    card at 513 715, +3 047

        Under `answerMinChars` the duck landed 14.3 s and 20.9 s before the options were
        on screen. Both times the turn ended 0.6 s and 0.3 s AFTER the card — so on this
        surface the card arriving and the turn ending are the same moment, which is why
        `on-response-end` was already correct and only this mode was not.

        The separation is wide and it is the reason this is a batch and not a size: the
        largest single callback of streaming prose carried 133 characters, the cards 1 489
        and 3 047. `answerBlockChars` sits between them by the same geometric mean the
        320 was chosen with — sqrt(133 * 1489) = 445, a factor of 3.3 either way against
        the 1.42 that `answerMinChars` has to live with here.

        A provider that sets it is saying the answer CAN arrive whole on this surface —
        not that it always does, which is where the first version of this was wrong.

        It made the two exclusive: with a block threshold the running total was not read
        at all, on the reasoning that the prose it would fire on is the model on its way
        to a card. Both captures behind that reasoning ended in a card. An ordinary answer
        does not, and it never reaches 445 in one callback either, so a cowork turn that
        simply answered announced nothing and the music waited for the stop button to
        disappear. Reported 2026-09-09, and in `as it arrives` it is the whole mode failing
        to happen.

        So either signal ends the wait. The cost is real and was accepted deliberately: the
        two kinds of turn are indistinguishable while the prose is being written — 133
        characters is the largest single callback in both — so on a turn that does end in a
        card the music now goes down 14–21 s before the options appear. Asked again with
        that stated, the answer was that those seconds are the point: the prose is the
        answer, and the card is where it stops.
      */
      const blockChars = Math.max(0, Number(config.answerBlockChars) || 0);

      // Characters added by THIS callback. A mutation observer hands over everything that
      // happened in one microtask together, so a block mounting arrives as one call with
      // many records — that is what separates it from prose, which trickles.
      let batch = 0;
      let batchRecords = 0;

      for (const r of records) {
        let grew;
        try { grew = grewInsideTheAnswer(r); } catch { return unwatchAnswerText(); }

        if (grew > 0) {
          if (!answerArmed) continue;   // this stretch has already been announced

          answerChars += grew;
          batch += grew;
          batchRecords += 1;

          // Kept whether or not the threshold is reached, because the turn that reaches
          // nothing is the one that has to be able to explain itself.
          if (batch > biggestBatchChars) {
            biggestBatchChars = batch;
            biggestBatchRecords = batchRecords;
          }

          /*
            Either route ends the wait, and they answer different questions: a batch past
            `blockChars` is something mounting whole, a running total past `minChars` is
            text being written. cowork is the one provider carrying both because it does
            both.

            The length route is held back when a block threshold is set but no length was
            measured: `minChars` falls back to 1, which would announce on the first
            character and leave the block rule unreachable.
          */
          const asBlock = blockChars > 0 && batch >= blockChars;
          const asText = (!blockChars || Number(config.answerMinChars) > 0) && answerChars >= minChars;

          /*
            AND THE FLOOR IS FOR THE NARRATION, SO A TURN WITHOUT TOOLS SHOULD NOT PAY IT.

            `answerMinChars` is the smallest number clearing what an agentic turn writes on
            its way to the answer. A turn that answers straight out has nothing in front of
            it, and the floor then buys no safety and costs a paragraph — reported
            2026-09-09 with 263 characters of a finished answer read before the music moved.

            Two conditions, and both are the same guard. `workingText` must be set, because
            without it "no tools seen" is a blind spot rather than an observation. And the
            provider must name its own lower floor, because the capture behind this was
            taken on one surface: measured on cowork 2026-09-09, the tool row grew at
            +6 981, +7 741 and +20 526 ms and the answer began at +23 171, while a turn
            without tools showed no tool growth at all. claude and claude-code watch their
            tools too and have NOT been asked this question, so they opt in by measurement
            or not at all.
          */
          const withoutToolsMin = Math.max(0, Number(config.answerMinCharsWithoutTools) || 0);
          const asFirst = withoutToolsMin > 0
            && !!config.workingText
            && !toolsSeenThisTurn
            && answerChars >= withoutToolsMin;

          // still narration, as far as we can tell
          if (!asBlock && !asText && !asFirst) continue;

          announcedThisTurn = true;
          answerArmed = false;
          workingSeen = false;          // the tools may speak again after this
          console.log(asBlock
            ? `[Vibly/sensor] the answer mounted (${batch} chars in one batch, past ${blockChars})`
            : asText
              ? `[Vibly/sensor] the answer is being written (${answerChars} chars past ${minChars})`
              : `[Vibly/sensor] the answer is being written (${answerChars} chars, no tools this turn)`);
          post({
            channel: 'vibly/ai-writing',
            signal: asBlock ? 'dom-answer-block' : 'dom-answer-text',
          });
          return;
        }

        /*
          The tools are working again. On an interleaved turn that is what says the last
          stretch of prose was narration rather than the answer — so the count starts
          over, and a short sentence before the commands never adds up with the answer
          that comes after them.
        */
        if (!config.workingText || workingSeen) continue;
        let inWork;
        try { inWork = grewInside(r, config.workingText); } catch { continue; }
        if (!inWork) continue;

        workingSeen = true;
        toolsSeenThisTurn = true;
        answerArmed = true;
        answerChars = 0;
        console.log('[Vibly/sensor] the tools are working');
        post({ channel: 'vibly/ai-working', signal: 'dom-working-text' });
        return;
      }
    });

    answerObserver.observe(document.documentElement, {
      characterData: true, characterDataOldValue: true, childList: true, subtree: true,
    });
  }

  /**
   * Did this mutation put text inside the answer container?
   *
   * TWO SHAPES, and only asking about the first one missed every short answer.
   *
   * A streaming answer grows inside a container that is already on the page, so the
   * mutation's target sits INSIDE it and `closest` walks up to it. An answer short
   * enough to arrive complete is built detached and attached in one go — and then the
   * target is the container's PARENT, `closest` walks away from it, and nothing
   * matches. Measured against this sensor in a harness on 2026-08-28: the streaming
   * shape produced one signal, the all-at-once shape produced none, which is exactly
   * what a trivial question in Cowork did on the real page.
   *
   * So an added element counts if it IS the container or holds one. Requiring text in
   * it is what keeps an empty container being attached — which happens first in the
   * streaming shape — from announcing an answer that has not started.
   *
   * Lengths, never content: `textContent` is measured and dropped on the same line.
   */
  const grewInsideTheAnswer = r => grewInside(r, config.answerText);

  /**
   * HOW MUCH text this mutation added inside `selector`. Characters, never any of them.
   *
   * Counting rather than detecting is what separates the model narrating its work from
   * the model answering. On Code they are the same markup — both are prose in
   * `.prose > .contents` — and the only thing that differs is length: an opening
   * sentence runs to about 120 characters, the answer to a couple of thousand.
   *
   * Added minus removed, for the same reason the inspection tool subtracts:
   * `el.textContent += more` drops the old text node and inserts a new one carrying the
   * whole string, so counting only what arrived counts the whole answer again on every
   * append. `oldValue` is read for its `.length` and dropped on the same line.
   */
  function grewInside(r, selector) {
    if (!selector) return 0;

    if (r.type === 'characterData') {
      if (!r.target.parentElement?.closest?.(selector)) return 0;
      return Math.max(0, (r.target.data?.length ?? 0) - (r.oldValue?.length ?? 0));
    }

    // Additions only. A turn being re-rendered removes nodes too, and a removal is not
    // the answer arriving.
    if (!r.addedNodes.length) return 0;

    let added = 0;
    let removed = 0;

    // Grown into a container that was already there.
    if (r.target?.closest?.(selector)) {
      for (const node of r.removedNodes) removed += node.textContent?.length ?? 0;
      for (const node of r.addedNodes) added += node.textContent?.length ?? 0;
      return Math.max(0, added - removed);
    }

    /*
      Or arrived with the container itself — and then it only counts if it is the
      NEWEST one on the page.

      Cowork's transcript is virtualised: `transcript-row` mounts and unmounts as the
      feed re-renders, so an older turn's container arrives again, whole, with every
      character it ever had. Measured 2026-08-28 — 1043 and 44 characters arriving four
      times each within one turn, byte-identical every time, the first of them seconds
      after the send and twenty-seven seconds before the answer began. Text being
      written never grows by the same amount twice.

      Position is what tells the two apart, and it is a fact about the page rather than
      a threshold to guess: the answer being written is the last container in document
      order, and a re-mounted older turn never is. The measurement carried the position
      of every container it saw — every re-mount was `sist: false`, every real one true.

      The branch itself stays. It was measured into existence the same week for a short
      answer built detached and attached in one go, which is exactly what a trivial
      question in Cowork does, and such an answer is always the newest container.
    */
    // Looked up lazily and at most once per record. This observer watches the whole
    // document, so every childList mutation anywhere on the page reaches this branch;
    // only the few that carry a container may pay for a querySelectorAll.
    let last;
    const newest = () => {
      if (last === undefined) {
        const all = document.querySelectorAll(selector);
        last = all[all.length - 1] ?? null;
      }
      return last;
    };

    for (const node of r.addedNodes) {
      if (node.nodeType !== 1) continue;
      const container = node.matches?.(selector)
        ? node
        : node.querySelector?.(selector);
      if (container && container === newest()) added += container.textContent?.length ?? 0;
    }
    return added;
  }

  function unwatchAnswerText() {
    if (answerObserver) answerObserver.disconnect();
    answerObserver = null;
    turnActive = false;
    answerArmed = false;
    workingSeen = false;
    toolsSeenThisTurn = false;
    answerChars = 0;
  }

  /**
   * Must be possible to turn off again. Going from Code to regular Claude in the
   * same tab means the new provider has a network signal, and a forgotten stop
   * button watcher would then give two bids on the same turn — exactly what
   * SignalStack sets out to avoid.
   */
  function unwatchStopButton() {
    if (!stopObserver) return;
    stopObserver.disconnect();
    stopObserver = null;
    clearTimeout(stopTimer);
    stopTimer = null;
  }

  /**
   * The sensor's identity is not settled once and for all. claude.ai is an SPA where
   * /chat and /code are two providers on the same origin, and switching between them
   * happens without a page load — that is, without a new injection. If we only asked
   * at startup, the sensor stayed as the wrong provider for the rest of the tab's
   * life, and tier 2 could be neither turned on nor off. The service worker sees the
   * switch and sends the new configuration here.
   */
  function applyConfig(res) {
    providerId = res?.id ?? null;
    config = res?.dom ?? null;

    // Always off first. The old watcher remembers whether the button was visible,
    // and that memory belongs to the previous service — not the one we just moved to.
    unwatchStopButton();

    console.log('[Vibly/sensor]', providerId ? `active on ${location.pathname}` : 'passive',
      providerId ? `(${providerId}) — composer: ${config?.input ?? 'unknown'}`
        : '— no known AI service on this site');

    /*
      THE TURN IS NOT PART OF THE CONFIGURATION, so it is carried across rather than
      cleared with it.

      A first message sent from /new moves the tab to /chat/<id> or /cowork/cse_… without
      a document load, and the path watcher below re-applies the configuration for where
      the tab went. Clearing the answer watcher used to clear `turnActive` and
      `answerArmed` with it — and the Enter that opened the turn had already happened on
      the old path, so nothing set them again. On claude the answer was never announced
      and the music went down at the end of the turn instead; on cowork the restarted
      stop-button watcher starts from the button already being up, so it never re-armed
      the turn either. Reported 2026-09-10 as "as it arrives" behaving like "when it's
      done". tools/verify-turn-survives-navigation.mjs holds it.

      Carried only onto a known AI service, and as it was: an answer already announced
      stays announced, so the move cannot produce a second duck in one turn.
    */
    const turn = { turnActive, answerArmed, workingSeen, toolsSeenThisTurn, answerChars };

    unwatchAnswerText();

    if (res?.completion === 'dom' && config?.stopButton) {
      watchStopButton();
      console.log('[Vibly/sensor] the stop button is the completion signal here (tier 2)');
    } else {
      unwatchStopButton();
    }

    // Off first for the same reason as the stop button: the card it remembers belongs
    // to the service the tab has just left.
    unwatchWaiting();
    if (providerId && config?.waitingForYou) {
      watchWaiting();
      console.log('[Vibly/sensor] a question card is watched here:', config.waitingForYou);
    }

    // Independent of the tier. It says when the answer starts, which the stop button
    // cannot on an agentic surface, and it only runs where the selector was measured.
    if (config?.answerText) {
      watchAnswerText();
      console.log('[Vibly/sensor] the answer container is watched here:', config.answerText);

      if (providerId && turn.turnActive) {
        ({ turnActive, answerArmed, workingSeen, toolsSeenThisTurn, answerChars } = turn);
        console.log('[Vibly/sensor] a turn was running when the tab moved — carried across',
          answerArmed ? '(answer not yet announced)' : '(answer already announced)');
      }
    }
  }

  document.addEventListener('keydown', onKeydown, true);
  document.addEventListener('click', onClick, true);

  // The configuration comes from the registry via the service worker. If it doesn't
  // arrive, the site is not a known AI service, and the sensor stays passive — the
  // listeners remain but match nothing.
  /*
    The path the current configuration was fetched for, which on claude.ai is the whole of
    the sensor's identity: /cowork, /code and everything else are three providers on one
    origin, and only the path tells them apart.
  */
  let configuredPath = location.pathname;

  function requestConfig() {
    try {
      chrome.runtime.sendMessage({ channel: 'vibly/ai-config', origin: location.origin }, res => {
        if (chrome.runtime.lastError) {
          console.log('[Vibly/sensor] got no configuration:', chrome.runtime.lastError.message);
          return;
        }
        applyConfig(res);
      });
    } catch { /* silent */ }
  }

  requestConfig();

  /*
    THE TAB CAN MOVE WITHOUT LOADING, and then nobody tells us.

    The worker's push is the other half of this and it does not arrive on every route:
    `tabs.onUpdated` drops url changes carrying `status`, on the measurement that on
    claude.ai such a change means the page is reloading and the injection will ask for
    itself. Reported 2026-09-09 with a whole console as evidence: starting a session from
    /new moves the tab to /cowork/cse_… without loading a document, so nothing re-injected
    and no push came. The sensor kept claude's 160-character threshold on a cowork page —
    it still ducked, because the two share `.standard-markdown`, just on the wrong number
    and with the card logic never running at all.

    Read rather than reported, which is why this holds where the push does not: an event
    describes one step of a navigation and several of them race, while `location.pathname`
    is simply where the tab is by the time we look.

    The comparison is the point. This observer sees every mutation of a streaming answer,
    and asking on each would put a message per DOM change on the worker for the length of
    every turn. `configuredPath` moves BEFORE the request goes out, so the mutations
    arriving while it is in flight do not queue a second one.
  */
  try {
    new MutationObserver(() => {
      if (location.pathname === configuredPath) return;
      configuredPath = location.pathname;
      console.log('[Vibly/sensor] the tab moved to', configuredPath, '— asking which service this is');
      requestConfig();
    }).observe(document.documentElement, { childList: true, subtree: true });
  } catch { /* silent */ }

  /*
    THE TAB CAN MOVE WITHOUT LOADING, and then nobody tells us.

    The worker's push is the other half of this and it does not arrive on every route:
    `tabs.onUpdated` drops url changes carrying `status`, on the measurement that on
    claude.ai such a change means the page is reloading and the injection will ask for
    itself. Reported 2026-09-09 with a whole console as evidence: starting a session from
    /new moves the tab to /cowork/cse_… without loading a document, so nothing re-injected
    and no push came. The sensor kept claude's 160-character threshold on a cowork page —
    it still ducked, because the two share `.standard-markdown`, just on the wrong number
    and with the card logic never running at all.

    Read rather than reported, which is why this holds where the push does not: an event
    describes one step of a navigation and several of them race, while `location.pathname`
    is simply where the tab is by the time we look.

    The comparison is the point. This observer sees every mutation of a streaming answer,
    and asking on each would put a message per DOM change on the worker for the length of
    every turn. `configuredPath` is moved BEFORE the request goes out, so the mutations
    arriving while it is in flight do not queue a second one.
  */


  // Switched mode in the same tab? The service worker has already looked up the new
  // provider.
  chrome.runtime.onMessage.addListener(msg => {
    if (msg?.channel !== 'vibly/ai-config-changed') return;
    console.log('[Vibly/sensor] tab switched service —', msg.config?.id ?? 'unknown');
    // The worker resolved this from the tab's url, so it answers for where the tab is
    // now. Recording it keeps the watcher above from asking again for the same move.
    configuredPath = location.pathname;
    applyConfig(msg.config);
  });
})();
