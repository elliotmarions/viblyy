/**
 * Flow — inspection script for AI providers
 *
 * Paste the whole file into the devtools console on an AI service (claude.ai, chatgpt.com, ...).
 * Then send 2–3 messages, ideally one short and one long.
 * Finally run:  copy(FLOW.report())
 * and paste the result back to me.
 *
 * The script only observes. It never changes requests, responses or the DOM.
 * Avinstallera med FLOW.stop().
 */
(() => {
  if (window.FLOW) {
    console.warn('[Flow] Already installed. Run FLOW.stop() first if you want to restart.');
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
    console.log(`%c[Flow] SEND — ${reason}`, 'color:#0a0;font-weight:bold');
  }

  // ---------------------------------------------------------------- selektorer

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
    try { this.__flow = { method: String(method).toUpperCase(), url: String(url) }; } catch {}
    return origOpen.call(this, method, url, ...rest);
  };
  XMLHttpRequest.prototype.send = function (...args) {
    const meta = this.__flow;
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
  function FlowWebSocket(url, protocols) {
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
  FlowWebSocket.prototype = OrigWS.prototype;
  Object.assign(FlowWebSocket, { CONNECTING: 0, OPEN: 1, CLOSING: 2, CLOSED: 3 });
  window.WebSocket = FlowWebSocket;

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

  const seenStop = new Map();  // selektor -> beskrivning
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

  const observer = new MutationObserver(() => {
    if (scanQueued) return;
    scanQueued = true;
    setTimeout(scan, 250);   // throttling — otherwise we scan hundreds of times per answer
  });
  try {
    observer.observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['aria-label', 'disabled', 'class', 'data-testid'] });
  } catch (e) {
    console.warn('[Flow] MutationObserver could not be started:', e);
  }
  scan();

  // ---------------------------------------------------------------- send-detektion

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

  // ---------------------------------------------------------------- rapport

  /** Raw JSON to pass on. Run copy(FLOW.report()). */
  function buildReport() {
    return JSON.stringify({
      site: location.origin,
      path: location.pathname.replace(/[0-9a-f]{8,}/gi, '<id>'),
      userAgent: navigator.userAgent,
      capturedAt: new Date().toISOString(),
      durationMs: now(),
      stopButtonCandidates: [...seenStop.entries()].map(([selector, info]) => ({ selector, ...info })),
      composerCandidates: [...composers.entries()].map(([selector, info]) => ({ selector, ...info })),
      sockets,
      timeline,
    }, null, 2);
  }

  window.FLOW = {
    mark,
    timeline,
    report: buildReport,

    /** A short text overview in the console — good for seeing whether the capture made sense. */
    summary() {
      const streams = timeline.filter(e => e.type === 'stream:end' && e.detail.streamed);
      console.log('%c[Flow] Streamande requests:', 'font-weight:bold');
      console.table(streams.map(e => ({
        url: e.detail.url, chunks: e.detail.chunks, totalMs: e.detail.totalMs, sinceSend: e.sinceSend,
      })));
      if (sockets.length) {
        console.log('%c[Flow] WebSockets:', 'font-weight:bold');
        console.table(sockets.map(s => ({
          id: s.id, frames: s.inbound, sent: s.outbound, maxGapMs: s.maxGapMs, longGaps: s.longGaps.length,
        })));
        console.log('%c[Flow] The last frame before each silence — sentinel candidates:', 'font-weight:bold');
        for (const s of sockets) for (const g of s.longGaps) console.log(`  ${s.id} frame ${g.afterFrame}, then ${g.gapMs} ms of silence`);
      }
      console.log('%c[Flow] Stopp-knappskandidater:', 'font-weight:bold');
      console.table([...seenStop.values()]);
      const sends = timeline.filter(e => e.type === 'SEND').length;
      console.log(`[Flow] ${sends} skickade meddelanden, ${timeline.length} events totalt.`);
      if (!sends) console.warn('[Flow] No SENDs detected — run FLOW.mark("manual") just before you send.');
    },

    stop() {
      window.fetch = origFetch;
      XMLHttpRequest.prototype.open = origOpen;
      XMLHttpRequest.prototype.send = origSend;
      window.WebSocket = OrigWS;
      observer.disconnect();
      document.removeEventListener('keydown', onKeydown, true);
      document.removeEventListener('click', onClick, true);

      // The report is put aside before FLOW disappears. Without this, stop() took the
      // only reference to the measurement with it: timeline and seenStop live on in the
      // closure but become unreachable, and the whole session has to be redone. That
      // happened for real on Gemini 2026-08-04 — eight messages and 193 events, gone in one call.
      window.FLOW_REPORT = buildReport();

      delete window.FLOW;
      console.log('[Flow] Uninstalled. The report is still here — run: copy(FLOW_REPORT)');
    },
  };

  console.log('%c[Flow] Inspektion aktiv.', 'color:#06c;font-weight:bold',
    '\nSend 2–3 messages (one short, one long), then run:\n  FLOW.summary()\n  copy(FLOW.report())');
})();
