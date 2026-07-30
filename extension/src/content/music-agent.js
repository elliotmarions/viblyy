/**
 * Flow — music-agent
 *
 * Körs i musikflikar och äger ALL direktkontakt med media-element:
 * upptäckt, "spelas det?", volymramper, och attribution av vem som senast
 * ändrade volymen. Ingen selektor mot någon specifik tjänst finns här — det
 * generiska lagret ska klara Spotify Web, YouTube Music, SoundCloud, Tidal,
 * Bandcamp och poddspelare utan att veta vilken det är.
 *
 * Service workern får aldrig äga en ramp. Den skickar ett kommando
 * ("duck till 0.15 över 400 ms") och den här filen kör hela förloppet, för
 * MV3-workern kan somna mitt i.
 */
(() => {
  'use strict';
  if (window.__flowMusicAgent) return;
  window.__flowMusicAgent = true;

  // Hur länge efter ett eget kommando en volymändring antas vara vår egen.
  const SELF_ECHO_MS = 500;
  // Så nära det satta värdet en ändring måste ligga för att räknas som vårt eko.
  const EPSILON = 0.005;
  // Hur många gånger vi återtar volymen från en spelare som återställer den själv.
  const MAX_REASSERTS = 3;

  const log = (...a) => { if (window.__flowDebug) console.log('[Flow/music]', ...a); };

  // ------------------------------------------------------------ upptäckt

  /**
   * Media-element göms ofta i shadow roots (Spotify, flera webbkomponent-baserade
   * spelare). En vanlig querySelectorAll missar dem helt, så vi går ner i varje
   * öppen shadow root vi hittar. Stängda shadow roots är oåtkomliga — det är en
   * av de få situationer där en adapter faktiskt behövs.
   */
  function collectMedia(root = document, out = [], depth = 0) {
    if (depth > 8) return out;
    let nodes;
    try { nodes = root.querySelectorAll('audio,video,*'); } catch { return out; }
    for (const el of nodes) {
      if (el instanceof HTMLMediaElement) {
        if (!out.includes(el)) out.push(el);
      } else if (el.shadowRoot) {
        collectMedia(el.shadowRoot, out, depth + 1);
      }
    }
    return out;
  }

  /**
   * "Spelas det ljud just nu?" Notera att .paused === false inte räcker: ett
   * element kan vara ospausat men buffra, vara muteat eller ha volym 0.
   */
  function isPlaying(el) {
    return !!el && !el.paused && !el.ended && !el.muted
      && el.readyState >= 2 && el.volume > 0 && el.currentTime > 0;
  }

  /** Element vi bryr oss om: spelar nu, eller är pausat men laddat med innehåll. */
  function isRelevant(el) {
    return isPlaying(el) || (el.currentTime > 0 && el.readyState >= 2);
  }

  // ------------------------------------------------------------ ramp-klocka

  /**
   * Chrome strypar setTimeout/setInterval och requestAnimationFrame till ~1 Hz i
   * dolda flikar — och musikfliken är nästan alltid dold. En 400 ms-fade skulle
   * då bli ett enda hopp, alltså ingen fade alls.
   *
   * MessageChannel-meddelanden ligger i den vanliga task-kön och omfattas inte av
   * timer-strypningen. Vi driver därför rampen med en ping-pong-loop och släpper
   * fram en volymändring var ~10 ms. Loopen är hårt tidsbegränsad av rampens längd,
   * så den kan inte snurra vidare och äta CPU.
   */
  function rampTicker(durationMs, onTick, onDone) {
    const chan = new MessageChannel();
    const started = performance.now();
    let lastApplied = -Infinity;
    let cancelled = false;

    chan.port1.onmessage = () => {
      if (cancelled) return;
      const elapsed = performance.now() - started;
      if (elapsed >= durationMs) {
        onTick(1);
        chan.port1.onmessage = null;
        onDone?.();
        return;
      }
      if (elapsed - lastApplied >= 10) {
        lastApplied = elapsed;
        onTick(elapsed / durationMs);
      }
      chan.port2.postMessage(0);
    };
    chan.port2.postMessage(0);

    return () => { cancelled = true; chan.port1.onmessage = null; };
  }

  // Mjuk in-/utfasning. Linjär volym låter abrupt i början och trögt i slutet.
  const ease = t => t * t * (3 - 2 * t);

  // ------------------------------------------------------------ per-element-state

  /** @type {WeakMap<HTMLMediaElement, object>} */
  const states = new WeakMap();

  function stateOf(el) {
    let s = states.get(el);
    if (!s) {
      s = {
        expected: el.volume,      // värdet vi senast satte
        suppressUntil: 0,         // eko-fönster efter eget kommando
        volumeBeforeDuck: null,   // volym innan VI dämpade
        duckedByUs: false,
        pausedByUs: false,
        lastActor: 'user',        // 'user' | 'extension'
        reasserts: 0,             // hur ofta spelaren tagit tillbaka volymen
        cancelRamp: null,
      };
      states.set(el, s);
      attachListeners(el, s);
    }
    return s;
  }

  /** Sätter volym och markerar den som vår, så vårt eget event inte misstolkas. */
  function applyVolume(el, v, s) {
    const clamped = Math.min(1, Math.max(0, v));
    s.expected = clamped;
    s.suppressUntil = performance.now() + SELF_ECHO_MS;
    try { el.volume = clamped; } catch (e) { log('kunde inte sätta volym', e); }
  }

  // ------------------------------------------------------------ attribution

  /**
   * Den kluriga biten (regel 1). Ett volymevent kan komma från tre håll:
   *   1. oss själva  → ignoreras
   *   2. spelaren som återställer sitt eget state  → vi tar tillbaka, ett par gånger
   *   3. användaren  → användaren vinner, vi släpper ägarskapet
   *
   * Varken tidsfönster eller värdejämförelse räcker var för sig. Ett event inom
   * eko-fönstret som INTE matchar det vi satte är en riktig användarhandling som
   * råkade ske strax efter vårt kommando, och den får inte sväljas.
   */
  function attachListeners(el, s) {
    el.addEventListener('volumechange', () => {
      const v = el.volume;
      const isEcho = performance.now() < s.suppressUntil && Math.abs(v - s.expected) < EPSILON;
      if (isEcho) return;

      // Spelaren återställde exakt till volymen före vår dämpning medan vi
      // fortfarande äger dämpningen → den kämpar emot, inte användaren.
      const looksLikePlayerRestore = s.duckedByUs
        && s.volumeBeforeDuck !== null
        && Math.abs(v - s.volumeBeforeDuck) < EPSILON;

      if (looksLikePlayerRestore && s.reasserts < MAX_REASSERTS) {
        s.reasserts++;
        log(`spelaren återställde volymen, återtar (${s.reasserts}/${MAX_REASSERTS})`);
        applyVolume(el, s.expected, s);
        report({ type: 'diagnostic', reason: 'player-restored-volume', attempts: s.reasserts });
        return;
      }
      if (looksLikePlayerRestore) {
        // Vi ger upp hellre än att slåss i en loop. Det här är signalen till
        // popupen om att tjänsten behöver en adapter.
        s.duckedByUs = false;
        report({ type: 'diagnostic', reason: 'ducking-unsupported', origin: location.origin });
        return;
      }

      s.lastActor = 'user';
      s.duckedByUs = false;
      s.volumeBeforeDuck = null;
      s.expected = v;
      log('användaren ändrade volymen till', v);
      report({ type: 'actor', actor: 'user', action: 'volume' });
    });

    for (const ev of ['pause', 'play']) {
      el.addEventListener(ev, () => {
        if (performance.now() < s.suppressUntil) return;   // vårt eget kommando
        s.lastActor = 'user';
        if (ev === 'play') s.pausedByUs = false;
        else s.pausedByUs = false;   // användaren pausade — vi äger inte pausen
        report({ type: 'actor', actor: 'user', action: ev });
      });
    }
  }

  // ------------------------------------------------------------ kommandon

  function activeElements() {
    return collectMedia().filter(isRelevant);
  }

  function duck(targetVolume, fadeMs) {
    const els = activeElements().filter(isPlaying);
    if (!els.length) return { ok: true, affected: 0, reason: 'inget spelar' };

    let affected = 0;
    for (const el of els) {
      const s = stateOf(el);
      if (s.duckedByUs) continue;           // redan dämpat av oss
      s.cancelRamp?.();
      s.volumeBeforeDuck = el.volume;
      s.duckedByUs = true;
      s.lastActor = 'extension';
      s.reasserts = 0;
      const from = el.volume;
      const to = Math.min(targetVolume, from);   // dämpa aldrig uppåt
      s.cancelRamp = rampTicker(fadeMs, p => applyVolume(el, from + (to - from) * ease(p), s));
      affected++;
    }
    return { ok: true, affected };
  }

  function restore(fadeMs, mode) {
    const els = activeElements();
    let affected = 0;
    for (const el of els) {
      const s = stateOf(el);
      // Regel 1A: vi återställer bara det vi själva dämpat.
      if (mode === 'respect-manual' && !s.duckedByUs) continue;
      const target = s.volumeBeforeDuck ?? 1;
      s.cancelRamp?.();
      s.lastActor = 'extension';
      const from = el.volume;
      s.cancelRamp = rampTicker(fadeMs, p => applyVolume(el, from + (target - from) * ease(p), s), () => {
        s.duckedByUs = false;
        s.volumeBeforeDuck = null;
      });
      affected++;
    }
    return { ok: true, affected };
  }

  function pauseAll() {
    let affected = 0;
    for (const el of activeElements().filter(isPlaying)) {
      const s = stateOf(el);
      s.suppressUntil = performance.now() + SELF_ECHO_MS;
      s.pausedByUs = true;
      s.lastActor = 'extension';
      try { el.pause(); affected++; } catch (e) { log('pause misslyckades', e); }
    }
    return { ok: true, affected };
  }

  async function resumeAll(mode) {
    let affected = 0, blocked = 0;
    for (const el of activeElements()) {
      const s = stateOf(el);
      if (mode === 'respect-manual' && !s.pausedByUs) continue;
      if (!el.paused) continue;
      s.suppressUntil = performance.now() + SELF_ECHO_MS;
      s.lastActor = 'extension';
      try {
        await el.play();
        s.pausedByUs = false;
        affected++;
      } catch (e) {
        // Autoplay-policyn kan blockera play() utan användargest. Det är ett av
        // skälen till att ducking är default och paus ett tillval.
        blocked++;
        log('play() blockerades', e);
      }
    }
    if (blocked) report({ type: 'diagnostic', reason: 'autoplay-blocked', count: blocked });
    return { ok: true, affected, blocked };
  }

  function status() {
    const els = activeElements();
    const playing = els.filter(isPlaying);
    return {
      ok: true,
      origin: location.origin,
      hasMedia: els.length > 0,
      playing: playing.length > 0,
      elements: els.map(el => {
        const s = states.get(el);
        return {
          tag: el.tagName.toLowerCase(),
          playing: isPlaying(el),
          volume: Number(el.volume.toFixed(3)),
          muted: el.muted,
          duckedByUs: !!s?.duckedByUs,
          pausedByUs: !!s?.pausedByUs,
          lastActor: s?.lastActor ?? 'user',
          inShadowDom: !el.isConnected || !document.contains(el),
        };
      }),
    };
  }

  // ------------------------------------------------------------ transport

  function report(payload) {
    try {
      chrome.runtime?.sendMessage({ channel: 'flow/music-event', origin: location.origin, ...payload });
    } catch { /* workern kan sova eller kontexten vara ogiltig — tyst enligt regel 4 */ }
  }

  chrome.runtime.onMessage.addListener((msg, _sender, sendResponse) => {
    if (!msg || msg.channel !== 'flow/music-cmd') return;
    try {
      switch (msg.cmd) {
        case 'status':  sendResponse(status()); break;
        case 'duck':    sendResponse(duck(msg.volume ?? 0.15, msg.fadeMs ?? 400)); break;
        case 'restore': sendResponse(restore(msg.fadeMs ?? 400, msg.mode ?? 'respect-manual')); break;
        case 'pause':   sendResponse(pauseAll()); break;
        case 'resume':  resumeAll(msg.mode ?? 'respect-manual').then(sendResponse); return true;
        default:        sendResponse({ ok: false, error: 'okänt kommando' });
      }
    } catch (e) {
      // Regel 4: agenten får aldrig krascha eller blockera sidan.
      log('kommandot kastade', e);
      sendResponse({ ok: false, error: String(e) });
    }
    return true;
  });

  log('agent aktiv på', location.origin);
})();
