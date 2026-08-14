/**
 * Flow — AI-sensor (isolerad värld)
 *
 * Fångar ögonblicket då användaren skickar ett meddelande, så musiken kan komma
 * tillbaka direkt i stället för att vänta på att nätverksrequesten går ut.
 *
 * Varför det behövs: uppmätt tid från Enter till completion-request på claude.ai
 * var 71, 80 och 71 ms i tre fall — men 4081 ms i det fjärde. Väntar vi på
 * requesten sitter man med dämpad musik i fyra sekunder efter att ha tryckt Enter.
 *
 * Signalen är avsiktligt godtrogen. Ett Enter som inte ledde till något skick
 * återkallas av service workern efter tio sekunder. Att ha musiken igång några
 * sekunder för tidigt är ett mycket mildare fel än att sakna den när man börjat
 * skriva igen.
 */
(() => {
  'use strict';
  if (window.__flowAiSensor) return;
  window.__flowAiSensor = true;

  // Två skick inom det här fönstret räknas som ett. Skyddar mot att både
  // knappklick och Enter fyrar för samma meddelande.
  const DEDUPE_MS = 700;

  // Stopp-knappen byts ut i DOM:en, inte bara döljs, så den kan hinna försvinna
  // och komma tillbaka inom ett par bildrutor. Vi väntar tills läget står stilla
  // innan vi säger något. Uppmätt i Claude Code låg den kvar genom hela turen
  // inklusive verktygsanrop, så fönstret behöver inte vara långt.
  const STOP_SETTLE_MS = 800;

  let lastSentAt = 0;
  let config = null;
  let stopObserver = null;
  let stopTimer = null;

  /**
   * Providerns id, eller null om fliken inte är någon känd AI-tjänst.
   *
   * Egen variabel och inte `config !== null`, trots att varje post i registret har
   * ett `dom`-block i dag. De två frågorna är olika — "vilken tjänst är det här?"
   * och "vilka selektorer gäller?" — och en provider som en dag saknar `dom` ska
   * göra fallbacken nedan trubbigare, inte tysta sensorn helt.
   */
  let providerId = null;

  /**
   * Tystnad är fel svar här.
   *
   * Laddas tillägget om medan sidan är öppen lever content scriptet kvar men
   * tappar sin kanal till workern, och sendMessage kastar "Extension context
   * invalidated". Med ett tyst catch fortsätter sensorn logga som vanligt i
   * sidans konsol medan ingenting når fram — den ser frisk ut och är döv. Det
   * kostade en felsökningsrunda 2026-07-31.
   */
  function post(message) {
    try {
      chrome.runtime.sendMessage({ ...message, origin: location.origin });
    } catch (e) {
      console.warn('[Flow/sensor] nådde inte tillägget:', e?.message ?? e,
        '— ladda om sidan om tillägget nyss uppdaterades.');
    }
  }

  function report(reason) {
    const now = Date.now();
    if (now - lastSentAt < DEDUPE_MS) {
      console.log('[Flow/sensor] skick ignorerat (dubblett):', reason);
      return;
    }
    lastSentAt = now;
    console.log('[Flow/sensor] skickat:', reason);
    post({ channel: 'flow/ai-sent', reason });
  }

  /**
   * Är den här fliken över huvud taget en AI-tjänst?
   *
   * Sensorn registreras på VARJE origin Flow har host permission till — alltså
   * även open.spotify.com, www.youtube.com och allt användaren själv släppt in.
   * Kommentaren längst ned lovade att den "förblir passiv" på en okänd sajt; det
   * stämde inte, och skillnaden hördes. Enter i ett anteckningsfält räknades som
   * ett skick, och tio sekunder senare dämpade ångerknappen i `noteUserSent`
   * musik som ingen AI-tur hade rört. Ett klick på en knapp märkt "Avbryt" — de
   * finns i var och varannan dialog — dämpade direkt, utan andrum.
   *
   * Svaret kommer asynkront vid injektionen, så ett tangenttryck i de första
   * millisekunderna av sidans liv tappas. Det är rätt väg att fela: det som går
   * förlorat är en tidigareläggning av musiken med några hundra millisekunder,
   * och nätverkssignalen tar turen ändå.
   */
  function isAiTab() {
    return providerId !== null;
  }

  /** Sitter noden i eller under kompositionsfältet? */
  function inComposer(node) {
    if (!config?.input || !node?.closest) return false;
    try { return !!node.closest(config.input); } catch { return false; }
  }

  /**
   * Finns registrets kompositionsfält på sidan just nu?
   *
   * Det är frågan som avgör om fallbacken nedan får slå till. Gör fältet det är
   * selektorn färsk, och ett Enter någon annanstans är ett Enter någon annanstans
   * — inte ett skick.
   */
  function composerExists() {
    if (!config?.input) return false;
    try { return !!document.querySelector(config.input); } catch { return false; }
  }

  function onKeydown(ev) {
    if (!isAiTab()) return;
    if (ev.key !== 'Enter' || ev.shiftKey || ev.isComposing) return;

    const el = ev.target;
    if (!el) return;

    // Kompositionsfältet enligt registret först. Faller det bort — sajten har
    // ändrat markup — duger vilket redigerbart fält som helst. Sämre precision,
    // men bättre än att sluta fungera helt tills registret uppdaterats.
    //
    // Två spärrar runt den fallbacken, båda för att den annars gällde långt utanför
    // sitt syfte. `isAiTab()` ovan håller den på AI-tjänsterna: utan den träffade
    // "vilket redigerbart fält som helst" precis vad det låter som — varje textarea
    // på varje origin Flow har åtkomst till, alltså även musiksajterna i manifestet.
    //
    // Och här: fallbacken förutsätter att selektorn är föråldrad. Hittas fältet på
    // sidan är den inte det, och då är ett Enter i en annan ruta — döp om en chatt,
    // ett sökfält, ett anteckningsfält — inget skick. Det var den vägen musiken
    // dämpades av att man skrev i en kladdflik: ångerknappen i `noteUserSent`
    // annonserar ett skick direkt och dämpar tio sekunder senare när ingen request
    // kommit, och den dämpningen läser som att den kom ur ingenstans.
    if (!inComposer(el)) {
      const stale = !composerExists();
      const editable = el.isContentEditable || /^(textarea)$/i.test(el.tagName ?? '');
      if (!stale || !editable) {
        console.log('[Flow/sensor] Enter utanför skrivfältet, ignoreras:', el.tagName);
        return;
      }
      console.log('[Flow/sensor] skrivfältet hittades inte —', config?.input,
        '— faller tillbaka på redigerbart fält. Registret kan behöva uppdateras.');
    }

    report('enter');
  }

  function onClick(ev) {
    if (!isAiTab()) return;

    const button = ev.target?.closest?.('button,[role="button"]');
    if (!button) return;

    const label = [
      button.getAttribute('aria-label'),
      button.getAttribute('data-testid'),
      button.getAttribute('title'),
    ].filter(Boolean).join(' ');

    // Stopp-knappen sitter på samma plats som skicka-knappen och byter ut den
    // under generering. Ett klick på den är motsatsen till ett skick — och den
    // snabbaste signal som finns om att turen är slut, snabbare än både
    // stop_response-requesten och att strömmen stängs.
    if (/\b(stop|stoppa|avbryt|cancel)\b/i.test(label)) {
      console.log('[Flow/sensor] stopp-knapp klickad');
      post({ channel: 'flow/ai-stopped' });
      return;
    }
    if (!/\b(send|skicka|submit)\b/i.test(label) && button.type !== 'submit') return;

    report('send-button');
  }

  /**
   * SignalStack tier 2 — stopp-knappen som completion-signal.
   *
   * Bara för providers som saknar användbar nätverkssignal. Claude Code strömmar
   * över WebSocket, och chrome.webRequest ser inte WebSocket-trafik: utan det här
   * finns ingen signal alls om att svaret blivit klart.
   *
   * För providers med nätverkssignal ska den här aldrig slås på. Nätverket ligger
   * uppmätt 0,5–8,9 s före DOM:en, och två signaler som säger samma sak vid olika
   * tidpunkter är sämre än en.
   */
  function watchStopButton() {
    if (stopObserver) return;                 // redan igång, byt inte ut den
    let visible = !!document.querySelector(config.stopButton);

    function check() {
      const now = !!document.querySelector(config.stopButton);
      if (now === visible) return;

      clearTimeout(stopTimer);
      stopTimer = setTimeout(() => {
        // Läs om: hann det svänga tillbaka under fönstret var det ett byte i
        // DOM:en, inte att turen började eller slutade.
        const settled = !!document.querySelector(config.stopButton);
        if (settled === visible) return;
        visible = settled;

        console.log('[Flow/sensor] stopp-knappen', settled ? 'syns — genererar' : 'borta — klart');
        post({
          channel: settled ? 'flow/ai-generating' : 'flow/ai-idle',
          signal: 'dom-stopbutton',
        });
      }, STOP_SETTLE_MS);
    }

    stopObserver = new MutationObserver(check);
    stopObserver.observe(document.documentElement, { childList: true, subtree: true });
  }

  /**
   * Måste gå att stänga av igen. Går man från Code till vanliga Claude i samma flik
   * har den nya providern en nätverkssignal, och en kvarglömd stopp-knappsövervakare
   * hade då gett två bud om samma tur — det som SignalStack uttryckligen undviker.
   */
  function unwatchStopButton() {
    if (!stopObserver) return;
    stopObserver.disconnect();
    stopObserver = null;
    clearTimeout(stopTimer);
    stopTimer = null;
  }

  /**
   * Sensorns identitet är inte given en gång för alla. claude.ai är en SPA där
   * /chat och /code är två providers på samma origin, och bytet mellan dem sker utan
   * sidladdning — alltså utan ny injektion. Frågade vi bara vid start satt sensorn
   * kvar som fel provider resten av flikens liv, och tier 2 kunde varken slås på
   * eller av. Service workern ser bytet och skickar hit den nya konfigurationen.
   */
  function applyConfig(res) {
    providerId = res?.id ?? null;
    config = res?.dom ?? null;

    // Alltid om från början. Den gamla övervakaren minns om knappen syntes, och det
    // minnet gäller föregående tjänst — inte den vi just bytte till.
    unwatchStopButton();

    console.log('[Flow/sensor]', providerId ? `aktiv på ${location.pathname}` : 'passiv',
      providerId ? `(${providerId}) — skrivfält: ${config?.input ?? 'okänt'}`
        : '— ingen känd AI-tjänst på den här sajten');

    if (res?.completion === 'dom' && config?.stopButton) {
      watchStopButton();
      console.log('[Flow/sensor] stopp-knappen är completion-signal här (tier 2)');
    } else {
      unwatchStopButton();
    }
  }

  document.addEventListener('keydown', onKeydown, true);
  document.addEventListener('click', onClick, true);

  // Konfigurationen kommer från registret via service workern. Uteblir den är
  // sajten ingen känd AI-tjänst, och sensorn förblir passiv — lyssnarna ligger
  // kvar men matchar ingenting.
  try {
    chrome.runtime.sendMessage({ channel: 'flow/ai-config', origin: location.origin }, res => {
      if (chrome.runtime.lastError) {
        console.log('[Flow/sensor] fick ingen konfiguration:', chrome.runtime.lastError.message);
        return;
      }
      applyConfig(res);
    });
  } catch { /* tyst */ }

  // Bytt läge i samma flik? Service workern har redan slagit upp den nya providern.
  chrome.runtime.onMessage.addListener(msg => {
    if (msg?.channel !== 'flow/ai-config-changed') return;
    console.log('[Flow/sensor] fliken bytte tjänst —', msg.config?.id ?? 'okänd');
    applyConfig(msg.config);
  });
})();
