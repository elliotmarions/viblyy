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

Steget ner i kedjan tas automatiskt sedan 2026-08-01, i båda lagren och var för sig:
tappen efter `ducking-unsupported`, appen efter tre misslyckade försök att hålla kvar
volymen. Det som pausas bokförs som vårt, så att återställningen tar tillbaka det.
Detaljerna i [`protocol.md`](protocol.md#fallbacken-när-dämpningen-inte-biter).

Sedan 2026-08-03 finns en provider som **inte** tar det steget: en tjänst markerad
`reassertWhileDucked` i registret rättar spelaren i stället för att ge upp, och når
därför aldrig pausen. Rätt för de två tjänster som har flaggan i dag — dämpningen
fungerar ju där — men det betyder att kedjan har ett hål: en flaggad tjänst som ändå
inte går att dämpa har ingen väg vidare. Se avsnittet om värdeagnostisk igenkänning
nedan.

Appens halva är verifierad samma dag mot en spelare som höll emot på riktigt.
Webblagrets halva är verifierad 2026-08-03, och på samma sätt: ingen webbspelare vi
haft skriver tillbaka sin volym, så motparten fick byggas. Ett `new Audio()` med en
ström från en oscillator på gain 0,001 är ett riktigt `HTMLMediaElement` som tappen
registrerar via konstruktor-patchen, hörs inte, och skriver tillbaka `volume = 1` var
60:e ms. Utfallet: tre `player-restored-volume` 60 ms isär, `ducking-unsupported`,
och fliken pausad.

Två saker gör motparten beroende av en riktig spelare bredvid sig. Uppräkningen är
`chrome.tabs.query({ audible: true })`, och tonen är för tyst för att flagga fliken
själv — den måste alltså ligga i en flik som redan låter. Och `isPlaying()` kräver
`currentTime > 0`, vilket en `srcObject`-ström når först en stund efter `play()`.

Testet visade också att uppgivningen läckte: `duckedByUs` släcks, och därefter föll
spelarens fortsatta skrivningar igenom till användar-attributionen — tio `actor: user`
på 600 ms, var och en ett meddelande till en service worker som bara hanterar
`diagnostic`. Elementet bär sedan `duckingUnsupported` tills nästa dämpning, och
skrivningar som matchar volymen före dämpningen tystas.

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

Precis det hände ändå, hela tiden, fram till 2026-08-03. Under tier 2 rapporterade
både `dom-send` och `dom-stopbutton` samma tur som påbörjad, så varje tur gav två
`restore`. Debouncen i `act()` skulle ha fångat det men är 250 ms, och knappen är
uppmätt till 261–262 ms efter Enter — den missade med elva millisekunder. Med
standardinställningar var skadan bara dubblerade broadcasts och en omstartad ramp,
eftersom `fadeInMs` är 450 ms och andra signalen då landar mitt i rampen. Men i
det uppmätta fallet där sessionen provisioneras dröjde knappen 3639 ms: då är
rampen klar, `volumeBeforeDuck` nollställd, och i `resumeMode: "always"` blir
målet `?? 1` — musiken slås upp till full volym oavsett var användaren hade den.

Ingen tidsgräns fångar 3,6 sekunder. Idempotensen hör till turen, inte till
klockan, och ligger nu i `noteDomGenerating`: fanns ett registrerat skick bekräftar
knappen den turen i stället för att annonsera en ny. Fönstret på 15 s finns bara
för att en provider med `confirmWithinMs: 0` saknar ångertimer — utan det hade en
kvarliggande post kunnat svälja nästa turs signal, vilket är värre än dubbleringen
det rättar.

Verifierat 2026-08-03 i en Code-session som dessutom fick återupptas, alltså det
tröga fallet. Loggen för en hel tur:

```
okänd → musik tillbaka (signal: dom-send)
claude-code: stopp-knappen bekräftar skicket (flik …)
claude-code: KLART (flik …, stopp-knappen)
claude-code → dämpar (signal: dom-stopbutton)
```

En återupptagning, en dämpning. `okänd` i första raden är en egen liten skavank:
vid `dom-send` är provider-id ännu inte satt, eftersom `noteUserSent` läser
`state.tabs[key]?.providerId` som skrivs först av `noteDomGenerating`.

### Två fällor när det här ska mätas

Service worker-konsolen är rätt instrument. Att räkna `flow:cmd` i musikfliken ser
mer exakt ut men mäter fel sak, av två skäl som båda kostade en eftermiddag:

**Ett omladdat tillägg lämnar öppna flikar föräldralösa.** Content scripts
återinjiceras inte av Chrome. Sensorn fortsätter detektera och logga korrekt medan
varje `sendMessage` dör med `Extension context invalidated` — synligt bara i sidans
konsol, där ingen tittar. Flikarna måste laddas om efter varje omladdning av
tillägget. Det gäller användare vid varje uppdatering, inte bara oss vid testning.

**Spotify Web är inte nödvändigtvis ljudkällan.** Styr fliken uppspelningen på en
annan enhet via Connect räknas den upp i UI:t utan att vara `audible`, och då
loggar Flow `ingen flik spelar ljud — kommandot gick till desktop-appen`. Det är
rätt beteende. Tappens register innehåller i det läget bara ett frikopplat element
med `readyState: 0`.

**Status 2026-07-31: tier 2 är bevisad hela vägen.** Kedjan sluter, i båda
riktningarna och i samma tur: sidans konsol visade `stopp-knappen borta — klart`,
service workern `claude-code → dämpar (signal: dom-stopbutton)`, och appen
`dämpade 1 källa/källor till 15 %` — en process utanför webbläsaren, styrd av en
signal `chrome.webRequest` aldrig kunnat se. Knappen som dyker upp tar tillbaka
musiken, knappen som försvinner dämpar.

Misstanken om att stopp-knappsmeddelandena inte bokfördes var fel. Bokföringen
fungerar; sensorn var döv — se fällorna nedan.

Dämpningen kom först ~15 s för sent, och det satt aldrig i signalvägen.
`DuckPlayingAsync` körde `ListWithPeakAsync` innan den rörde volymen, och kostnaden
ligger i COM-uppräkningen: ~2,4 s per pass på en maskin med sex utenheter, 14,7 s för
de sex pass mätningen gör (uppmätt 2026-07-31, mot ~15 s upplevd fördröjning).
Peak-fönstret på 300 ms är försumbart, och en cache för processnamnen gav noll —
14,6 mot 14,7 s — vilket utesluter `Process.GetProcessById`.

Åtgärdat samma dag: en vakt håller listan varm i bakgrunden, och dämpningen använder
det som redan är känt i stället för att mäta i det ögonblick den ska agera.
Verifierat 2026-07-31 — musiken börjar falla när stopp-knappen försvinner.

Vad de 2,4 sekunderna i uppräkningen går åt till är fortfarande outrett. Det märks
inte längre i dämpningen, men det gör vakten dyrare än den behöver vara.

### Två fällor som kostade var sin felsökningsrunda

**Sensorns provider fryses vid injektionen** — en latent lucka, inte det vi gick på.
Content scriptet frågar efter sin konfiguration en gång, vid sidladdning, och kopplar
bara på stopp-knappsövervakaren om svaret säger `completion: "dom"`. Bakgrunden slår
däremot upp providern per meddelande ur `sender.tab.url` och är alltid färsk. Går de
isär fångar ingenting bytet: det finns inga `popstate`- eller `pushState`-lyssnare,
och `webNavigation` saknas i manifestet.

I dag räddas vi av att claude.ai inte har någon klientsidesnavigering alls som vi kan
nå. Uppmätt 2026-07-31 via `tabs.onUpdated`: varje URL-byte bär `status: "loading"`,
även att byta session inuti Code — sidan laddas om, och injektionen sätter
identiteten. Det finns heller ingen intern länk mellan `/chat` och `/code`; man byter
genom adressfältet eller en ny flik.

Luckan står alltså öppen utan att gå att gå i. Den antogs först vara orsaken till en
misslyckad mätning; det var fel, det var den döva sensorn nedan. Service workern
skickar numera ut ny konfiguration vid `tabs.onUpdated` ändå, så identiteten följer
fliken den dagen routningen flyttar till klientsidan.

**Tillägget omladdat efter sidan ger en döv sensor.** Varje `post()` kastar
`Extension context invalidated` medan sensorn fortsätter logga rätt saker i sidans
konsol. Ordningen är det enda som skiljer: ladda om tillägget först, sidan sist.

**Ingången till en tjänst är inte samma sökväg som dess sessioner.** `*://claude.ai/code/*`
matchar inte `https://claude.ai/code` — och det är där man landar innan man valt session.
Fliken föll då igenom till `claude`, som matchar hela domänen, och tog med sig den
providerns hela beteende: `confirmWithinMs: 10000`, alltså en ångerknapp som dämpade tio
sekunder in i svaret, och `completion: "network"`, som får bakgrunden att kasta sensorns
stopp-knappsmeddelanden. Resultatet såg ut som två olika fel — musiken dämpades mitt i
första svaret och inte alls i det andra — men var ett.

Uppmätt 2026-08-01, och osynligt dagen innan därför att mätningen gjordes med sessionen
redan öppen. Ett matchningsmönster som bara täcker det ställe man råkade stå på när man
testade är inte verifierat, det är tursamt.

Symptomet att känna igen: sensorn loggar `aktiv på /code` med `skrivfält:
div[data-testid="chat-input"]` — `claude`-postens selektor — och raden om att
stopp-knappen är completion-signal uteblir.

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

Under tier 2 kommer återupptagningen två gånger per tur: en från Enter och en från att
stopp-knappen dyker upp, uppmätt ~260 ms senare. Debouncen på 250 ms missar dem med
marginal. Ofarligt — det andra kommandot hittar inget att ta tillbaka — men det är två
kommandon över loopback där ett räcker, och i loggen ser det ut som ett fel som inte finns.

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
2. **spelaren som återställer sitt eget state** — vi tar tillbaka, och ger upp först
   när det blir ett krig; se nedan om vad som räknas som krig
3. **användaren** — vinner alltid

Varken tidsfönstret eller värdejämförelsen räcker ensam. Ett event inom fönstret som
*inte* matchar vårt värde är en äkta användarhandling som råkade ske strax efter vårt
kommando, och den får inte sväljas.

### När spelaren lägger tillbaka sitt eget värde

Punkt 2 ovan byggde fram till 2026-08-03 på ett antagande: att en spelare som bråkar
lägger tillbaka **det värde som gällde före dämpningen**, och gör det omedelbart.
Båda leden visade sig falska på YouTube.

Uppmätt på www.youtube.com: en dämpning från 0.96 till 0.15 fick 0.32 tillbakaskrivet
— spelarens eget sparade värde, alltså varken vårt dämpade värde eller det vi dämpade
från. Värdejämförelsen matchade därför aldrig, händelsen föll igenom till
användar-grenen, och dämpningen släpptes tyst efter någon sekund. Ingenting syntes i
diagnostikvyn, eftersom ingen av de befintliga grenarna hade nåtts.

Fördröjningen gick inte heller att fånga med ett fönster. Uppmätt: 1416, 5812, 7254,
14161 och 15053 ms efter vår egen ändring. Ett fönster satt till 12000 ms släppte
dämpningen ändå. Spridningen ser ut att bero på var i en periodisk avstämning på
~15 s vår ändring landar, och en cykeltid som inte är uppmätt ska inte gissas till ett
tal i registret.

Signaturen är därför **att volymen går upp medan vi tror oss hålla en dämpning**,
oavsett vilket värde den landar på. Den kan inte skiljas från en människa på värdet,
så den gäller bara providers som uttryckligen deklarerat `reassertWhileDucked` — i dag
`youtube` och `ytmusic`. För alla andra gäller den värdebaserade regeln oförändrad.

Skyddet för användaren flyttar då till två ting i `media-tap.js`:

**Tempot.** Bara rättelser tätare än `RAPID_REASSERT_MS` (1000 ms) räknas mot taket på
tre. Tröskeln måste ligga under den snabbaste uppmätta återskrivningen, annars räknas
spelarens rättelser som krig och taket löser ut ändå. Ett finger på reglaget ger events
tiotals millisekunder isär och slår därför i taket direkt.

**Värdets rörelse.** En spelare skriver tillbaka samma tal varje gång; en hand klättrar
genom nya. Klättrar värdet mellan två höjningar släpper vi dämpningen och attribuerar
till användaren — ingen uppgivning, ingen fallback, för det var aldrig en spelare vi
förlorade mot. Utan den skillnaden hamnade en dragrörelse i uppgivningsvägen, och sedan
fallbacken finns betyder uppgivning att fliken pausas: man drog upp volymen och fick
tystnad. Uppmätt innan grenen fanns — tio steg på 30 ms räckte.

Kostnaden är att en **enstaka** höjning dras ner en gång, eftersom en ensam ändring
inte har något föregående värde att avvika från. Reglaget vinner direkt, piltangenten
behöver två tryck. Medvetet val, inte förbiseende.

Verifierat i skarp körning 2026-08-03 på båda tjänsterna: dämpningen håller genom
spelarens avstämningar, rättelsen är ohörbar (0 av 4396 sampel över 18 s låg över
dämpningsnivån), dragrörelsen vinner utan att fliken pausas, och Flow släpper taget
efteråt.

**Lagren är inte längre eniga.** Appens `ReassertAsync` gör fortfarande det rent
värdebaserade testet — se [`protocol.md`](protocol.md#fallbacken-när-dämpningen-inte-biter).
En skrivbordsspelare som beter sig som YouTube skulle alltså läsas som användarens hand
där. Ingen mätning säger att någon gör det, och `flow-probe fight` kan inte visa det
eftersom motparten håller processen på just dess *gamla* volym. Antagandet är därmed
känt otillräckligt i ett lager och oprövat i det andra.

Lägen: **A) Respektera manuell paus** (default, vi rör bara det vi själva dämpat) och
**B) Alltid återuppta**.

### Pausläget måste minnas sina flikar

Dämpningen kan fråga Chrome vem den ska prata med varje gång: en nedskruvad flik låter
fortfarande, och `tabs.query({ audible: true })` hittar den lika bra på väg upp som på
väg ner. Pausen förstör sin egen sökning. En pausad flik är inte `audible`, så `resume`
gick till en lista som pausen just tömt — musiken stannade när svaret blev klart och
kom aldrig tillbaka.

Felet gick inte att läsa av förrän desktop-lagret slutade störa: före `e1eee26` dämpade
appen även när läget var "pausa", så en körning i pausläge blandade två lager och sade
ingenting entydigt om vilket av dem som svek.

Pausläget bokför därför flikarna själv, i `storage.session`, och bara de som hade något
att pausa — en flik som redan stod stilla är inte vår att starta. Listan slås upp på
nytt vid `resume` i stället för att lita på det sparade: fliken kan ha stängts, och
`url` fylls i bara för origins vi har host permission till. Den rensas oavsett utfall,
av samma skäl som appens `_pausedByUs`.

Samma fälla väntar dämpningen den dag `duckVolume` får vara 0. En flik på volym noll
är inte heller `audible`.

Verifierat 2026-08-01, två turer i pausläge med musiken i en Chrome-flik: musiken
stannade när svaret blev klart och kom tillbaka vid nästa skick, medan appen
rapporterade "pausade 0 spelare" båda gångerna. Att den siffran är noll är halva
provet — webbläsaren styrs inifrån sidan, och appen ska aldrig röra den.

## Provider-registret

All sajtspecifik kunskap i en JSON-struktur, aldrig utspridd i koden. Bundlad version
som fallback, cachad i appen, hämtad var 12:e timme från fjärr. När en sajt ändrar
markup pushas ny JSON — ingen ominstallation.

Fjärradressen är `https://elliotmarions.github.io/flow-registry/providers.json`, och
den ligger i ett eget publikt repo (`elliotmarions/flow-registry`) sedan 2026-08-03.
Fram till dess svarade den 404 — målet hade aldrig skapats. Eget repo och inte Pages
på det här repot, eftersom `flow` är privat och Pages från ett privat repo kräver
Pro. Uppdelningen är ändå den rimliga: registret innehåller per definition bara
data, så det är det enda som behöver vara offentligt.

Att hämtningen misslyckas är ofarligt med flit — `refreshNow()` returnerar ett
resultatobjekt i stället för att kasta, och det som redan finns ligger kvar. Registret
är en uppdateringsväg, aldrig ett beroende.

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
| 3 | SMTC: play/pause och now-playing | **pausläget verifierat 2026-08-01 i båda lagren** — skrivbordsapp via SMTC, flik via media-tap; now-playing läsbart via `flow-probe smtc`, inte över protokollet |
| — | macOS: mät om process taps räcker till dämpning per program | tappen går att skapa (uppmätt 2026-08-04), men TCC och ljudflöde kräver hårdvara — se [Plattform](#plattform) |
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

Windows först, och det är inte tillfälligt. Men skälet är mer preciserat sedan
2026-08-04, och formuleringen "kräver en virtuell ljudenhet, vilket är ett eget
projekt" stämmer inte längre rakt av.

### Golvet kräver ingen Mac

Webbspelare styrs av tillägget, och tillägget är samma JavaScript på alla
plattformar. Flow på macOS *utan* desktop-delen fungerar alltså redan — Spotify i
en flik, YouTube, allt som `media-tap` täcker. Det behöver verifieras i Chrome på
macOS, men det behöver inte byggas. Körningen står i
[`macos-measurement.md`](macos-measurement.md#golvet--tillägget-i-chrome-på-macos)
och tar tio minuter.

**Halva den körningen är gjord — på Linux, 2026-08-09.** Tillägget laddades i
Chromium under xvfb, och det som är plattformsoberoende höll: service workern
startade, extension-ID:t blev `fkfinomohnahlbcnpfaehlhpmelkhdgo` som väntat,
inställningssidan och popupen renderade utan undantag, registret rapporterade
version 8, och diagnostikvyn ritade fyra rader. Plattformskollen tog rätt gren och
visade Windows-texten — vilket bara kan hända om `getPlatformInfo()` svarade, för
fallbacken antar Windows.

macOS och Linux är samma gren i den koden, så det svaret bär över. Det som **inte**
prövades är det som skiljer plattformarna åt: att `Option+Shift+F` inte krockar med
något i macOS, och hur Chrome på macOS beter sig i övrigt.

### Dämpningen är mätt utanför Windows — 2026-08-09

Kärnan i produkten, och den var aldrig prövad någon annanstans än på Windows.

En flik som webbläsaren tror är `open.spotify.com` fick ett riktigt
`<audio>`-element att spela. Kommandot gick hela produktionsvägen — `flow/control`
→ `broadcast` → `music-agent` → `media-tap` — utan desktop-app inblandad:

| | Utfall |
|---|---|
| `cmd: 'duck'` | `ok: true`, `affected: 1` |
| Volymen efter dämpning | **1.0 → 0.150**, exakt `duckVolume` |
| `cmd: 'restore'` | `ok: true`, `affected: 1` |
| Volymen efter återgång | **0.150 → 1.000** |

Tappen hittade alltså elementet, dämpade det till rätt nivå och lämnade tillbaka
det. Det är golvet under hela produkten på plattformar utan desktop-tier, och det
var ett antagande fram till nu.

Två saker det inte visar. **Ingen AI-detektion var inblandad** — kommandot gavs för
hand, så att rätt sak händer vid rätt tillfälle är fortfarande bara mätt på Windows.
Och rampen mättes bara i sina ändpunkter; att den *låter* jämn på 900 ms är inte
prövat, av samma skäl som på macOS-sidan: en volymsiffra är inte ett ljud.

Mätningen går att göra om: `tools/verify-extension.mjs`, och den körs i CI vid varje
ändring i `extension/`.

### Samma verifiering på Windows — 2026-08-09

Kördes mot Chrome for Testing 151 på Windows 10, och allt gick igenom. Två saker
är värda att spara.

**Windows-grenen av plattformskollen är prövad nu.** CI kör på Linux och kan bara ta
den andra grenen; den här körningen tog `os === 'win'` och fick desktop-raden att
säga "Inte påslagen. Tillägget pratar bara med flikar." i stället för
Windows-only-texten. Grenarna är alltså prövade var för sig, på var sin plattform.

**Dämpningen landar exakt.** `1 → 0.150` och `0.150 → 1.000`, samma siffror som på
Linux. Assertionen jämför numera mot `duckVolume` läst ur inställningarna med
toleransen 0.01 — tidigare räckte det att volymen hamnade under 90 procent, vilket
hade släppt igenom en dämpning till 0.85.

**Genvägen rapporteras lokaliserad.** `chrome.commands.getAll()` svarade
`Alt+Skift+F` på ett svenskt Chrome, inte `Alt+Shift+F`. Verifieringen kräver bara
att strängen inte är tom, vilket är rätt — en kontroll mot den engelska stavningen
hade fallit här utan att något var fel.

Vägen dit kostade två webbläsare, och det är därför runbooken kräver just Chrome for
Testing. **Vanliga Chrome ignorerar `--load-extension` sedan version 137** — den
startar, tilläggslistan är tom, och det enda som säger ifrån är "service workern
startade inte". Symptomet pekar på produkten och orsaken är webbläsaren, vilket är
den sortens felsökning som kostar en session. Playwrights egen Chromium startade
inte alls på maskinen; den byggen kräver MSVC-runtimen, och Windows svarar med ett
sida-vid-sida-fel som inte nämner någon webbläsare.

### Repots enda JS-beroende

Verifieringen ovan kräver Playwright, och därmed fick repot en `package.json` det
klarat sig utan i alla andra delar. Tillägget självt har fortfarande noll beroenden
och byggs inte — det laddas som det ligger, och det ska det fortsätta göra.

Skälet att ändå ta beroendet: dämpningen går inte att pröva utan en webbläsare som
kör tillägget på riktigt. Alternativet var att låta produktens kärna vila på ett
antagande utanför Windows, eller på en mätning som gjordes en gång i någons terminal
och aldrig gick att upprepa. Ingen av dem är billigare än en devDependency.

Gränsen är värd att hålla: beroendet tillhör verifieringen, inte produkten. Ett paket
som skulle behöva följa med in i `extension/` är ett annat beslut än det här.

En sak som hörde till golvet är däremot åtgärdad. Inställningssidan erbjöd
desktop-kopplingen på alla plattformar och svarade "Appen svarar inte — är
flow-probe serve igång?" på macOS, där ingen app finns att starta. Sidan frågar nu
efter plattform och säger att Flow Desktop bara finns för Windows. Sant att appen
inte svarar, men felsökningen pekade åt fel håll, och det är värre än ingen
felsökning.

Det är den delen som är säljbar idag, och skälet till att Chrome Web Store väger
tyngre än byggordningen antyder: tillägget är den enda delen som fungerar på båda
plattformarna.

Resten av det här avsnittet handlar bara om taket — desktop-tiern, motsvarigheten
till `AudioSessionController.cs`.

### Vad macOS saknar

Det finns ingen motsvarighet till `IAudioSessionControl2.SimpleAudioVolume`. Inget
volymreglage per process, alltså ingenting att anropa på den plats där Windows-appen
anropar WASAPI. Den delen står fast och kommer inte att lösas av ett nyare API.

### Vad macOS 14.4 lade till

CoreAudio fick process taps: `AudioHardwareCreateProcessTap` med en `CATapDescription`,
och en processlista via `kAudioHardwarePropertyProcessObjectList`. Det är första
gången en app kommer åt en annan apps ljud utan att installera en virtuell ljudenhet
i systemet.

Men **en tap fångar ljud, den reglerar det inte.** Det finns ingen gain att sätta på
tappen. Dämpning per program byggs i stället som en omdirigering:

```
tap på musikprocessen, med mute-läge som tystar processens normala utgång
   ↓
aggregerad enhet som har tappen i sin kanaluppsättning
   ↓
egen IO-callback som skriver vidare till riktiga utgången — med gain
```

Flow blir alltså mixer för den processen så länge dämpningen varar. Det är fullt
möjligt, och det är billigare än en installerad virtuell enhet eftersom ingenting
läggs i `/Library` och ingen drivrutin ska godkännas. Men det är en annan sorts
konstruktion än Windows-sidans enda anrop, och det ska räknas in i tidsuppskattningen
för steg 6 på macOS.

### Tre saker som kan sänka tiern

Ingen av dem är avgjord. De två första kräver hårdvara, den tredje är resonemang.

**TCC-samtycke.** En tap kräver att användaren godkänner ljudinspelning. Det är en
helt annan förtroendefråga än "sänk volymen på Spotify", och den dyker upp som en
systemdialog om mikrofon-liknande åtkomst. Produkten måste kunna förklara den innan
den visas, annars tappas installationer just där. Det påverkar också texten i
Produktform: på Windows begär Flow ingenting som ser ut som avlyssning.

**DRM-skyddat ljud kan komma ut som tystnad i en tap.** Apple Music är den uppenbara
måltjänsten där det spelar roll. Stämmer det går den tjänsten inte att dämpa alls på
den här vägen, och fallbacken — paus via SMTC-motsvarigheten — får bära mer på macOS
än på Windows. Mät det tidigt; det avgör hur tiern får beskrivas.

**Flow hamnar i ljudvägen.** På Windows lämnar en krasch mitt i en dämpning volymen
där den står: hörbart fel, men musiken spelar och användaren kan dra upp den själv.
På macOS är processens normala utgång tystad så länge tappen lever, och ljudet går
genom Flows egen callback. Hänger appen där blir det tyst, inte lågt. Regel 1 —
användaren vinner alltid — måste alltså ha en väg ut som inte förutsätter att Flow
svarar.

### Vad som går att mäta utan Mac, och vad som inte gör det

`tools/macos-probe/` är steg 0 för macOS, samma roll som `tools/inspect-ai-provider.js`
har för providers: mät, gissa aldrig. Den byggs och körs i CI
(`.github/workflows/macos-probe.yml`), eftersom det inte finns någon Mac i projektet
— exakt samma skäl som gör att Windows-delen bara kompileras i CI.

### Vad proben mätte — 2026-08-04

Första körningen, på macOS 26.5.2 arm64 (SDK 26.5):

| | Utfall |
|---|---|
| `kAudioHardwarePropertyProcessObjectList` | finns, läsbar — 12 processer |
| `AudioHardwareCreateProcessTap`, global | **noErr** |
| `AudioHardwareCreateProcessTap`, per process | **noErr** |
| Standardutgång | `Apple Virtual Sound Device` (UID `AVIODevice`) |
| `AudioHardwareCreateAggregateDevice` med tappen | **noErr** |
| Enhetens ingångskanaler | **2** |

Hela konstruktionen går alltså att bygga. Sista raden är den som betyder något:
enheten skapas inte bara, den får **två ingångskanaler ur tappen** — stereo, precis
det dämpningen skulle rendera vidare med gain. Hade tappen fallit ur listan vore
enheten lika grön och lika tom, och det finns nu ett tal som skiljer de fallen åt.

Det är golvet under hela macOS-tiern, och det var inte givet.

**Men grönt är inte ja, och det gäller särskilt TCC.** Två skäl att inte läsa in
mer i raderna ovan än de bär:

En CI-runner är ingen representativ TCC-miljö. Jobbet kör utan inloggad
GUI-session, och att ingen dialog kom och inget nekades säger ingenting om vad som
händer på en riktig användares maskin. TCC-frågan är fortfarande helt öppen.

Proben testar dessutom bara att tappen *skapas*, aldrig att ljud kommer ut ur den.
En tap som skapas utan fel men levererar tystnad utan behörighet ser exakt likadan
ut härifrån. Det är den mätningen som ska göras först på hårdvara, före allt annat
— faller den finns ingen tier att bygga.

Och aggregatet är byggt mot en **virtuell** utgång. Att det går att konstruera säger
ingenting om hur det låter genom riktig hårdvara — att rampen glider i stället för
att hacka är fortfarande omätt.

Två bieffekter värda att notera för steg 6, båda hittade i probens utskrift snarare
än sökta:

**Två av tolv processer hade tomt bundle-ID.** Windows-sidan matchar musikkällor på
processnamn, och motsvarigheten på macOS kan alltså inte förutsätta att bundle-ID
finns. Identifieringen behöver en väg via pid.

**Utgångens UID är inte stabil.** Över sex körningar hette standardutgången omväxlande
`AVIODevice` och `AVIODevice 2`. Aggregatet byggs mot just den UID:n, så den måste
slås upp vid varje dämpning och aldrig cachas. En cachad UID mot en enhet som bytt
namn — hörlurar i, hörlurar ur — ger ett aggregat byggt mot något som inte finns, och
dämpningen misslyckas tyst. Tyst är det värsta utfallet: regel 1 kan inte rädda en
användare från något de inte märker.

Proben svarar fortfarande **inte** på: om rampen glider eller hackar, om
DRM-skyddat ljud ger tystnad, och hur TCC beter sig mot en riktig användare. Det som
återstår är en kort session på hyrd hårdvara, och proben finns delvis för att den
sessionen ska gå åt till att mäta i stället för att leta.

### Verktyget för de tre som återstår

`tools/macos-probe/live.swift` är skrivet för just den sessionen. Där `main.swift`
stannar vid att skapa tappen startar den en IO-proc på det aggregerade och läser vad
som faktiskt kommer ut:

| Kommando | Frågan den stänger |
|---|---|
| `flow --bundle com.spotify.client` | flödar ljud genom tappen, eller kommer nollor |
| `flow --bundle com.apple.Music` | ger DRM-skyddat ljud tystnad — skillnaden mot raden ovan är svaret |
| `ramp --bundle com.spotify.client` | glider rampen genom en egen callback, eller tar den steg |

Ordningen är inte godtycklig: den första kan sänka hela tiern, och den sista är den
enda som tystar något. Körningen står i
[`macos-measurement.md`](macos-measurement.md).

Två saker proben med flit **inte** avgör själv. TCC-statusen den skriver ut kommer
från `AVCaptureDevice` och är en signal, inte ett svar — det är inte visat att taps
gäts av samma tjänst som mikrofonen, och det som avgör är om framen bär signal eller
nollor. Och `GLIDER` i rampens utskrift betyder att callbackavstånd och gain-hopp höll
sig jämna, vilket är bokföring. Om det *lät* jämnt finns bara i örat på den som körde,
och utfallet är båda.

### Vad live-proben mätte innan den nådde hårdvara — 2026-08-09

Två saker föll ut ur att bara få den att köra i CI, och båda är mätvärden.

**Tappens format är 48 000 Hz, 2 kanaler, 32 bitars float.** Läst ur det aggregerade
enhetens ingång. Det är formatet dämpningen ska rendera vidare, och det bekräftar att
sampelläsningen får förutsätta Float32 — men det är läst mot en virtuell utgång, så
det är inte visat att formatet är detsamma mot riktig hårdvara.

**`AudioDeviceStart` mot ett aggregat byggt på `Apple Virtual Sound Device`
returnerar aldrig.** Tappen skapas, aggregatet skapas, formatet läses — och sedan
står anropet still tills något dödar processen. Det gör IO-vägen omöjlig att pröva i
CI, och `rig` finns för det: bygg, läs, riv, utan att starta.

Det säger ingenting om riktig hårdvara, där en utgång har en klocka. Men det säger
något om vad som är värt att misstänka först om `flow` hänger på en Mac: det är
`AudioDeviceStart`, och proben skriver ut raden före anropet just därför.

**Vakthunden fanns redan, och räckte inte.** Den armerades efter starten och
förutsatte alltså att starten returnerar. I `ramp`-läge hade tappen redan tystat
målets ljud när anropet fastnade, och då fanns ingen väg tillbaka alls — precis det
regel 1 förbjuder, hittat i CI i stället för på någons maskin. Gränsen räknas nu från
innan riggen byggs, och river även när CoreAudio aldrig svarar.

CI bygger den och kör `list` och `rig --global`. Det prövar tap, aggregat,
formatläsning och rivning. IO-proc, sampelläsning och rapport står utanför och
verifieras först på hårdvara — det är värt att veta när något går sönder där.
