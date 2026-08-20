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

  // Gränsen mellan "spelaren rättar oss då och då" och "spelaren för krig".
  // Taket ovan finns för det senare: en spelare som skriver tillbaka i en tät
  // loop ger ett fladder användaren hör, och då ska vi lägga oss. En som gör det
  // med mellanrum kostar bara en omedelbar rättelse, och den ska vi orka göra hur
  // länge turen än varar. Bara täta återskrivningar räknas därför mot taket —
  // annars ger Flow upp mitt i ett svar som fortfarande läses.
  //
  // Tröskeln måste ligga UNDER den snabbaste uppmätta återskrivningen från en
  // spelare, annars räknas spelarens rättelser som krig och taket löser ut ändå.
  // Uppmätt på www.youtube.com: 1416 ms och 5812 ms. Den gör också det tunga
  // arbetet med att skilja spelare från människa när värdet inte räcker: ett
  // finger på reglaget ger events tiotals millisekunder isär och slår i taket
  // snabbt, vilket är precis vad vi vill — användaren ska vinna.
  const RAPID_REASSERT_MS = 1000;

  // Hur länge efter vår egen volymändring en återställning kan antas komma från
  // spelaren. Utan den här gränsen tolkas användarens egen justering som att
  // spelaren bråkar, och vi drar ner volymen igen mitt framför näsan på hen.
  //
  // Gäller bara den värdebaserade signaturen — en spelare som lägger tillbaka
  // exakt det värde vi sparade undan gör det omedelbart, och då räcker gränsen.
  //
  // Den håller INTE för spelare som lägger tillbaka sitt eget sparade värde.
  // Uppmätt på www.youtube.com 2026-08-03 kom återskrivningen efter 1416, 5812,
  // 7254 och 14161 ms — ingen gräns fångar den spridningen utan att samtidigt
  // sluka användarens egna justeringar. De providerna markeras i stället med
  // `reassertWhileDucked` i registret och känns igen på tempot, inte på tiden.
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
        lastRaiseValue: null,
        cancelRamp: null,
        lastSelfChangeAt: 0,
        reassertWhileDucked: false,
        // Andelen den senaste dämpningen räknades med. Sparad för att kunna räkna
        // baklänges när handen flyttar den dämpade nivån — se ombaseringen nedan.
        duckFactor: 0,
        // Rampen upp pågår. Skiljer "vi håller en dämpning" från "vi är på väg
        // bort", vilket ombaseringen måste kunna skilja på.
        restoring: false,
        // Äger en AI-tur dämpningen? Egen flagga, och inte en avläsning av
        // `duckedByUs`, eftersom previewen sätter den flaggan själv — se previewEnd.
        duckedByTurn: false,
        // Vad som gällde innan reglaget i popupen började dras. Null när ingen
        // dragning pågår. Utan den går "dämpad av en AI-tur" inte att skilja från
        // "dämpad av reglaget", och den skillnaden avgör vad släppet ska lämna kvar.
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
   * Ett element som en pågående dragning redan tagit. Samma villkor som `isPlaying`
   * utom volymen — den äger previewen just nu, och en volym vi själva satt får inte
   * avgöra om vi fortfarande får röra elementet. `previewPrev` sätts av första
   * previewen och nollas av släppet, så fönstret är exakt dragningens längd.
   */
  function heldByPreview(el) {
    const s = states.get(el);
    if (!s || s.previewPrev === null) return false;
    try {
      return !el.paused && !el.ended && !el.muted && el.readyState >= 2 && el.currentTime > 0;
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
      const sinceSelfChange = performance.now() - (s.lastSelfChangeAt ?? 0);

      // Två signaturer, för att spelare bråkar på två sätt.
      //
      // Den första är den som lägger tillbaka exakt det värde vi sparade undan.
      // Den känns igen på värdet, och tidsgränsen räcker som skydd.
      //
      // Den andra är den som lägger tillbaka SITT EGET sparade värde, vilket inte
      // är samma sak. Uppmätt på www.youtube.com 2026-08-03: dämpning från 0.96
      // till 0.15, varpå 0.32 skrivs — varken vårt dämpade värde eller det vi
      // dämpade från, utan spelarens eget minne. Fördröjningen mättes till 1416,
      // 5812, 7254 och 14161 ms, alltså ingen debounce utan en periodisk
      // avstämning. Därför finns här ingen tidsgräns: ett fönster hade behövt
      // gissa cykeltiden, och gissar man för kort släpper dämpningen ändå.
      //
      // Det som skyddar användaren är i stället tempot, via RAPID_REASSERT_MS
      // nedan. Ett finger på reglaget ger events tiotals millisekunder isär och
      // slår i taket direkt; spelarens rättelse kommer ensam. Gäller bara
      // providers som deklarerat beteendet i registret — för alla andra är
      // beteendet oförändrat.
      const restoresOurValue = s.duckedByUs
        && s.volumeBeforeDuck !== null
        && Math.abs(v - s.volumeBeforeDuck) < EPSILON;
      const raisesWhileDucked = s.duckedByUs
        && s.reassertWhileDucked
        && v > s.expected + EPSILON;
      const looksLikePlayer = restoresOurValue || raisesWhileDucked;
      // Bara den värdebaserade signaturen behöver tidsgränsen. Den andra bär sin
      // egen: den kräver att vi tror oss hålla en dämpning just nu.
      const playerRestore = raisesWhileDucked
        || (restoresOurValue && sinceSelfChange < PLAYER_FIGHT_WINDOW_MS);

      // Klättrar värdet mellan två höjningar är det en hand på reglaget. En spelare
      // skriver tillbaka samma värde varje gång — sitt eget minne — och landar
      // därför på samma tal om och om igen.
      //
      // Skillnaden måste göras här, för taket kan bara slås i av täta ändringar,
      // och en dragrörelse är tät. Utan den hamnar användarens egen höjning i
      // uppgivningsvägen, och sedan fallbacken finns betyder uppgivning att fliken
      // pausas: man drar upp volymen och får tystnad. Uppmätt 2026-08-03 innan den
      // här grenen fanns — tio steg på 30 ms räckte för att pausa musiken.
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

        // Handen vinner. Ingen uppgivning och ingen fallback — det var aldrig en
        // spelare vi förlorade mot.
        userClimbed = true;
        s.reasserts = 0;
        s.lastRaiseValue = null;
      }

      // Spelaren vi redan gett upp om skriver vidare. `duckedByUs` är släckt av
      // uppgivningen, så utan den här grenen faller varje sådan skrivning igenom
      // till användar-grenen nedanför och en envis spelare bokförs som en människa
      // vid reglaget — mätt 2026-08-03 tio gånger på 600 ms, ett meddelande var
      // 60:e ms som väcker service workern för något den ändå inte hanterar.
      // Volymen följer med utan att attribueras, så nästa dämpning läser rätt.
      //
      // Andra ledet är värdeagnostiskt av samma skäl som spärren ovan: en spelare
      // som lägger tillbaka sitt eget värde träffar aldrig volumeBeforeDuck, så
      // utan det hade tystandet inte gällt just den sortens spelare — och det är
      // den vi oftast ger upp om.
      if (s.duckingUnsupported
        && ((s.volumeBeforeDuck !== null && Math.abs(v - s.volumeBeforeDuck) < EPSILON)
          || (s.reassertWhileDucked && v > s.expected + EPSILON))) {
        s.expected = v;
        return;
      }

      // Rätt signatur, men efter fönstret. Vi behandlar det som användaren — att
      // börja bråka sekunder efter en dämpning vore att slåss med den som drar i
      // reglaget. Men vi säger ifrån: utan den här grenen försvinner exakt det
      // felet tyst, och diagnostikvyn visar ingenting alls medan dämpningen
      // släpper. Står tjänsten kvar här är svaret `reassertWhileDucked` på dess
      // registerpost — men mät först att det verkligen är spelaren som skriver.
      if (looksLikePlayer && !userClimbed) {
        emit('diagnostic', {
          reason: 'player-restored-volume-late',
          afterMs: Math.round(sinceSelfChange),
          windowMs: PLAYER_FIGHT_WINDOW_MS,
        });
      }

      // Handen mitt i en dämpning flyttar GRUNDEN, den avslutar inte dämpningen.
      //
      // Fram till 2026-08-14 nollade varje användarändring `volumeBeforeDuck`, och
      // därmed hela förhållandet mellan dämpat och odämpat. Följden var att den
      // enda gången man faktiskt vill röra volymen — musiken är för svag under en
      // AI-tur — kostade en att Flow släppte taget: nivån man drog till blev kvar
      // efter turen, nästa dämpning räknade sina 15 % på den redan dämpade nivån,
      // och musiken kröp nedåt för varje meddelande.
      //
      // Andelen är det som ska stå still. Drar man den dämpade musiken från 9 % till
      // 18 % med faktorn 0.15 säger man att grunden är 18/0.15 = 120 %, alltså full
      // volym — och att 15 % av den nya grunden är den nya dämpade nivån. Vi skriver
      // aldrig tillbaka något: nivån är hens, vi bokför bara vad den innebär.
      //
      // Faktorn används i stället för förhållandet mellan `v` och `expected`, som ser
      // likadant ut efter en färdig ramp men inte mitt i den. Griper handen in medan
      // dämpningen fortfarande fadar är `expected` ett mellanläge, och grunden hade
      // räknats mot ett tal som aldrig var ett dämpningsmål.
      //
      // Två fall faller igenom med flit. Faktorn 0 (reglaget i botten) betyder
      // tystnad, och tystnad bär inget förhållande att bevara. Och rampen upp är
      // inte en dämpning: där är turen över och Flow på väg bort, så handen ska
      // vinna rakt av.
      if (s.restoring) {
        // Utan avbrottet skriver rampen över handen resten av uppgången.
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

  /**
   * `volume` är en ANDEL av det som spelar, inte en nivå att sänka till.
   *
   * Var ett absolut golv fram till 2026-08-12, med `to = Math.min(volume, from)` för
   * att aldrig dämpa uppåt. Den formen faller sönder mot varje spelare som lägger en
   * perceptuell kurva mellan sitt eget reglage och `element.volume`. Uppmätt på
   * open.spotify.com: reglaget kring 40 % ger `element.volume` 0.086, alltså redan
   * under golvet på 0.15. `Math.min` valde då 0.086, elementet fick det värde det
   * redan hade, och `affected` räknades upp för en dämpning som inte fanns. Tyst
   * nollanrop — det svåraste felet att se, eftersom allt rapporterar lyckat.
   *
   * Som faktor bär formen sitt eget skydd: faktorn är aldrig över 1, så `Math.min`
   * behövs inte längre för att hålla löftet om att aldrig höja.
   */
  function duck(volume, fadeMs, reassertWhileDucked) {
    scanDom();
    const targets = live().filter(isPlaying);
    if (!targets.length) return { ok: true, affected: 0, reason: 'inget element spelar' };

    let affected = 0;
    for (const el of targets) {
      const s = stateOf(el);
      // Sätts även för element som redan är dämpade: det är en egenskap hos
      // tjänsten, och registret kan ha uppdaterats sedan förra dämpningen.
      s.reassertWhileDucked = reassertWhileDucked === true;
      if (s.duckedByUs) continue;
      s.cancelRamp?.();
      s.restoring = false;
      s.volumeBeforeDuck = el.volume;
      s.duckFactor = volume;
      s.duckedByUs = true;
      s.duckedByTurn = true;
      s.lastActor = 'extension';
      s.reasserts = 0;
      // Ny omgång, ny chans: en spelare kan ha bytt spår eller state sedan sist.
      s.duckingUnsupported = false;
      s.lastRaiseValue = null;
      const from = el.volume;
      const to = from * volume;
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
   *
   * Faktorn räknas mot `volumeBeforeDuck` och aldrig mot `el.volume`. Med en andel
   * i stället för ett golv hade den senare formen multiplicerat varje reglagesteg
   * med det föregående, och musiken hade sjunkit mot noll medan siffran stod still.
   */
  function preview(volume) {
    scanDom();

    // `isPlaying` duger inte ensamt som urval här, och skälet är att previewen är sin
    // egen motståndare: den kräver volym över noll, och previewen är det enda i Flow
    // som med flit kan sätta volymen till noll. Drar man reglaget hela vägen ner blir
    // elementet därmed osynligt för varje senare preview i SAMMA dragning — musiken
    // följer inte med tillbaka upp, hur långt man än drar, förrän man släpper.
    //
    // Uppmätt i riktig Chromium 2026-08-20: `preview(0)` ger `affected: 1`, och
    // `preview(0.5)` direkt därefter ger `affected: 0` med volymen kvar på 0.
    //
    // Ett element vi redan håller i en dragning räknas därför som spelande. Första
    // previewen i dragningen tar fortfarande bara det som faktiskt låter — det är där
    // urvalet ska göras — men sedan är det vårt tills släppet.
    const targets = live().filter(el => isPlaying(el) || heldByPreview(el));
    for (const el of targets) {
      const s = stateOf(el);

      // Första previewen i en dragning bokför läget innan. Popupen kan inte hålla
      // den sanningen åt oss: den läser en ögonblicksbild vid start, och den bilden
      // är antingen inte klar än eller beskriver ett element som hunnit ändra sig.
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
   * Reglaget släpptes. Previewen lämnar tillbaka det den lånade.
   *
   * Två utfall, och skillnaden är vem som ägde dämpningen innan dragningen började.
   *
   * Ägde en AI-tur den står musiken kvar på den nivå man just lyssnat sig fram till —
   * det är hela poängen med att kunna prova mitt i en tur — och bokföringen är redan
   * rätt: `volumeBeforeDuck` är turens, och `duckFactor` är den nya inställningen.
   * Turens egen restore tar musiken hela vägen tillbaka när den är klar.
   *
   * Ägde previewen dämpningen ska den bort helt, för då finns ingen tur som städar.
   *
   * Fram till 2026-08-15 avgjordes det här i popupen, utifrån en statusfråga ställd
   * när popupen öppnades. Två fel följde av det. Hann handen före svaret var flaggan
   * varken sann eller falsk och ingenting skickades. Och var musiken redan dämpad av
   * en preview som aldrig städats upp, såg varje ny popup en sann flagga och avstod
   * igen — ett läge som låste sig självt och som inte gick att ta sig ur genom att
   * ladda om tillägget, eftersom tillståndet bor här i fliken.
   *
   * ÄGARSKAPET LÄSES UR `duckedByTurn` OCH INTE UR `duckedByUs`, och skillnaden är
   * hela poängen: previewen sätter `duckedByUs` själv. Uppgången efter ett släpp
   * rampar i 800 ms och nollar flaggan först när rampen är klar, så en andra
   * dragning inom det fönstret såg en sann flagga, trodde att en tur ägde
   * dämpningen och lämnade musiken nere. Att prova flera nivåer i rad är precis vad
   * reglaget finns för, så det fönstret träffades varje gång någon faktiskt använde
   * det. En flagga som sätts av två avsändare kan inte svara på vem avsändaren var.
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
   * `mode` styr VEM vi tar tillbaka åt, aldrig VILKET värde vi tar tillbaka till.
   *
   * Skillnaden satt i ett `?? 1` här. `volumeBeforeDuck` är null för allt Flow inte
   * dämpat — en låt som startade efter dämpningen, eller ett element där användaren
   * själv tagit över reglaget — och i `resumeMode: "always"` betydde det att rampen
   * gick mot 1.0. Alltså full volym på musik som stod på 30 %, vid varje skickat
   * meddelande, för att inställningen hette "alltid".
   *
   * Att den heter så handlar om paus: hjälptexten i popupen säger "oavsett vem som
   * pausade senast", och `resumeAll` nedan är där lägena mest skiljer sig. Att höja
   * volymen till max var aldrig ett designat beteende, bara vad `?? 1` råkade göra
   * när minnet var tomt.
   *
   * Utan ett uppmätt utgångsvärde finns ingenting att gå tillbaka till, och då är
   * rätt handling att låta elementet vara. Löftet är att Flow aldrig höjer musik
   * över den nivå den själv sänkte den från — ett värde vi aldrig mätt kan per
   * definition inte uppfylla det.
   *
   * FÖLJDEN ÄR ATT LÄGENA SAMMANFALLER I DÄMPNINGSLÄGE. Det såg först ut att finnas
   * ett undantag — uppgivningen släcker `duckedByUs` men behåller `volumeBeforeDuck`,
   * så "alltid" skulle kunna ta tillbaka en spelare som vann volymstriden. Mätt i
   * `tools/verify-restore-target.mjs`: nej. Ger tappen upp står volymen redan på
   * `volumeBeforeDuck`, eftersom det var spelarens egna återskrivningar av just det
   * värdet som fällde den — och rör spelaren volymen därefter faller händelsen till
   * användar-grenen, som nollar minnet. Skillnaden mellan lägena lever alltså i
   * `resumeAll` nedan, och bara där.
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
          // De två som avgör vad ett släpp gör. `duckedByUs` räcker inte att läsa av:
          // både turen och previewen sätter den, och det var precis den tvetydigheten
          // som lämnade musiken nere. Att fälten finns i svaret är dessutom enda
          // sättet att se om fliken kör den nya tappen — content scripts återinjiceras
          // inte, så ett gammalt script lever kvar tills sidan laddas om.
          duckedByTurn: !!s?.duckedByTurn,
          previewPending: s?.previewPrev != null,
          lastActor: s?.lastActor ?? 'user',
          // Grunden dämpningen räknas mot. Utan den går en ombasering inte att läsa
          // av: `volume` ensam säger inte om 18 % är en dämpning eller en grund.
          volumeBeforeDuck: s?.volumeBeforeDuck === null || s?.volumeBeforeDuck === undefined
            ? null
            : Number(s.volumeBeforeDuck.toFixed(3)),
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
        case 'duck':    respond(msg.id, duck(msg.volume ?? 0.15, msg.fadeMs ?? 400, msg.reassertWhileDucked)); break;
        case 'preview': respond(msg.id, preview(msg.volume ?? 0.15)); break;
        case 'preview-end': respond(msg.id, previewEnd(msg.fadeMs ?? 400)); break;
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
