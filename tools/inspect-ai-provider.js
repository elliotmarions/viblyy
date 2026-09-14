/**
 * Viblyy — inspection script for AI providers
 *
 * Paste the whole file into the devtools console on an AI service (claude.ai, chatgpt.com, ...).
 * Then send 2–3 messages, ideally one short and one long.
 * Finally run:  copy(VIBLY.report())
 * and paste the result back to me.
 *
 * ON AN AGENTIC SURFACE — cowork, claude code — send one message that makes the model
 * work with tools for a while before it answers. That turn is the measurement: the
 * question is whether the working phase and the writing phase are distinguishable at
 * all, and a turn that answers immediately cannot show it.
 *
 * The script only observes. It never changes requests, responses or the DOM. It records
 * how much text appeared and where, never any of the text itself — see the comment on
 * `signature()`.
 * Uninstall with VIBLY.stop().
 */
(() => {
  if (window.VIBLY) {
    console.warn('[Vibly] Already installed. Run VIBLY.stop() first if you want to restart.');
    return;
  }

  const T0 = performance.now();
  const now = () => Math.round(performance.now() - T0);
  const timeline = [];
  const MAX_EVENTS = 2000;

  /**
   * A summary per WebSocket, alongside the timeline. Fetch streams get theirs in
   * `stream:end`; sockets had none at all, and a socket that lives through the whole
   * session never closes — so the summary never came.
   */
  const sockets = [];

  // The most recent moment the user appeared to send a message. Everything in the
  // report is given relative to this, because it is what makes the timestamps readable.
  let lastSendAt = null;

  function log(type, detail) {
    if (timeline.length >= MAX_EVENTS) return;
    const t = now();
    timeline.push({ t, sinceSend: lastSendAt === null ? null : t - lastSendAt, type, detail });
  }

  function mark(reason) {
    lastSendAt = now();
    timeline.push({ t: lastSendAt, sinceSend: 0, type: 'SEND', detail: { reason } });
    console.log(`%c[Vibly] SEND — ${reason}`, 'color:#0a0;font-weight:bold');
  }

  // ---------------------------------------------------------------- selectors

  /** Builds a stable selector suggestion for an element, most stable attributes first. */
  function suggestSelector(el) {
    if (!el || el.nodeType !== 1) return null;
    const tag = el.tagName.toLowerCase();
    for (const attr of ['data-testid', 'data-test-id', 'data-element-id', 'name']) {
      const v = el.getAttribute?.(attr);
      if (v) return `${tag}[${attr}="${v}"]`;
    }
    const aria = el.getAttribute?.('aria-label');
    if (aria) return `${tag}[aria-label="${aria}"]`;
    if (el.id && !/^[0-9]/.test(el.id) && el.id.length < 40) return `#${CSS.escape(el.id)}`;
    // Class names last — they are usually generated and rot the fastest.
    const cls = (el.className && typeof el.className === 'string' ? el.className : '')
      .split(/\s+/).filter(c => c && c.length < 30).slice(0, 3);
    return cls.length ? `${tag}.${cls.map(c => CSS.escape(c)).join('.')}` : tag;
  }

  /** Extracts the attributes that matter when writing a registry entry. */
  function describe(el) {
    if (!el || el.nodeType !== 1) return null;
    return {
      selector: suggestSelector(el),
      tag: el.tagName.toLowerCase(),
      testid: el.getAttribute('data-testid') || el.getAttribute('data-test-id') || null,
      ariaLabel: el.getAttribute('aria-label') || null,
      title: el.getAttribute('title') || null,
      type: el.getAttribute('type') || null,
      text: (el.textContent || '').trim().slice(0, 60) || null,
      classes: (typeof el.className === 'string' ? el.className : '').slice(0, 160) || null,
    };
  }

  // ---------------------------------------------------------------- network

  const STREAM_HINT = /event-stream|x-ndjson|chunked/i;
  let reqSeq = 0;

  const origFetch = window.fetch;
  window.fetch = function (...args) {
    let url = '', method = 'GET';
    try {
      const input = args[0];
      url = typeof input === 'string' ? input : (input?.url ?? String(input));
      method = (args[1]?.method || input?.method || 'GET').toUpperCase();
    } catch { /* never mind, we only observe */ }

    const id = `f${++reqSeq}`;
    const started = now();
    log('fetch:start', { id, method, url: url.slice(0, 300) });

    let p;
    try {
      p = origFetch.apply(this, args);
    } catch (e) {
      log('fetch:throw', { id, error: String(e) });
      throw e;
    }

    return p.then(res => {
      const ttfb = now() - started;
      const ct = (() => { try { return res.headers.get('content-type') || ''; } catch { return ''; } })();
      log('fetch:headers', { id, status: res.status, ttfb, contentType: ct });

      // Reads a clone of the stream in parallel so we can timestamp when it actually
      // closes. The original is never touched — the page gets its answer untouched.
      try {
        const clone = res.clone();
        if (clone.body) {
          (async () => {
            const reader = clone.body.getReader();
            let bytes = 0, chunks = 0, tail = '';
            let firstChunkAt = null, lastChunkAt = now();
            // The gaps BETWEEN chunks are what decide whether the heuristic tier is safe:
            // extended thinking gives long silences mid-stream, and they must never be
            // mistaken for a finished answer.
            let maxGapMs = 0, maxGapAfterChunk = 0;
            const longGaps = [];
            const dec = new TextDecoder();
            try {
              for (;;) {
                const { done, value } = await reader.read();
                if (done) break;
                const t = now();
                if (firstChunkAt === null) firstChunkAt = t;
                else {
                  const gap = t - lastChunkAt;
                  if (gap > maxGapMs) { maxGapMs = gap; maxGapAfterChunk = chunks; }
                  // Anything over half a second is interesting — that is the order of
                  // magnitude at which a naive "done?" heuristic would fire.
                  if (gap > 500 && longGaps.length < 40) longGaps.push({ afterChunk: chunks, gapMs: gap });
                }
                chunks++;
                bytes += value?.byteLength || 0;
                lastChunkAt = t;
                if (chunks <= 400) {
                  // Keep the tail so we can see what a terminating event looks like.
                  tail = (tail + dec.decode(value, { stream: true })).slice(-600);
                }
              }
            } catch (e) {
              log('stream:error', { id, error: String(e) });
            }
            const streamed = chunks > 3 || STREAM_HINT.test(ct);
            log('stream:end', {
              id,
              url: url.slice(0, 200),
              chunks,
              bytes,
              totalMs: now() - started,
              ttfbToFirstChunkMs: firstChunkAt === null ? null : firstChunkAt - started,
              maxGapMs,
              maxGapAfterChunk,
              longGaps,
              gapAfterLastChunkMs: now() - lastChunkAt,
              streamed,
              // The tail is kept only for streaming answers. It exists for a single
              // purpose — finding the terminator, `message_stop` or `[DONE]` — and it
              // always sits in a stream. Saving it for every ordinary JSON response
              // instead produced a report full of the user's notes, conversation text
              // and account details, in a file whose entire point is that it should be
              // sent to someone else.
              tail: streamed ? tail.replace(/\s+/g, ' ').trim().slice(-400) : null,
            });
          })();
        }
      } catch (e) {
        log('stream:clone-failed', { id, error: String(e) });
      }
      return res;
    }, err => {
      log('fetch:error', { id, url: url.slice(0, 200), error: String(err), totalMs: now() - started });
      throw err;
    });
  };

  const origOpen = XMLHttpRequest.prototype.open;
  const origSend = XMLHttpRequest.prototype.send;
  XMLHttpRequest.prototype.open = function (method, url, ...rest) {
    try { this.__vibly = { method: String(method).toUpperCase(), url: String(url) }; } catch {}
    return origOpen.call(this, method, url, ...rest);
  };
  XMLHttpRequest.prototype.send = function (...args) {
    const meta = this.__vibly;
    if (meta) {
      const id = `x${++reqSeq}`;
      const started = now();
      let progressCount = 0;
      log('xhr:start', { id, method: meta.method, url: meta.url.slice(0, 300) });
      this.addEventListener('progress', () => { progressCount++; });
      this.addEventListener('loadend', () => {
        log('xhr:end', {
          id, url: meta.url.slice(0, 200), status: this.status,
          totalMs: now() - started, progressEvents: progressCount,
          streamed: progressCount > 3,
        });
      });
    }
    return origSend.apply(this, args);
  };

  const OrigWS = window.WebSocket;
  function ViblyWebSocket(url, protocols) {
    const ws = protocols === undefined ? new OrigWS(url) : new OrigWS(url, protocols);
    const id = `w${++reqSeq}`;
    const started = now();
    let inbound = 0, outbound = 0, lastInboundAt = null;

    /**
     * The gaps are computed on EVERY frame, not only the logged ones. Copilot was
     * measured 2026-08-09 with only every 25th frame in the report, and two questions
     * then went unanswered that the socket had had the answer to all along: what ends a
     * turn, and whether there are long pauses mid-answer. Sampling cannot answer either
     * — a maximum is by definition the one you didn't happen to sample.
     */
    let maxGapMs = 0, prevSample = null;
    const longGaps = [];

    /** Silence that separates turns. Below it is the stream's ordinary jitter. */
    const IDLE_MS = 1000;

    const socket = { id, url: String(url).slice(0, 300), inbound: 0, outbound: 0, maxGapMs: 0, longGaps, lastSample: null };
    sockets.push(socket);

    log('ws:open', { id, url: String(url).slice(0, 300) });
    ws.addEventListener('message', ev => {
      inbound++;
      const gap = lastInboundAt === null ? null : now() - lastInboundAt;
      lastInboundAt = now();

      let sample = '';
      try { sample = typeof ev.data === 'string' ? ev.data.slice(0, 200) : `[binary ${ev.data?.size ?? '?'}B]`; } catch {}
      sample = sample.replace(/\s+/g, ' ');

      if (gap !== null && gap > maxGapMs) maxGapMs = gap;

      /**
       * The frame BEFORE the silence is the turn's last, and therefore the only
       * sentinel candidate. It is logged whether or not it happens to be a sample —
       */
      if (gap !== null && gap >= IDLE_MS) {
        longGaps.push({ afterFrame: inbound - 1, gapMs: gap });
        log('ws:idle', { id, afterFrame: inbound - 1, gapMs: gap, lastFrameBeforeGap: prevSample });
      }

      prevSample = sample;
      Object.assign(socket, { inbound, maxGapMs, lastSample: sample });

      // Only the first and every 25th frame are logged in the timeline, otherwise the report drowns.
      if (inbound <= 5 || inbound % 25 === 0) {
        log('ws:message', { id, n: inbound, gapMs: gap, sample });
      }
    });
    const origWsSend = ws.send.bind(ws);
    ws.send = function (data) {
      outbound++;
      socket.outbound = outbound;
      let sample = '';
      try { sample = typeof data === 'string' ? data.slice(0, 200) : `[binary]`; } catch {}
      log('ws:send', { id, n: outbound, sample: sample.replace(/\s+/g, ' ') });
      return origWsSend(data);
    };
    ws.addEventListener('close', () => {
      log('ws:close', { id, inbound, outbound, totalMs: now() - started });
    });
    return ws;
  }
  ViblyWebSocket.prototype = OrigWS.prototype;
  Object.assign(ViblyWebSocket, { CONNECTING: 0, OPEN: 1, CLOSING: 2, CLOSED: 3 });
  window.WebSocket = ViblyWebSocket;

  // ---------------------------------------------------------------- DOM

  const STOP_RE = /\b(stop|stoppa|avbryt|cancel|abort|halt|sluta)\b/i;
  const SEND_RE = /\b(send|skicka|submit)\b/i;

  function isCandidate(el, re) {
    const hay = [
      el.getAttribute('aria-label'),
      el.getAttribute('title'),
      el.getAttribute('data-testid'),
      el.getAttribute('data-test-id'),
      el.id,
      el.textContent?.slice(0, 40),
    ].filter(Boolean).join(' ');
    return re.test(hay);
  }

  const seenStop = new Map();  // selector -> description
  let present = new Set();
  let scanQueued = false;

  function scan() {
    scanQueued = false;
    let found = new Set();
    let nodes;
    try {
      nodes = document.querySelectorAll('button,[role="button"],a[href="#"]');
    } catch { return; }
    for (const el of nodes) {
      if (!isCandidate(el, STOP_RE)) continue;
      // Invisible buttons don't count as present — many UIs keep them in the DOM.
      const visible = !!(el.offsetParent || el.getClientRects().length);
      if (!visible) continue;
      const sel = suggestSelector(el);
      found.add(sel);
      if (!seenStop.has(sel)) seenStop.set(sel, describe(el));
    }
    for (const sel of found) {
      if (!present.has(sel)) log('stopbutton:appear', { selector: sel, info: seenStop.get(sel) });
    }
    for (const sel of present) {
      if (!found.has(sel)) log('stopbutton:disappear', { selector: sel });
    }
    present = found;
  }

  /**
   * The throttle is a resolution floor, and the stop-button numbers this file produces
   * have to be read against it. Both ends of a gap are placed by a scan that can be up
   * to 250 ms late, so every appear/disappear pair carries that error per endpoint — and
   * a flicker shorter than the throttle can fall inside one window and never be logged
   * at all. Copilot's stopButtonFlickerMs, 357 and 283 ms, sits close to that floor.
   *
   * The unthrottled vantage point is the sensor: ai-sensor.js runs `check` as the
   * MutationObserver's own callback, so a gap this probe cannot see is visible from in
   * there. Measuring below 250 ms means timing it inside the sensor — not lowering this
   * number, which only trades the floor back for hundreds of scans per answer.
   */
  const observer = new MutationObserver(() => {
    if (scanQueued) return;
    scanQueued = true;
    setTimeout(scan, 250);   // throttling — otherwise we scan hundreds of times per answer
  });
  try {
    observer.observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['aria-label', 'disabled', 'class', 'data-testid'] });
  } catch (e) {
    console.warn('[Vibly] MutationObserver could not be started:', e);
  }
  scan();

  // ---------------------------------------------------------------- what grew, and where

  /*
    THE QUESTION THIS SECTION EXISTS FOR: on an agentic surface — cowork, claude code —
    the stop button appears within ~300 ms of the send and then stands for minutes while
    the model runs tools, reads files and thinks. The answer itself may not begin for a
    long time after that. Viblyy currently treats the button as "the answer is arriving",
    which on those two surfaces is wrong by minutes.

    So: is there a handle that separates the working phase from the writing phase? The
    answer is not guessable and must not be guessed. What is recorded below is WHERE the
    page grew, WHEN, and BY HOW MUCH.

    NEVER WHAT IT SAID. No text is stored, logged or reported — only lengths. The
    character counts come from subtracting two string lengths, and neither string is
    kept. That distinction is the whole reason this is a tolerable thing to run over a
    private conversation, and anything added here has to preserve it. `describe()` above
    is deliberately NOT used: it captures 60 characters of text, which is right for a
    button label and wrong for every element in this section.
  */

  const MAX_CONTAINERS = 60;
  const GROWTH_EMIT_MS = 500;

  /** An element's structure, with nothing of what it contains. */
  function signature(el) {
    if (!el || el.nodeType !== 1) return null;
    const tag = el.tagName.toLowerCase();
    const testid = el.getAttribute('data-testid') || el.getAttribute('data-test-id');
    if (testid) return `${tag}[data-testid="${testid}"]`;
    const role = el.getAttribute('role');
    if (role) return `${tag}[role="${role}"]`;
    const aria = el.getAttribute('aria-label');
    // A label is authored, not typed by the user — the same class of string the stop
    // button is already recognised by.
    if (aria) return `${tag}[aria-label="${aria}"]`;
    const cls = (typeof el.className === 'string' ? el.className : '')
      .split(/\s+/).filter(c => c && c.length < 30).slice(0, 2);
    return cls.length ? `${tag}.${cls.join('.')}` : tag;
  }

  /**
   * Three levels of structure above a growing text node.
   *
   * One level is not enough to tell the phases apart: prose and a tool's output may
   * both land in a bare <p> or <div>, and what differs is the block they sit inside.
   * Three is where the wrapper with the meaningful attribute has been in the markup we
   * have seen, and it stays short enough to read in a report.
   */
  function pathOf(el) {
    const parts = [];
    let node = el;
    for (let i = 0; i < 3 && node && node.nodeType === 1; i++) {
      parts.unshift(signature(node));
      node = node.parentElement;
    }
    return parts.join(' > ');
  }

  const growth = new Map();   // path -> { path, chars, events, firstAt, lastAt, pending, emittedAt }
  const blocks = new Map();   // signature -> { signature, path, count, firstAt }

  // Machinery, not content. The inspection script's own <script> tag was the loudest
  // row in the first harness run, at two million characters per second.
  const IGNORED = new Set(['SCRIPT', 'STYLE', 'NOSCRIPT', 'TEMPLATE', 'HEAD', 'TITLE', 'LINK', 'META']);

  function noteGrowth(el, chars) {
    if (!el || chars <= 0) return;
    if (IGNORED.has(el.tagName)) return;
    const path = pathOf(el);
    if (!path) return;

    let g = growth.get(path);
    if (!g) {
      if (growth.size >= MAX_CONTAINERS) return;
      g = { path, chars: 0, events: 0, firstAt: now(), lastAt: now(), pending: 0, emittedAt: 0 };
      growth.set(path, g);
      // The first time anything grew here, relative to the send. This is the line the
      // whole measurement is for: on an agentic turn there should be one of these
      // early (the tool blocks) and one much later (the answer).
      log('grew:first', { path, chars });
    }

    g.chars += chars;
    g.events += 1;
    g.lastAt = now();
    g.pending += chars;

    // Throttled per container. Streaming prose produces mutations faster than the
    // timeline's 2000-event cap could survive, and the shape is in the rate, not in
    // each individual append.
    if (g.lastAt - g.emittedAt >= GROWTH_EMIT_MS) {
      log('grew', { path, chars: g.pending, totalChars: g.chars, events: g.events });
      g.pending = 0;
      g.emittedAt = g.lastAt;
    }
  }

  function noteBlock(el) {
    const sig = signature(el);
    if (!sig) return;
    let b = blocks.get(sig);
    if (!b) {
      if (blocks.size >= MAX_CONTAINERS * 3) return;
      b = { signature: sig, path: pathOf(el), count: 0, firstAt: now() };
      blocks.set(sig, b);
      log('block:first', { signature: sig, path: b.path });
    }
    b.count += 1;
  }

  /*
    `characterDataOldValue` is on because the delta needs the previous length. The old
    string is read for `.length` and then dropped on the same line; it is never stored,
    never logged, and never reaches the report.
  */
  const textObserver = new MutationObserver(records => {
    for (const r of records) {
      if (r.type === 'characterData') {
        const delta = (r.target.data?.length ?? 0) - (r.oldValue?.length ?? 0);
        if (delta > 0) noteGrowth(r.target.parentElement, delta);
        continue;
      }
      /*
        Added MINUS removed, and that subtraction is the whole accuracy of this.

        `el.textContent += more` does not extend the text node — it drops the old one
        and inserts a new one carrying the whole string. Counting only what arrived
        therefore counts the entire answer again on every append: the harness wrote 480
        characters and the first version of this reported 9840. Subtracting what left in
        the same record gives the real delta whichever way the page appends.
      */
      let added = 0;
      let removed = 0;
      let parent = null;

      for (const node of r.removedNodes) {
        if (node.nodeType === 3) removed += node.data?.length ?? 0;
      }
      for (const node of r.addedNodes) {
        if (node.nodeType === 3) {
          added += node.data?.length ?? 0;
          parent ??= node.parentElement ?? r.target;
        } else if (node.nodeType === 1) {
          noteBlock(node);
          added += node.textContent?.length ?? 0;
          parent ??= node;
        }
      }
      if (added > removed) noteGrowth(parent ?? r.target, added - removed);
    }
  });

  try {
    textObserver.observe(document.documentElement, {
      characterData: true, characterDataOldValue: true, childList: true, subtree: true,
    });
  } catch (e) {
    console.warn('[Vibly] the growth observer could not be started:', e);
  }

  // ---------------------------------------------------------------- send detection

  const composers = new Map();

  function noteComposer(el) {
    if (!el) return;
    const sel = suggestSelector(el);
    if (sel && !composers.has(sel)) {
      composers.set(sel, describe(el));
      log('composer:seen', { selector: sel, info: describe(el) });
    }
  }

  function onKeydown(ev) {
    const el = ev.target;
    if (!el || ev.key !== 'Enter' || ev.shiftKey) return;
    const editable = el.isContentEditable || /^(textarea|input)$/i.test(el.tagName || '');
    if (!editable) return;
    noteComposer(el);
    mark('Enter in the input field');
  }

  function onClick(ev) {
    const el = ev.target?.closest?.('button,[role="button"]');
    if (!el) return;
    if (isCandidate(el, SEND_RE) || el.getAttribute('type') === 'submit') {
      log('sendbutton:click', { info: describe(el) });
      mark('click on send button');
    } else if (isCandidate(el, STOP_RE)) {
      log('stopbutton:click', { info: describe(el) });
    }
  }

  document.addEventListener('keydown', onKeydown, true);
  document.addEventListener('click', onClick, true);
  document.addEventListener('focusin', ev => {
    const el = ev.target;
    if (el?.isContentEditable || /^(textarea)$/i.test(el?.tagName || '')) noteComposer(el);
  }, true);

  // ---------------------------------------------------------------- report

  /** Raw JSON to pass on. Run copy(VIBLY.report()). */
  function buildReport() {
    return JSON.stringify({
      site: location.origin,
      path: location.pathname.replace(/[0-9a-f]{8,}/gi, '<id>'),
      userAgent: navigator.userAgent,
      capturedAt: new Date().toISOString(),
      durationMs: now(),
      stopButtonCandidates: [...seenStop.entries()].map(([selector, info]) => ({ selector, ...info })),
      composerCandidates: [...composers.entries()].map(([selector, info]) => ({ selector, ...info })),

      /*
        Where the page grew, biggest first. Lengths and timings only — see the comment
        above `signature()` for why there is no text here and must not be.
      */
      growth: [...growth.values()]
        .sort((a, b) => b.chars - a.chars)
        .map(({ path, chars, events, firstAt, lastAt }) => ({
          path, chars, events, firstAt, lastAt, spanMs: lastAt - firstAt,
          charsPerSec: lastAt > firstAt ? Math.round((chars / (lastAt - firstAt)) * 1000) : null,
        })),
      blocks: [...blocks.values()].sort((a, b) => a.firstAt - b.firstAt),

      sockets,
      timeline,
    }, null, 2);
  }

  window.VIBLY = {
    mark,
    timeline,
    report: buildReport,

    /** A short text overview in the console — good for seeing whether the capture made sense. */
    summary() {
      const streams = timeline.filter(e => e.type === 'stream:end' && e.detail.streamed);
      console.log('%c[Vibly] Streaming requests:', 'font-weight:bold');
      console.table(streams.map(e => ({
        url: e.detail.url, chunks: e.detail.chunks, totalMs: e.detail.totalMs, sinceSend: e.sinceSend,
      })));
      if (sockets.length) {
        console.log('%c[Vibly] WebSockets:', 'font-weight:bold');
        console.table(sockets.map(s => ({
          id: s.id, frames: s.inbound, sent: s.outbound, maxGapMs: s.maxGapMs, longGaps: s.longGaps.length,
        })));
        console.log('%c[Vibly] The last frame before each silence — sentinel candidates:', 'font-weight:bold');
        for (const s of sockets) for (const g of s.longGaps) console.log(`  ${s.id} frame ${g.afterFrame}, then ${g.gapMs} ms of silence`);
      }
      console.log('%c[Vibly] Stop button candidates:', 'font-weight:bold');
      console.table([...seenStop.values()]);

      /*
        The one to read for this question. On an agentic turn the containers that grew
        while tools ran and the container the answer was written into should be
        different rows — and the second should have a much later `firstAt` and a
        steadier `charsPerSec`. If they are the same row, there is no structural handle
        and the growth rate is the only thing left to work with.
      */
      const firstSend = timeline.find(e => e.type === 'SEND')?.t ?? 0;
      const stopUp = timeline.find(e => e.type === 'stopbutton:appear')?.t ?? null;
      console.log('%c[Vibly] Where the page grew, and when:', 'font-weight:bold');
      console.table([...growth.values()]
        .sort((a, b) => a.firstAt - b.firstAt)
        .map(g => ({
          path: g.path.length > 70 ? `…${g.path.slice(-68)}` : g.path,
          firstAt: `+${((g.firstAt - firstSend) / 1000).toFixed(1)}s`,
          chars: g.chars,
          spanMs: g.lastAt - g.firstAt,
          charsPerSec: g.lastAt > g.firstAt ? Math.round((g.chars / (g.lastAt - g.firstAt)) * 1000) : null,
        })));
      if (stopUp !== null) {
        console.log(`[Vibly] the stop button appeared at +${((stopUp - firstSend) / 1000).toFixed(1)}s. ` +
          'Anything that first grew long after that is a candidate for the answer itself.');
      }
      const sends = timeline.filter(e => e.type === 'SEND').length;
      console.log(`[Vibly] ${sends} messages sent, ${timeline.length} events in total.`);
      if (!sends) console.warn('[Vibly] No SENDs detected — run VIBLY.mark("manual") just before you send.');
    },

    stop() {
      window.fetch = origFetch;
      XMLHttpRequest.prototype.open = origOpen;
      XMLHttpRequest.prototype.send = origSend;
      window.WebSocket = OrigWS;
      observer.disconnect();
      textObserver.disconnect();
      document.removeEventListener('keydown', onKeydown, true);
      document.removeEventListener('click', onClick, true);

      // The report is put aside before VIBLY disappears. Without this, stop() took the
      // only reference to the measurement with it: timeline and seenStop live on in the
      // closure but become unreachable, and the whole session has to be redone. That
      // happened for real on Gemini 2026-08-04 — eight messages and 193 events, gone in one call.
      window.VIBLY_REPORT = buildReport();

      delete window.VIBLY;
      console.log('[Vibly] Uninstalled. The report is still here — run: copy(VIBLY_REPORT)');
    },
  };

  console.log('%c[Vibly] Inspection active.', 'color:#06c;font-weight:bold',
    '\nSend 2–3 messages (one short, one long), then run:\n  VIBLY.summary()\n  copy(VIBLY.report())');
})();
