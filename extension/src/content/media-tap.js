/**
 * Viblyy — media-tap (runs in MAIN world, i.e. the page's own JS world)
 *
 * Why this file exists: Spotify Web keeps its audio element entirely outside the
 * DOM. An element made with `new Audio()` and played directly is just a
 * JavaScript object — `document.querySelectorAll('audio,video')` never finds it.
 * Measured on open.spotify.com 2026-07-30: zero elements in the DOM while playing.
 *
 * A content script in an isolated world cannot solve this. That world has its own
 * copies of the DOM prototypes, so it sees neither the page's objects nor catches
 * its calls. Hence this file owns everything: the registry, the volume, the ramp
 * and the attribution. music-agent.js is only a messenger towards chrome.runtime.
 *
 * Rule 4 applies extra hard here — we run in the page's world and must never break
 * in a way that takes the page down with us.
 */
(() => {
  'use strict';
  if (window.__viblyMediaTap) return;
  window.__viblyMediaTap = true;

  const SELF_ECHO_MS = 500;
  const EPSILON = 0.005;
  const MAX_REASSERTS = 3;

  // The line between "the player corrects us now and then" and "the player is at war".
  // The cap above exists for the latter: a player writing back in a tight loop
  // produces a flutter the user hears, and then we should back off. One that does it
  // with gaps costs only an immediate correction, and that we should manage for as
  // long as the turn lasts. Only rapid rewrites therefore count towards the cap —
  // otherwise Viblyy gives up in the middle of an answer still being read.
  //
  // The threshold must sit BELOW the fastest measured rewrite from a player,
  // otherwise the player's corrections count as war and the cap trips anyway.
  // Measured on www.youtube.com: 1416 ms and 5812 ms. It also does the heavy work
  // of telling player from human when the value isn't enough: a finger on the
  // slider produces events tens of milliseconds apart and hits the cap fast, which
  // is exactly what we want — the user should win.
  const RAPID_REASSERT_MS = 1000;

  // How long after our own volume change a restore can be assumed to come from the
  // player. Without this limit the user's own adjustment is read as the player
  // fighting, and we pull the volume down again right in front of them.
  //
  // Applies only to the value-based signature — a player that puts back exactly the
  // value we stored does so immediately, and then the limit is enough.
  //
  // It does NOT hold for players that put back their own saved value. Measured on
  // www.youtube.com 2026-08-03 the rewrite came after 1416, 5812, 7254 and 14161 ms
  // — no limit catches that spread without also swallowing the user's own
  // adjustments. Those providers are marked with `reassertWhileDucked` in the
  // registry instead, and are recognised by tempo rather than by time.
  const PLAYER_FIGHT_WINDOW_MS = 1500;

  /**
   * Every media element we know about, whether or not it sits in the DOM.
   *
   * WeakRef, not direct references: pages like YouTube create and drop elements on
   * elements on every navigation, and a Set of strong references would have kept
   * them from being cleaned up for as long as the tab lives.
   */
  const registry = new Set();
  const known = new WeakSet();
  const states = new WeakMap();

  // ------------------------------------------------------------ registration

  function register(el) {
    if (!(el instanceof HTMLMediaElement) || known.has(el)) return el;
    known.add(el);
    registry.add(new WeakRef(el));
    attachListeners(el);
    return el;
  }

  /**
   * Prototype patching. The page calls these on its own elements, and it is the only
   * way to get hold of an element that never reaches the DOM. Every wrapper passes
   * the original call through unchanged — we observe, we do not change behaviour.
   */
  function patchPrototype() {
    const proto = HTMLMediaElement.prototype;

    for (const method of ['play', 'pause', 'load']) {
      const original = proto[method];
      if (typeof original !== 'function') continue;
      proto[method] = function (...args) {
        try { register(this); } catch { /* never disturb the page */ }
        return original.apply(this, args);
      };
    }

    // The volume setter catches elements that were already playing when we were
    // injected — we don't have to wait for the next play().
    const descriptor = Object.getOwnPropertyDescriptor(proto, 'volume');
    if (descriptor?.set) {
      Object.defineProperty(proto, 'volume', {
        ...descriptor,
        set(value) {
          try { register(this); } catch { /* silent */ }
          return descriptor.set.call(this, value);
        },
      });
    }
  }

  function patchConstructors() {
    const OriginalAudio = window.Audio;
    if (typeof OriginalAudio === 'function') {
      function ViblyAudio(...args) {
        const el = new OriginalAudio(...args);
        try { register(el); } catch { /* silent */ }
        return el;
      }
      ViblyAudio.prototype = OriginalAudio.prototype;
      window.Audio = ViblyAudio;
    }

    const originalCreate = Document.prototype.createElement;
    Document.prototype.createElement = function (tag, ...rest) {
      const el = originalCreate.call(this, tag, ...rest);
      try {
        if (typeof tag === 'string' && /^(audio|video)$/i.test(tag)) register(el);
      } catch { /* silent */ }
      return el;
    };
  }

  /** DOM scan including open shadow roots — for players that do it properly. */
  function scanDom(root = document, depth = 0) {
    if (depth > 8) return;
    let nodes;
    try { nodes = root.querySelectorAll('audio,video,*'); } catch { return; }
    for (const el of nodes) {
      if (el instanceof HTMLMediaElement) register(el);
      else if (el.shadowRoot) scanDom(el.shadowRoot, depth + 1);
    }
  }

  // ------------------------------------------------------------ state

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
        lastRaiseValue: null,
        cancelRamp: null,
        lastSelfChangeAt: 0,
        reassertWhileDucked: false,
        // The factor the last duck was computed with. Saved so we can work backwards
        // when the hand moves the ducked level — see the rebase below.
        duckFactor: 0,
        // The ramp up is running. Distinguishes "we are holding a duck" from "we are on
        // our way out", which the rebase has to be able to tell apart.
        restoring: false,
        // Does an AI turn own the duck? Its own flag, and not a reading of
        // `duckedByUs`, because the preview sets that flag itself — see previewEnd.
        duckedByTurn: false,
        // What applied before the popup slider started being dragged. Null when no drag
        // is running. Without it, "ducked by an AI turn" cannot be told from "ducked by
        // the slider", and that difference decides what the release should leave behind.
        previewPrev: null,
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

  /**
   * An element a running drag has already claimed. Same conditions as `isPlaying`
   * except the volume — the preview owns that right now, and a volume we set
   * ourselves must not decide whether we may still touch the element. `previewPrev`
   * is set by the first preview and cleared by the release, so the window is exactly
   * the length of the drag.
   */
  function heldByPreview(el) {
    const s = states.get(el);
    if (!s || s.previewPrev === null) return false;
    try {
      return !el.paused && !el.ended && !el.muted && el.readyState >= 2 && el.currentTime > 0;
    } catch { return false; }
  }

  /** Live elements, and at the same time a cleanup of references we've collected. */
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
    try { el.volume = clamped; } catch { /* silent */ }
  }

  // ------------------------------------------------------------ attribution

  function attachListeners(el) {
    const s = stateOf(el);

    el.addEventListener('volumechange', () => {
      const v = el.volume;
      if (performance.now() < s.suppressUntil && Math.abs(v - s.expected) < EPSILON) return;

      // The time limit is decisive. Without it the user's own adjustment reads as the
      // player putting the original volume back, and we pull the volume down again —
      // exactly as they are trying to raise it.
      const sinceSelfChange = performance.now() - (s.lastSelfChangeAt ?? 0);

      // Two signatures, because players fight in two ways.
      //
      // The first is the one that puts back exactly the value we stored away. It is
      // recognised by the value, and the time limit is protection enough.
      //
      // The second puts back ITS OWN saved value, which is not the same thing.
      // Measured on www.youtube.com 2026-08-03: duck from 0.96 to 0.15, whereupon 0.32
      // is written — neither our ducked value nor the one we ducked from, but the
      // player's own memory. The delay measured 1416, 5812, 7254 and 14161 ms, so not
      // a debounce but a periodic reconciliation. Hence no time limit here: a window
      // would have had to guess the cycle, and guessing too short releases the duck
      // anyway.
      //
      // What protects the user is the tempo instead, via RAPID_REASSERT_MS below. A
      // finger on the slider produces events tens of milliseconds apart and hits the
      // cap immediately; the player's correction arrives alone. Applies only to
      // providers that declared the behaviour in the registry — for everyone else
      // the behaviour is unchanged.
      const restoresOurValue = s.duckedByUs
        && s.volumeBeforeDuck !== null
        && Math.abs(v - s.volumeBeforeDuck) < EPSILON;
      const raisesWhileDucked = s.duckedByUs
        && s.reassertWhileDucked
        && v > s.expected + EPSILON;
      const looksLikePlayer = restoresOurValue || raisesWhileDucked;
      // Only the value-based signature needs the time limit. The other carries its own:
      // it requires that we believe we are holding a duck right now.
      const playerRestore = raisesWhileDucked
        || (restoresOurValue && sinceSelfChange < PLAYER_FIGHT_WINDOW_MS);

      // If the value climbs between two raises it is a hand on the slider. A player
      // writes back the same value every time — its own memory — and therefore lands
      // on the same number over and over.
      //
      // The distinction has to be made here, because the cap can only be hit by rapid
      // changes, and a drag is rapid. Without it the user's own raise ends up in the
      // give-up path, and since the fallback exists, giving up means the tab is
      // paused: you drag the volume up and get silence. Measured 2026-08-03 before
      // this branch existed — ten steps over 30 ms was enough to pause the music.
      let userClimbed = false;
      if (playerRestore) {
        const climbing = s.lastRaiseValue !== null
          && Math.abs(v - s.lastRaiseValue) > EPSILON;
        s.lastRaiseValue = v;

        if (!climbing) {
          if (sinceSelfChange < RAPID_REASSERT_MS) s.reasserts++;

          if (s.reasserts <= MAX_REASSERTS) {
            applyVolume(el, s.expected, s);
            emit('diagnostic', { reason: 'player-restored-volume', attempts: s.reasserts });
            return;
          }
          s.duckedByUs = false;
          s.duckedByTurn = false;
          s.duckingUnsupported = true;
          emit('diagnostic', { reason: 'ducking-unsupported' });
          return;
        }

        // The hand wins. No giving up and no fallback — it was never a
        // player we lost to.
        userClimbed = true;
        s.reasserts = 0;
        s.lastRaiseValue = null;
      }

      // The player we already gave up on keeps writing. `duckedByUs` is cleared by the
      // give-up, so without this branch every such write falls through to the user
      // branch below and a stubborn player is recorded as a human at the slider —
      // measured 2026-08-03 ten times over 600 ms, a message every 60 ms waking the
      // service worker for something it doesn't handle anyway. The volume follows
      // along without being attributed, so the next duck reads correctly.
      //
      // The second clause is value-agnostic for the same reason as the guard above: a
      // player that puts back its own value never hits volumeBeforeDuck, so without
      // it the silencing wouldn't have applied to that kind of player — and that is
      // the kind we most often give up on.
      if (s.duckingUnsupported
        && ((s.volumeBeforeDuck !== null && Math.abs(v - s.volumeBeforeDuck) < EPSILON)
          || (s.reassertWhileDucked && v > s.expected + EPSILON))) {
        s.expected = v;
        return;
      }

      // Right signature, but after the window. We treat it as the user — starting to
      // fight seconds after a duck would be fighting whoever is dragging the slider.
      // But we say so: without this branch exactly that failure disappears silently,
      // and the diagnostics view shows nothing at all while the duck slips. If the
      // service keeps showing up here the answer is `reassertWhileDucked` on its
      // registry entry — but measure first that it really is the player writing.
      if (looksLikePlayer && !userClimbed) {
        emit('diagnostic', {
          reason: 'player-restored-volume-late',
          afterMs: Math.round(sinceSelfChange),
          windowMs: PLAYER_FIGHT_WINDOW_MS,
        });
      }

      // The hand mid-duck moves the BASELINE, it does not end the duck.
      //
      // Until 2026-08-14 every user change cleared `volumeBeforeDuck`, and with it the
      // whole relationship between ducked and unducked. The consequence was that the
      // one time you actually want to touch the volume — the music is too quiet
      // during an AI turn — cost you Viblyy letting go: the level you dragged to stayed
      // after the turn, the next duck computed its 15 % on the already ducked level,
      // and the music crept downwards with every message.
      //
      // The ratio is what should stay still. Dragging ducked music from 9 % to 18 % with
      // a factor of 0.15 says the baseline is 18/0.15 = 120 %, i.e. full volume — and
      // that 15 % of the new baseline is the new ducked level. We never write anything
      // back: the level is theirs, we only record what it implies.
      //
      // The factor is used instead of the ratio between `v` and `expected`, which looks
      // the same after a finished ramp but not in the middle of one. If the hand steps
      // in while the duck is still fading, `expected` is an intermediate value, and the
      // baseline would have been computed against a number that was never a duck target.
      //
      // Two cases fall through on purpose. A factor of 0 (slider at the bottom) means
      // silence, and silence carries no ratio worth preserving. And the ramp up is not
      // a duck: there the turn is over and Viblyy on its way out, so the hand should
      // win outright.
      if (s.restoring) {
        // Without the cancel, the ramp overwrites the hand for the rest of the way up.
        s.cancelRamp?.();
        s.restoring = false;
      } else if (s.duckedByUs && s.duckFactor > 0) {
        const before = s.volumeBeforeDuck;
        s.cancelRamp?.();
        s.volumeBeforeDuck = Math.min(1, v / s.duckFactor);
        s.expected = v;
        s.lastActor = 'user';
        emit('actor', {
          actor: 'user',
          action: 'volume',
          rebasedFrom: Number(before?.toFixed(3) ?? 0),
          rebasedTo: Number(s.volumeBeforeDuck.toFixed(3)),
        });
        return;
      }

      s.lastActor = 'user';
      s.duckedByUs = false;
      s.duckedByTurn = false;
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
   * Chrome throttles timers to ~1 Hz in hidden tabs, and the music tab is almost
   * always hidden. MessageChannel sits in the ordinary task queue and is not
   * covered by the throttling. The loop is bounded by the ramp length and cannot run away.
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

  // -80 dB. Below that level nobody hears a difference, and it gives the exponential
  // curve a floor to work against instead of heading for minus infinity.
  const MIN_GAIN = 0.0001;

  /**
   * Interpolates in dB rather than in amplitude.
   *
   * `element.volume` is amplitude, but the ear hears roughly logarithmically. A linear
   * ramp from 1.0 to 0.15 puts nearly all of the perceived change in the first
   * instant and then creeps through the last stretch — it sounds both abrupt and
   * uneven. Exponential interpolation gives a constant dB rate, which is what people
   * perceive as a smooth fade.
   */
  function gainAt(from, to, t) {
    const a = Math.max(from, MIN_GAIN);
    const b = Math.max(to, MIN_GAIN);
    const v = a * Math.pow(b / a, t);
    // If the target is silence it should become real silence at the end, not -80 dB.
    return (t >= 1 && to <= MIN_GAIN) ? 0 : v;
  }

  // ------------------------------------------------------------ commands

  /**
   * `volume` is a PROPORTION of what is playing, not a level to lower to.
   *
   * It was an absolute floor until 2026-08-12, with `to = Math.min(volume, from)` so it
   * would never duck upwards. That shape falls apart against every player that puts a
   * perceptual curve between its own slider and `element.volume`. Measured on
   * open.spotify.com: the slider around 40 % gives `element.volume` 0.086, i.e. already
   * below the floor of 0.15. `Math.min` then chose 0.086, the element got the value it
   * already had, and `affected` was incremented for a duck that never happened. A silent
   * no-op — the hardest failure to see, because everything reports success.
   *
   * As a factor the shape carries its own protection: the factor is never above 1, so
   * `Math.min` is no longer needed to keep the promise of never raising.
   */
  function duck(volume, fadeMs, reassertWhileDucked) {
    scanDom();
    const targets = live().filter(isPlaying);
    if (!targets.length) return { ok: true, affected: 0, reason: 'no element is playing' };

    let affected = 0;
    for (const el of targets) {
      const s = stateOf(el);
      // Set even for elements that are already ducked: it is a property of the service,
      // and the registry may have been updated since the last duck.
      s.reassertWhileDucked = reassertWhileDucked === true;

      /*
        A HELD duck is not ducked again — that is what this guard is for, and the reason
        is `volumeBeforeDuck` below: re-reading `el.volume` at an already ducked level
        would take 15 % of the baseline as the new baseline, and the music would creep
        downwards a step on every turn.

        A duck that lands inside a RESTORE is the opposite case, and the flag could not
        tell them apart. `restore` clears `duckedByUs` in its ramp's onDone, 800 ms after
        it starts, so for the whole of that fade the element still reads as ducked while
        the volume is on its way up. Under on-response-start the send restores and the
        answer ducks, and on chatgpt the answer arrives 430, 654, 730 and 1183 ms after
        the send — measured 2026-08-28. Three of those four land inside the fade, and
        every one of them returned `affected: 0`. Reported as "it doesn't always duck
        when it starts writing", which is exactly what one in four looks like.

        `restoring` is the flag that does tell them apart. It is set for the length of
        the ramp up and cleared when it finishes.
      */
      if (s.duckedByUs && !s.restoring) continue;
      s.cancelRamp?.();

      /*
        And the baseline comes from the restore, not from the element. Mid-ramp
        `el.volume` is a partial value — 0.127 of a 0.30 baseline at 430 ms — and taking
        it as the new normal is the same downward creep the guard above exists to
        prevent, arriving by the other door. `volumeBeforeDuck` still holds what the
        restore was heading for, because cancelling a ramp suppresses its onDone.
      */
      const base = s.restoring && s.volumeBeforeDuck !== null ? s.volumeBeforeDuck : el.volume;
      s.restoring = false;
      s.volumeBeforeDuck = base;
      s.duckFactor = volume;
      s.duckedByUs = true;
      s.duckedByTurn = true;
      s.lastActor = 'extension';
      s.reasserts = 0;
      // New round, new chance: a player may have changed track or state since last time.
      s.duckingUnsupported = false;
      s.lastRaiseValue = null;
      // `from` is where the volume actually is, so the ramp does not jump; `to` is
      // computed off the baseline, so an interrupted restore ducks to the same level a
      // clean one would.
      const from = el.volume;
      const to = base * volume;
      s.cancelRamp = ramp(fadeMs, p => applyVolume(el, gainAt(from, to, ease(p)), s));
      affected++;
    }
    return { ok: true, affected };
  }

  /**
   * Live preview from the slider in the popup.
   *
   * Differs from duck() in two ways: it does not skip elements that are already ducked
   * — otherwise only the first slider movement would be audible — and it does not
   * ramp, because the finger on the slider is already the ramp.
   *
   * The factor is computed against `volumeBeforeDuck` and never against `el.volume`.
   * With a proportion instead of a floor, the latter shape would have multiplied every
   * slider step by the previous one, and the music would have sunk towards zero while
   * the number stood still.
   */
  function preview(volume) {
    scanDom();

    // `isPlaying` is not enough as a selection here, and the reason is that the preview
    // is its own opponent: it requires volume above zero, and the preview is the only
    // thing in Viblyy that can deliberately set the volume to zero. Drag the slider all
    // the way down and the element becomes invisible to every later preview in the SAME
    // drag — the music doesn't come back up however far you drag, until you release.
    //
    // Measured in real Chromium 2026-08-20: `preview(0)` gives `affected: 1`, and
    // `preview(0.5)` straight after gives `affected: 0` with the volume still at 0.
    //
    // An element we already hold in a drag therefore counts as playing. The first
    // preview in the drag still takes only what is actually audible — that is where the
    // selection belongs — but after that it is ours until the release.
    const targets = live().filter(el => isPlaying(el) || heldByPreview(el));
    for (const el of targets) {
      const s = stateOf(el);

      // The first preview in a drag records the state before. The popup cannot hold that
      // truth for us: it reads a snapshot at startup, and that picture is either not
      // ready yet or describes an element that has since changed.
      s.previewPrev ??= {
        duckedByTurn: s.duckedByTurn,
        volumeBeforeDuck: s.volumeBeforeDuck,
        duckFactor: s.duckFactor,
      };

      if (s.volumeBeforeDuck === null) s.volumeBeforeDuck = el.volume;
      s.duckFactor = volume;
      s.duckedByUs = true;
      s.lastActor = 'extension';
      s.cancelRamp?.();
      s.restoring = false;
      applyVolume(el, s.volumeBeforeDuck * volume, s);
    }
    return { ok: true, affected: targets.length };
  }

  /**
   * The slider was released. The preview hands back what it borrowed.
   *
   * Two outcomes, and the difference is who owned the duck before the drag began.
   *
   * If an AI turn owned it, the music stays at the level you just listened your way to —
   * that is the whole point of being able to try mid-turn — and the bookkeeping is
   * already right: `volumeBeforeDuck` is the turn's, and `duckFactor` is the new
   * setting. The turn's own restore takes the music all the way back when it finishes.
   *
   * If the preview owned the duck it must go entirely, because then no turn will clean up.
   *
   * Until 2026-08-15 this was decided in the popup, from a status query made when the
   * popup opened. Two failures followed. If the hand beat the answer, the flag was
   * neither true nor false and nothing was sent. And if the music was already ducked
   * by a preview that had never been cleaned up, every new popup saw a true flag and
   * abstained again — a state that locked itself and could not be escaped by reloading
   * the extension, because the state lives here in the tab.
   *
   * OWNERSHIP IS READ FROM `duckedByTurn` AND NOT FROM `duckedByUs`, and the difference
   * is the whole point: the preview sets `duckedByUs` itself. The ramp up after a
   * release runs for 800 ms and only clears the flag once the ramp is done, so a
   * second drag within that window saw a true flag, believed a turn owned the duck
   * and left the music down. Trying several levels in a row is exactly what the
   * slider is for, so that window was hit every time anyone actually used it. A flag
   * set by two senders cannot answer who the sender was.
   */
  function previewEnd(fadeMs) {
    let affected = 0;
    for (const el of live()) {
      const s = stateOf(el);
      if (s.previewPrev === null) continue;

      const ownedByTurn = s.previewPrev.duckedByTurn;
      s.previewPrev = null;
      if (ownedByTurn) continue;

      if (s.volumeBeforeDuck === null) continue;
      const target = s.volumeBeforeDuck;
      s.cancelRamp?.();
      s.lastActor = 'extension';
      s.restoring = true;
      const from = el.volume;
      s.cancelRamp = ramp(fadeMs, p => applyVolume(el, gainAt(from, target, ease(p)), s), () => {
        s.duckedByUs = false;
        s.duckedByTurn = false;
        s.volumeBeforeDuck = null;
        s.restoring = false;
      });
      affected++;
    }
    return { ok: true, affected };
  }

  /**
   * `mode` controls WHO we restore for, never WHICH value we restore to.
   *
   * The difference sat in a `?? 1` here. `volumeBeforeDuck` is null for everything Viblyy
   * didn't duck — a track that started after the duck, or an element where the user
   * took over the slider — and in `resumeMode: "always"` that meant the ramp went
   * towards 1.0. Full volume on music sitting at 30 %, on every sent message, because
   * the setting was called "always".
   *
   * Its name is about pausing: the help text in the popup says "whoever paused last",
   * and `resumeAll` below is where the modes differ most. Raising the volume to maximum
   * was never designed behaviour, only what `?? 1` happened to do when the memory was
   * empty.
   *
   * Without a measured starting value there is nothing to go back to, and then the right
   * action is to leave the element alone. The promise is that Viblyy never raises music
   * above the level it lowered it from — a value we never measured cannot, by
   * definition, fulfil that.
   * definition, fulfil that.
   *
   * THE CONSEQUENCE IS THAT THE MODES COINCIDE IN DUCK MODE. At first it looked like
   * there was an exception — giving up clears `duckedByUs` but keeps
   * `volumeBeforeDuck`, so "always" could take back a player that won the volume
   * fight. Measured in `tools/verify-restore-target.mjs`: no. When the tap gives up
   * the volume already sits at `volumeBeforeDuck`, because it was the player's own
   * rewrites of exactly that value that felled it — and if the player touches the
   * volume afterwards the event falls to the user branch, which clears the memory. The
   * difference between the modes therefore lives in `resumeAll` below, and only there.
   */
  function restore(fadeMs, mode) {
    let affected = 0;
    for (const el of live()) {
      const s = stateOf(el);
      if (mode === 'respect-manual' && !s.duckedByUs) continue;
      if (s.volumeBeforeDuck === null) continue;
      const target = s.volumeBeforeDuck;
      s.cancelRamp?.();
      s.lastActor = 'extension';
      s.restoring = true;
      const from = el.volume;
      s.cancelRamp = ramp(fadeMs, p => applyVolume(el, gainAt(from, target, ease(p)), s), () => {
        s.duckedByUs = false;
        s.duckedByTurn = false;
        s.volumeBeforeDuck = null;
        s.restoring = false;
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
      try { el.pause(); affected++; } catch { /* silent */ }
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
      catch { blocked++; }   // the autoplay policy can refuse without a user gesture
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
        try { inDom = el.isConnected; } catch { /* silent */ }
        return {
          tag: el.tagName?.toLowerCase() ?? '?',
          playing: isPlaying(el),
          volume: Number((el.volume ?? 0).toFixed(3)),
          muted: !!el.muted,
          readyState: el.readyState,
          detached: !inDom,
          duckedByUs: !!s?.duckedByUs,
          // The two that decide what a release does. `duckedByUs` is not enough to read:
          // both the turn and the preview set it, and that ambiguity was exactly what
          // left the music down. Having the fields in the answer is also the only way to
          // see whether the tab is running the new tap — content scripts are not
          // re-injected, so an old script lives on until the page is reloaded.
          duckedByTurn: !!s?.duckedByTurn,
          previewPending: s?.previewPrev != null,
          lastActor: s?.lastActor ?? 'user',
          // The baseline the duck is computed against. Without it a rebase cannot be read:
          // `volume` alone doesn't say whether 18 % is a duck or a baseline.
          volumeBeforeDuck: s?.volumeBeforeDuck === null || s?.volumeBeforeDuck === undefined
            ? null
            : Number(s.volumeBeforeDuck.toFixed(3)),
        };
      }),
    };
  }

  // ------------------------------------------------------------ bridge to the isolated world

  // CustomEvent detail can become unreachable across the world boundary, so everything
  // is sent as JSON strings. It is dull, but it is what holds.
  function emit(type, payload) {
    try {
      document.dispatchEvent(new CustomEvent('vibly:event', {
        detail: JSON.stringify({ type, ...payload }),
      }));
    } catch { /* silent */ }
  }

  function respond(id, payload) {
    try {
      document.dispatchEvent(new CustomEvent('vibly:res', {
        detail: JSON.stringify({ id, payload }),
      }));
    } catch { /* silent */ }
  }

  document.addEventListener('vibly:cmd', ev => {
    let msg;
    try { msg = JSON.parse(ev.detail); } catch { return; }

    try {
      switch (msg.cmd) {
        case 'status':  respond(msg.id, status()); break;
        case 'duck':    respond(msg.id, duck(msg.volume ?? 0.15, msg.fadeMs ?? 400, msg.reassertWhileDucked)); break;
        case 'preview': respond(msg.id, preview(msg.volume ?? 0.15)); break;
        case 'preview-end': respond(msg.id, previewEnd(msg.fadeMs ?? 400)); break;
        case 'restore': respond(msg.id, restore(msg.fadeMs ?? 400, msg.mode ?? 'respect-manual')); break;
        case 'pause':   respond(msg.id, pauseAll()); break;
        case 'resume':  resumeAll(msg.mode ?? 'respect-manual').then(r => respond(msg.id, r)); break;
        default:        respond(msg.id, { ok: false, error: 'unknown command' });
      }
    } catch (e) {
      respond(msg.id, { ok: false, error: String(e) });
    }
  });

  try { patchPrototype(); } catch { /* silent */ }
  try { patchConstructors(); } catch { /* silent */ }
  try { scanDom(); } catch { /* silent */ }

  // New elements that show up in the DOM later.
  try {
    new MutationObserver(() => scanDom()).observe(document.documentElement, {
      childList: true, subtree: true,
    });
  } catch { /* silent */ }
})();
