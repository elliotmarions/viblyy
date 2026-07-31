# Flow — arkitektur

Dämpar musiken när ett AI-svar är färdigströmmat, tar tillbaka den när du skickar
nästa meddelande. Beslutad 2026-07-30.

## Produktform

Två delar, och det är inte ett designval — det följer av två hårda gränser:

**AI-detektionen kan inte lämna webbläsaren.** AI-tjänsterna är webbappar. Alternativen
till en extension är MITM med eget rotcertifikat (som ser ut som spionprogram för
antivirus och för kunden) eller accessibility-API:er mot DOM:en (långsamt och skört).
Ingen av dem går att sälja.

**Per-flik-musikstyrning kan inte lämna webbläsaren.** Chrome mixar allt fliksljud i
en separat audio-process, så Windows ser i praktiken en ljudsession för hela Chrome.
En extern app som dämpar "Chrome" dämpar också ditt videomöte.

Alltså:

| | Flow Desktop | Flow Sensor |
|---|---|---|
| Form | Windows tray-app, C# / .NET 8 | Chrome-extension, MV3 |
| Roll | produkten | följeslagare, gratis |
| Äger | state-maskin, inställningar, UI, provider-registret | inget eget state |
| Musik | WASAPI per process — Spotify, Tidal, foobar, VLC, allt | bara webbspelare i egen flik |
| AI | — | webRequest + MAIN-world tap |

Distributionen ligger i appen, inte i Chrome Web Store. Extensionen är liten nog att
granskas snabbt och innehåller inget som är värt att kopiera.

## Musikstyrning — två generiska lager

Målet är att slippa en katalog av tjänstespecifika adaptrar. Två mekanismer täcker
nästan allt:

```
Desktop-ljud   →  WASAPI IAudioSessionControl2.SimpleAudioVolume  (per process)
Webbspelare    →  HTMLMediaElement.volume i content script        (per flik)
```

Fallback-kedja per källa:

```
adapter (bara där det generiska går sönder)
  → generisk mekanism ovan
  → SMTC play/pause respektive tabs.update({muted}) — trubbigt men sviker aldrig
  → Web Audio gain node — bara med uttryckligt opt-in
```

Web Audio ligger sist med flit: `createMediaElementSource` går inte att ångra för
elementet, och på en cross-origin-källa utan CORS blir utsignalen *tyst* i stället för
dämpad. Hellre en trubbig mute än en tyst spelare.

`IAudioMeterInformation` ger dessutom peak-mätning per process, vilket gör
"spelas det musik just nu?" till en mätning i stället för en gissning. Det är svaret
på regel 2 — spelade inget när meddelandet skickades, starta ingenting.

## AI-detektion — SignalStack

Lager som faller igenom, och som rapporterar vilket lager som faktiskt användes.

| Tier | Signal | Kommentar |
|---|---|---|
| 1 | `chrome.webRequest` mot providerns completion-endpoint | primär, ground truth |
| 1.5 | MAIN-world tap på `fetch`/`WebSocket` | för WebSocket-providers, och exaktare sentinel |
| 2 | MutationObserver på stopp-knappen | fallback — och enda signalen för WebSocket-providers |
| 3 | Tystnadsheuristik | sista utväg, tröskel ~15 s |

Mätt på claude.ai 2026-07-29: nätverkssignalen ligger 0,5–8,9 s före DOM-signalen.
Se [`providers/claude.md`](providers/claude.md).

### När tier 1 inte finns alls

`chrome.webRequest` ser inte WebSocket-trafik. Claude Code strömmar hela svaret
över `wss://claude.ai/v1/sessions/ws/…/subscribe`, och för den providern finns
därför ingen nätverkssignal att falla tillbaka på — tier 2 *är* signalen.

Det gjorde en tyst bugg synlig, uppmätt 2026-07-31. DOM-sensorn matchade Code via
claudes `*://claude.ai/*` och rapporterade skick, varpå ångerknappen i
`noteUserSent` väntade tio sekunder på en completion-request som inte existerar.
Musiken dämpades mitt i svaret, varje gång, i en tur som tog 29 sekunder. En
provider som saknar bekräftande request sätter därför `confirmWithinMs: 0`.

Providern väljer signal med `completion: "dom"`. Två signaler för samma tur vore
sämre än en: de säger samma sak vid olika tidpunkter, och den sena vinner alltid
genom att komma sist.

**Status 2026-07-31: tier 2 är byggd men inte bevisad hela vägen.** Sensorn
fyrar rätt — sidans konsol visar `syns — genererar` och `borta — klart` vid rätt
tidpunkter — men ingen körning har ännu nått fram till att musiken faktiskt ändras,
eftersom desktop-appen legat nere vid varje försök. Det som saknas är en körning där
`[Flow/desktop] ansluten` och en Code-tur sammanfaller, och där service
worker-konsolen antingen visar `claude-code → dämpar (signal: dom-stopbutton)`
eller inte gör det. Detektorns `tabs` var tom efter försöken, vilket pekar mot att
stopp-knappsmeddelandena inte bokförs — men ögonblicksbilden kan ha tagits före en
tur, så det är en misstanke, inte ett fynd.

### Asymmetrin — varför "skicka" och "klart" använder olika lager

`onBeforeRequest` är fel signal för att *återuppta*. Mätningen visar att tiden från
Enter till att completion-requesten går ut varierar mellan 71 ms och 4081 ms. Skulle
vi vänta på requesten satt du med dämpad musik i fyra sekunder efter att du tryckt
Enter.

```
Återuppta:  DOM-send (Enter/klick)  → omedelbart
            request-start inom 10 s → bekräftelse, annars rulla tillbaka
Dämpa:      nätverkets stream-end   → ground truth, ingen brådska
```

### Varför tystnadsheuristiken är farlig

Extended thinking ger flera sekunders nätverkstystnad *mitt i* ett pågående svar
(uppmätt: 2 chunks på 6881 ms). En tröskel under en sekund dämpar musiken mitt i
resonemanget. Heuristiken är därför fallback-only, aldrig watchdog.

## Transport — localhost-WebSocket

Sensorn ansluter till desktop-appen över `ws://127.0.0.1:<port>`.

Inte native messaging: där äger webbläsaren processens livstid, vilket är fel för en
tray-app som ska leva vidare när Chrome stängs. Med WebSocket kan flera webbläsare
vara anslutna samtidigt, och en Firefox- eller Edge-sensor blir möjlig utan att
desktop-appen ändras.

**Säkerhet.** Vilken webbsida som helst kan öppna en WebSocket mot `127.0.0.1`. Utan
skydd blir appen en fjärrkontroll för ditt ljud åt vem som helst. Krav:

- token genereras vid installation, sparas i en fil som bara användaren kan läsa,
  och krävs i handskakningen
- `Origin` måste vara `chrome-extension://<vårt ID>`
- servern lyssnar bara på loopback, aldrig på `0.0.0.0`

Byggt i steg 4. Meddelanden, portval och handskakning i detalj:
[`protocol.md`](protocol.md).

## State och regel 1 — manuell kontroll

State per musikkälla:

```
{ lastActor: 'user' | 'extension', duckedByExtension: bool, volumeBeforeDuck: number }
```

Ett volymevent kan komma från tre håll, inte två:

1. **oss själva** — ignoreras via ett eko-fönster på ~500 ms *kombinerat med*
   jämförelse mot värdet vi satte
2. **spelaren som återställer sitt eget state** — vi tar tillbaka, max 3 gånger,
   sedan ger vi upp och flaggar tjänsten som "behöver adapter"
3. **användaren** — vinner alltid

Varken tidsfönstret eller värdejämförelsen räcker ensam. Ett event inom fönstret som
*inte* matchar vårt värde är en äkta användarhandling som råkade ske strax efter vårt
kommando, och den får inte sväljas.

Lägen: **A) Respektera manuell paus** (default, vi rör bara det vi själva dämpat) och
**B) Alltid återuppta**.

## Provider-registret

All sajtspecifik kunskap i en JSON-struktur, aldrig utspridd i koden. Bundlad version
som fallback, cachad i appen, hämtad var 12:e timme från fjärr. När en sajt ändrar
markup pushas ny JSON — ingen ominstallation.

Auto-degradering: tappar en provider sin primärsignal upprepade gånger loggas det
lokalt och visas i UI:t. Ingen telemetri lämnar maskinen utan opt-in.

## Byggordning

| Steg | Innehåll | Status |
|---|---|---|
| 0 | Inspektionsscript + verifierade Claude-signaler | klart |
| 1 | Musikstyrning för webbspelare (`media-tap` i MAIN world) | **klart, verifierat mot Spotify** |
| 5 | Sensor: webRequest-detektion för Claude | **klart, hela slingan fungerar** |
| — | DOM-sensor för "skickat" — tar bort återupptagningsfördröjningen | klart |
| 8 | Popup | klart |
| 7 | Fjärruppdatering av registret | klart |
| 2 | WASAPI: räkna upp sessioner, ducka per process | **klart, verifierat 2026-07-31** |
| 4 | WebSocket-server + token-handskakning | **klart, hela kedjan verifierad 2026-07-31** |
| 3 | SMTC: play/pause och now-playing | |
| 6 | Full state-maskin i appen | |
| 9 | Bredda registret | |

Ordningen är omkastad mot den ursprungliga planen. Steg 5 gick före 2–4 därför att
utvecklarens egen musik visade sig vara en Chrome-installerad webbapp, inte
Spotifys desktop-app — hela hans uppspelning går via webblagret. Desktop-delen
behövs fortfarande för produkten, men den kan inte dogfoodas här.

**Verifierat i skarp körning 2026-07-30:** claude.ai → service worker → MAIN
world-tap → frikopplat `<video>` i Spotify → dB-ramp. Musiken dämpas när svaret
är färdigströmmat och kommer tillbaka vid nästa meddelande.

**Verifierat i skarp körning 2026-07-31:** samma sak hela vägen ut till desktop.
claude.ai → service worker → WebSocket på loopback → token-handskakning →
`IAudioSessionControl2.SimpleAudioVolume` → Spotifys skrivbordsapp. Rampen glider,
den hoppar inte, och volymen kommer tillbaka till exakt utgångsvärdet.

Uppmätt fördröjning från att svaret är färdigt till hörbar dämpning: ~2 sekunder.
Den är nästan helt avsiktlig — 1200 ms andrum (regel 3), ~250 ms peak-mätning innan
appen vågar påstå att något spelar, och en 900 ms ramp som ska glida. Kortare vore
lätt att ställa in och sämre att leva med: andrummet finns för att en tur med flera
strömmar annars ger dämpa-och-återuppta i snabb följd.

## Plattform

Windows först, och det är inte tillfälligt. macOS saknar API för per-process-volym —
motsvarande funktion kräver en virtuell ljudenhet, vilket är ett eget projekt. På
macOS skulle Flow bara kunna styra webbspelare.
