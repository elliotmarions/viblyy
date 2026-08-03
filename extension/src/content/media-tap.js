/**
 * Flow — media-tap (körs i MAIN world, alltså i sidans egen JS-värld)
 *
 * Varför den här filen finns: Spotify Web håller sitt ljudelement helt utanför
 * DOM:en. Ett element skapat med `new Audio()` och spelat direkt är bara ett
 * JavaScript-objekt — `document.querySelectorAll('audio,video')` hittar det aldrig.
 * Uppmätt på open.spotify.com 2026-07-30: noll element i DOM:en under uppspelning.
 *
 * Ett content script i isolerad värld kan inte lösa det. Den världen har egna
 * kopior av DOM-prototyperna, så den ser varken sidans objekt eller fångar dess
 * anrop. Därför äger den här filen allt: registret, volymen, rampen och
 * attributionen. music-agent.js är bara budbärare mot chrome.runtime.
 *
 * Regel 4 gäller extra hårt här — vi kör i sidans värld och får aldrig gå sönder
 * på ett sätt som tar sidan med sig.
 */
(() => {
  'use strict';
  if (window.__flowMediaTap) return;
  window.__flowMediaTap = true;

  const SELF_ECHO_MS = 500;
  const EPSILON = 0.005;
  const MAX_REASSERTS = 3;

  // Hur länge efter vår egen volymändring en återställning kan antas komma från
  // spelaren. En spelare som skriver tillbaka sitt state gör det omedelbart; en
  // människa som drar i reglaget gör det sekunder senare. Utan den här gränsen
  // tolkas användarens egen justering som att spelaren bråkar, och vi drar ner
  // volymen igen mitt framför näsan på hen.
  const PLAYER_FIGHT_WINDOW_MS = 1500;

  /**
   * Alla media-element vi känner till, oavsett om de sitter i DOM:en.
   *
   * WeakRef, inte direkta referenser: sidor som YouTube skapar och släpper
   * element vid varje navigering, och ett Set med starka referenser hade hindrat
   * dem från att städas bort så länge fliken lever.
   */
  const registry = new Set();
  const known = new WeakSet();
  const states = new WeakMap();

  // ------------------------------------------------------------ registrering

  function register(el) {
    if (!(el instanceof HTMLMediaElement) || known.has(el)) return el;
    known.add(el);
    registry.add(new WeakRef(el));
    attachListeners(el);
    return el;
  }

  /**
   * Prototyp-patchning. Sidan anropar dessa på sina egna element, och det är enda
   * sättet att få tag på ett element som aldrig når DOM:en. Varje wrapper släpper
   * igenom originalanropet oförändrat — vi observerar, vi ändrar inte beteende.
   */
  function patchPrototype() {
    const proto = HTMLMediaElement.prototype;

    for (const method of ['play', 'pause', 'load']) {
      const original = proto[method];
      if (typeof original !== 'function') continue;
      proto[method] = function (...args) {
        try { register(this); } catch { /* aldrig störa sidan */ }
        return original.apply(this, args);
      };
    }

    // Volym-settern fångar element som redan spelade när vi injicerades — vi
    // behöver inte vänta på nästa play().
    const descriptor = Object.getOwnPropertyDescriptor(proto, 'volume');
    if (descriptor?.set) {
      Object.defineProperty(proto, 'volume', {
        ...descriptor,
        set(value) {
          try { register(this); } catch { /* tyst */ }
          return descriptor.set.call(this, value);
        },
      });
    }
  }

  function patchConstructors() {
    const OriginalAudio = window.Audio;
    if (typeof OriginalAudio === 'function') {
      function FlowAudio(...args) {
        const el = new OriginalAudio(...args);
        try { register(el); } catch { /* tyst */ }
        return el;
      }
      FlowAudio.prototype = OriginalAudio.prototype;
      window.Audio = FlowAudio;
    }

    const originalCreate = Document.prototype.createElement;
    Document.prototype.createElement = function (tag, ...rest) {
      const el = originalCreate.call(this, tag, ...rest);
      try {
        if (typeof tag === 'string' && /^(audio|video)$/i.test(tag)) register(el);
      } catch { /* tyst */ }
      return el;
    };
  }

  /** DOM-genomsökning inklusive öppna shadow roots — för spelare som gör rätt. */
  function scanDom(root = document, depth = 0) {
    if (depth > 8) return;
    let nodes;
    try { nodes = root.querySelectorAll('audio,video,*'); } catch { return; }
    for (const el of nodes) {
      if (el instanceof HTMLMediaElement) register(el);
      else if (el.shadowRoot) scanDom(el.shadowRoot, depth + 1);
    }
  }

  // ------------------------------------------------------------ tillstånd

  function stateOf(el) {
    let s = states.get(el);
    if (!s) {
      s = {
        expected: el.volume,
        suppressUntil: 0,
        volumeBeforeDuck: null,
        duckedByUs: false,
        pausedByUs: false,
        lastActor: 'user',
        reasserts: 0,
        duckingUnsupported: false,
        cancelRamp: null,
        lastSelfChangeAt: 0,
      };
      states.set(el, s);
    }
    return s;
  }

  function isPlaying(el) {
    try {
      return !el.paused && !el.ended && !el.muted
        && el.readyState >= 2 && el.volume > 0 && el.currentTime > 0;
    } catch { return false; }
  }

  /** Levande element, och samtidigt städning av referenser som samlats in. */
  function live() {
    const out = [];
    for (const ref of registry) {
      const el = ref.deref();
      if (!el) { registry.delete(ref); continue; }
      out.push(el);
    }
    return out;
  }

  function applyVolume(el, v, s) {
    const clamped = Math.min(1, Math.max(0, v));
    s.expected = clamped;
    s.suppressUntil = performance.now() + SELF_ECHO_MS;
    s.lastSelfChangeAt = performance.now();
    try { el.volume = clamped; } catch { /* tyst */ }
  }

  // ------------------------------------------------------------ attribution

  function attachListeners(el) {
    const s = stateOf(el);

    el.addEventListener('volumechange', () => {
      const v = el.volume;
      if (performance.now() < s.suppressUntil && Math.abs(v - s.expected) < EPSILON) return;

      // Tidsgränsen är avgörande. Utan den läses användarens egen justering
      // tillbaka mot ursprungsvolymen som att spelaren bråkar, och vi drar ner
      // volymen igen — precis när hen försöker höja den.
      const playerRestore = s.duckedByUs
        && s.volumeBeforeDuck !== null
        && Math.abs(v - s.volumeBeforeDuck) < EPSILON
        && performance.now() - (s.lastSelfChangeAt ?? 0) < PLAYER_FIGHT_WINDOW_MS;

      if (playerRestore && s.reasserts < MAX_REASSERTS) {
        s.reasserts++;
        applyVolume(el, s.expected, s);
        emit('diagnostic', { reason: 'player-restored-volume', attempts: s.reasserts });
        return;
      }
      if (playerRestore) {
        s.duckedByUs = false;
        s.duckingUnsupported = true;
        emit('diagnostic', { reason: 'ducking-unsupported' });
        return;
      }

      // Spelaren vi redan gett upp om skriver vidare. `duckedByUs` är släckt av
      // uppgivningen, så utan den här grenen faller varje sådan skrivning igenom
      // till användar-grenen nedanför och en envis spelare bokförs som en människa
      // vid reglaget — mätt 2026-08-03 tio gånger på 600 ms, ett meddelande var
      // 60:e ms som väcker service workern för något den ändå inte hanterar.
      // Volymen följer med utan att attribueras, så nästa dämpning läser rätt.
      if (s.duckingUnsupported
        && s.volumeBeforeDuck !== null
        && Math.abs(v - s.volumeBeforeDuck) < EPSILON) {
        s.expected = v;
        return;
      }

      s.lastActor = 'user';
      s.duckedByUs = false;
      s.volumeBeforeDuck = null;
      s.expected = v;
      emit('actor', { actor: 'user', action: 'volume' });
    });

    for (const ev of ['pause', 'play']) {
      el.addEventListener(ev, () => {
        if (performance.now() < s.suppressUntil) return;
        s.lastActor = 'user';
        s.pausedByUs = false;
        emit('actor', { actor: 'user', action: ev });
      });
    }
  }

  // ------------------------------------------------------------ ramp

  /**
   * Chrome strypar timers till ~1 Hz i dolda flikar, och musikfliken är nästan
   * alltid dold. MessageChannel ligger i den vanliga task-kön och omfattas inte
   * av strypningen. Loopen begränsas av rampens längd och kan inte skena.
   */
  function ramp(durationMs, onTick, onDone) {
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
      if (elapsed - lastApplied >= 8) {
        lastApplied = elapsed;
        onTick(elapsed / durationMs);
      }
      chan.port2.postMessage(0);
    };
    chan.port2.postMessage(0);
    return () => { cancelled = true; chan.port1.onmessage = null; };
  }

  const ease = t => t * t * (3 - 2 * t);

  // -80 dB. Under den nivån hör ingen skillnad, och det ger exponentialkurvan
  // ett golv att arbeta mot i stället för att gå mot minus oändligheten.
  const MIN_GAIN = 0.0001;

  /**
   * Interpolerar i dB i stället för i amplitud.
   *
   * `element.volume` är amplitud, men örat hör ungefär logaritmiskt. En rak ramp
   * från 1,0 till 0,15 lägger nästan hela den upplevda förändringen i första
   * ögonblicket och kryper sedan sista biten — det låter både brådstörtat och
   * ojämnt. Exponentiell interpolation ger konstant dB-hastighet, vilket är vad
   * man uppfattar som en jämn fade.
   */
  function gainAt(from, to, t) {
    const a = Math.max(from, MIN_GAIN);
    const b = Math.max(to, MIN_GAIN);
    const v = a * Math.pow(b / a, t);
    // Är målet tystnad ska den bli äkta tystnad på slutet, inte -80 dB.
    return (t >= 1 && to <= MIN_GAIN) ? 0 : v;
  }

  // ------------------------------------------------------------ kommandon

  function duck(volume, fadeMs) {
    scanDom();
    const targets = live().filter(isPlaying);
    if (!targets.length) return { ok: true, affected: 0, reason: 'inget element spelar' };

    let affected = 0;
    for (const el of targets) {
      const s = stateOf(el);
      if (s.duckedByUs) continue;
      s.cancelRamp?.();
      s.volumeBeforeDuck = el.volume;
      s.duckedByUs = true;
      s.lastActor = 'extension';
      s.reasserts = 0;
      // Ny omgång, ny chans: en spelare kan ha bytt spår eller state sedan sist.
      s.duckingUnsupported = false;
      const from = el.volume;
      const to = Math.min(volume, from);
      s.cancelRamp = ramp(fadeMs, p => applyVolume(el, gainAt(from, to, ease(p)), s));
      affected++;
    }
    return { ok: true, affected };
  }

  /**
   * Live preview från reglaget i popupen.
   *
   * Skiljer sig från duck() på två sätt: den hoppar inte över redan dämpade
   * element — annars skulle bara första reglagerörelsen höras — och den rampar
   * inte, eftersom fingret på reglaget redan är rampen.
   */
  function preview(volume) {
    scanDom();
    const targets = live().filter(isPlaying);
    for (const el of targets) {
      const s = stateOf(el);
      if (s.volumeBeforeDuck === null) s.volumeBeforeDuck = el.volume;
      s.duckedByUs = true;
      s.lastActor = 'extension';
      s.cancelRamp?.();
      applyVolume(el, Math.min(volume, s.volumeBeforeDuck), s);
    }
    return { ok: true, affected: targets.length };
  }

  function restore(fadeMs, mode) {
    let affected = 0;
    for (const el of live()) {
      const s = stateOf(el);
      if (mode === 'respect-manual' && !s.duckedByUs) continue;
      const target = s.volumeBeforeDuck ?? 1;
      s.cancelRamp?.();
      s.lastActor = 'extension';
      const from = el.volume;
      s.cancelRamp = ramp(fadeMs, p => applyVolume(el, gainAt(from, target, ease(p)), s), () => {
        s.duckedByUs = false;
        s.volumeBeforeDuck = null;
      });
      affected++;
    }
    return { ok: true, affected };
  }

  function pauseAll() {
    let affected = 0;
    for (const el of live().filter(isPlaying)) {
      const s = stateOf(el);
      s.suppressUntil = performance.now() + SELF_ECHO_MS;
      s.pausedByUs = true;
      s.lastActor = 'extension';
      try { el.pause(); affected++; } catch { /* tyst */ }
    }
    return { ok: true, affected };
  }

  async function resumeAll(mode) {
    let affected = 0, blocked = 0;
    for (const el of live()) {
      const s = stateOf(el);
      if (mode === 'respect-manual' && !s.pausedByUs) continue;
      if (!el.paused) continue;
      s.suppressUntil = performance.now() + SELF_ECHO_MS;
      s.lastActor = 'extension';
      try { await el.play(); s.pausedByUs = false; affected++; }
      catch { blocked++; }   // autoplay-policyn kan neka utan användargest
    }
    if (blocked) emit('diagnostic', { reason: 'autoplay-blocked', count: blocked });
    return { ok: true, affected, blocked };
  }

  function status() {
    scanDom();
    const els = live();
    return {
      ok: true,
      origin: location.origin,
      hasMedia: els.length > 0,
      playing: els.some(isPlaying),
      elements: els.map(el => {
        const s = states.get(el);
        let inDom = false;
        try { inDom = el.isConnected; } catch { /* tyst */ }
        return {
          tag: el.tagName?.toLowerCase() ?? '?',
          playing: isPlaying(el),
          volume: Number((el.volume ?? 0).toFixed(3)),
          muted: !!el.muted,
          readyState: el.readyState,
          detached: !inDom,
          duckedByUs: !!s?.duckedByUs,
          lastActor: s?.lastActor ?? 'user',
        };
      }),
    };
  }

  // ------------------------------------------------------------ bro mot isolerad värld

  // CustomEvent-detail kan bli oåtkomlig över världsgränsen, så allt skickas som
  // JSON-strängar. Det är tråkigt men det är det som håller.
  function emit(type, payload) {
    try {
      document.dispatchEvent(new CustomEvent('flow:event', {
        detail: JSON.stringify({ type, ...payload }),
      }));
    } catch { /* tyst */ }
  }

  function respond(id, payload) {
    try {
      document.dispatchEvent(new CustomEvent('flow:res', {
        detail: JSON.stringify({ id, payload }),
      }));
    } catch { /* tyst */ }
  }

  document.addEventListener('flow:cmd', ev => {
    let msg;
    try { msg = JSON.parse(ev.detail); } catch { return; }

    try {
      switch (msg.cmd) {
        case 'status':  respond(msg.id, status()); break;
        case 'duck':    respond(msg.id, duck(msg.volume ?? 0.15, msg.fadeMs ?? 400)); break;
        case 'preview': respond(msg.id, preview(msg.volume ?? 0.15)); break;
        case 'restore': respond(msg.id, restore(msg.fadeMs ?? 400, msg.mode ?? 'respect-manual')); break;
        case 'pause':   respond(msg.id, pauseAll()); break;
        case 'resume':  resumeAll(msg.mode ?? 'respect-manual').then(r => respond(msg.id, r)); break;
        default:        respond(msg.id, { ok: false, error: 'okänt kommando' });
      }
    } catch (e) {
      respond(msg.id, { ok: false, error: String(e) });
    }
  });

  try { patchPrototype(); } catch { /* tyst */ }
  try { patchConstructors(); } catch { /* tyst */ }
  try { scanDom(); } catch { /* tyst */ }

  // Nya element som dyker upp i DOM:en senare.
  try {
    new MutationObserver(() => scanDom()).observe(document.documentElement, {
      childList: true, subtree: true,
    });
  } catch { /* tyst */ }
})();
