/**
 * Flow — inspektionsscript för AI-providers
 *
 * Klistra in hela filen i devtools-konsolen på en AI-tjänst (claude.ai, chatgpt.com, ...).
 * Skicka sedan 2–3 meddelanden, gärna ett kort och ett långt.
 * Kör till sist:  copy(FLOW.report())
 * och klistra in resultatet till mig.
 *
 * Scriptet observerar bara. Det ändrar aldrig requests, svar eller DOM.
 * Avinstallera med FLOW.stop().
 */
(() => {
  if (window.FLOW) {
    console.warn('[Flow] Redan installerat. Kör FLOW.stop() först om du vill starta om.');
    return;
  }

  const T0 = performance.now();
  const now = () => Math.round(performance.now() - T0);
  const timeline = [];
  const MAX_EVENTS = 2000;

  /**
   * Sammanfattning per WebSocket, vid sidan av tidslinjen. Fetch-strömmar får sin
   * i `stream:end`; sockets hade ingen alls, och en socket som lever genom hela
   * sessionen stänger aldrig — då kommer sammanfattningen aldrig.
   */
  const sockets = [];

  // Senaste tidpunkt då användaren verkade skicka ett meddelande. Allt i
  // rapporten redovisas relativt denna, för det är den som gör tidsstämplarna läsbara.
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

  /** Bygger ett stabilt selektorförslag för ett element, mest stabila attribut först. */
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
    // Klassnamn sist — de är oftast genererade och ruttnar snabbast.
    const cls = (el.className && typeof el.className === 'string' ? el.className : '')
      .split(/\s+/).filter(c => c && c.length < 30).slice(0, 3);
    return cls.length ? `${tag}.${cls.map(c => CSS.escape(c)).join('.')}` : tag;
  }

  /** Plockar ut de attribut som är intressanta när man ska skriva en registerpost. */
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

  // ---------------------------------------------------------------- nätverk

  const STREAM_HINT = /event-stream|x-ndjson|chunked/i;
  let reqSeq = 0;

  const origFetch = window.fetch;
  window.fetch = function (...args) {
    let url = '', method = 'GET';
    try {
      const input = args[0];
      url = typeof input === 'string' ? input : (input?.url ?? String(input));
      method = (args[1]?.method || input?.method || 'GET').toUpperCase();
    } catch { /* strunt i det, vi observerar bara */ }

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

      // Läser en klon av strömmen parallellt för att kunna tidsstämpla när den
      // faktiskt stängs. Originalet rörs aldrig — sidan får sitt svar orört.
      try {
        const clone = res.clone();
        if (clone.body) {
          (async () => {
            const reader = clone.body.getReader();
            let bytes = 0, chunks = 0, tail = '';
            let firstChunkAt = null, lastChunkAt = now();
            // Gapen MELLAN chunks är det som avgör om heuristik-tiern är säker:
            // extended thinking ger långa tystnader mitt i en ström, och de får
            // aldrig misstas för ett avslutat svar.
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
                  // Allt över en halv sekund är intressant — det är i den
                  // storleksordningen en naiv "klart?"-heuristik skulle utlösa.
                  if (gap > 500 && longGaps.length < 40) longGaps.push({ afterChunk: chunks, gapMs: gap });
                }
                chunks++;
                bytes += value?.byteLength || 0;
                lastChunkAt = t;
                if (chunks <= 400) {
                  // Behåll svansen så vi ser hur ett avslutande event ser ut.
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
              // Svansen behålls bara för strömmande svar. Den finns för ett enda
              // syfte — hitta avslutningsmarkören, `message_stop` eller `[DONE]` —
              // och den sitter alltid i en ström. Att spara den för varje vanlig
              // JSON-respons gav i stället en rapport full av användarens
              // minnesanteckningar, konversationstext och kontouppgifter, i en fil
              // vars hela poäng är att den ska skickas till någon annan.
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
     * Gapen räknas på VARJE frame, inte bara de loggade. Copilot mättes
     * 2026-08-09 med bara var 25:e frame i rapporten, och då gick två frågor
     * obesvarade som socketen hade svaret på hela tiden: vad som avslutar en tur,
     * och om det finns långa pauser mitt i ett svar. Stickprov kan inte svara på
     * någondera — ett maxvärde är per definition det man inte råkade prova.
     */
    let maxGapMs = 0, prevSample = null;
    const longGaps = [];

    /** Tystnad som skiljer turer åt. Under den är det strömmens normala hackighet. */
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
       * Ramen FÖRE tystnaden är turens sista, och därmed enda sentinel-kandidaten.
       * Den loggas oavsett om den råkar vara ett stickprov — det är hela poängen.
       */
      if (gap !== null && gap >= IDLE_MS) {
        longGaps.push({ afterFrame: inbound - 1, gapMs: gap });
        log('ws:idle', { id, afterFrame: inbound - 1, gapMs: gap, lastFrameBeforeGap: prevSample });
      }

      prevSample = sample;
      Object.assign(socket, { inbound, maxGapMs, lastSample: sample });

      // Bara de första och var 25:e frame loggas i tidslinjen, annars dränks rapporten.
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
      // Osynliga knappar räknas inte som närvarande — många UI:n behåller dem i DOM:en.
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
    setTimeout(scan, 250);   // strypning — annars skannar vi hundratals gånger per svar
  });
  try {
    observer.observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['aria-label', 'disabled', 'class', 'data-testid'] });
  } catch (e) {
    console.warn('[Flow] MutationObserver kunde inte startas:', e);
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
    mark('Enter i inmatningsfältet');
  }

  function onClick(ev) {
    const el = ev.target?.closest?.('button,[role="button"]');
    if (!el) return;
    if (isCandidate(el, SEND_RE) || el.getAttribute('type') === 'submit') {
      log('sendbutton:click', { info: describe(el) });
      mark('klick på skicka-knapp');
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

  /** Rå JSON att skicka vidare. Kör copy(FLOW.report()). */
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

    /** Kort textöversikt i konsolen — bra för att se om fångsten blev vettig. */
    summary() {
      const streams = timeline.filter(e => e.type === 'stream:end' && e.detail.streamed);
      console.log('%c[Flow] Streamande requests:', 'font-weight:bold');
      console.table(streams.map(e => ({
        url: e.detail.url, chunks: e.detail.chunks, totalMs: e.detail.totalMs, sinceSend: e.sinceSend,
      })));
      if (sockets.length) {
        console.log('%c[Flow] WebSockets:', 'font-weight:bold');
        console.table(sockets.map(s => ({
          id: s.id, frames: s.inbound, skickade: s.outbound, maxGapMs: s.maxGapMs, längreGap: s.longGaps.length,
        })));
        console.log('%c[Flow] Sista ramen före varje tystnad — sentinel-kandidater:', 'font-weight:bold');
        for (const s of sockets) for (const g of s.longGaps) console.log(`  ${s.id} frame ${g.afterFrame}, sedan ${g.gapMs} ms tyst`);
      }
      console.log('%c[Flow] Stopp-knappskandidater:', 'font-weight:bold');
      console.table([...seenStop.values()]);
      const sends = timeline.filter(e => e.type === 'SEND').length;
      console.log(`[Flow] ${sends} skickade meddelanden, ${timeline.length} events totalt.`);
      if (!sends) console.warn('[Flow] Inga SEND upptäckta — kör FLOW.mark("manuell") precis innan du skickar.');
    },

    stop() {
      window.fetch = origFetch;
      XMLHttpRequest.prototype.open = origOpen;
      XMLHttpRequest.prototype.send = origSend;
      window.WebSocket = OrigWS;
      observer.disconnect();
      document.removeEventListener('keydown', onKeydown, true);
      document.removeEventListener('click', onClick, true);

      // Rapporten läggs undan innan FLOW försvinner. Utan det här tog stop() med sig
      // enda referensen till mätningen: timeline och seenStop lever kvar i closuren
      // men blir onåbara, och hela sessionen måste göras om. Det hände skarpt på
      // Gemini 2026-08-04 — åtta meddelanden och 193 events, borta i ett anrop.
      window.FLOW_REPORT = buildReport();

      delete window.FLOW;
      console.log('[Flow] Avinstallerat. Rapporten ligger kvar — kör: copy(FLOW_REPORT)');
    },
  };

  console.log('%c[Flow] Inspektion aktiv.', 'color:#06c;font-weight:bold',
    '\nSkicka 2–3 meddelanden (ett kort, ett långt), kör sedan:\n  FLOW.summary()\n  copy(FLOW.report())');
})();
