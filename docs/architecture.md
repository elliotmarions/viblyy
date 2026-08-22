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

| | Flow (tillägget) | Flow Desktop |
|---|---|---|
| Form | Chrome-extension, MV3 | Windows tray-app, C# / .NET 8 |
| Roll | produkten | tillval, hämtas separat |
| Äger | state-maskin, inställningar, UI, provider-registret | token och port, inget annat |
| Musik | webbspelare i egen flik | WASAPI per process — Spotify, Tidal, foobar, VLC, allt |
| AI | webRequest + MAIN-world tap | — |

### Distributionen ligger i tillägget

Beslutat 2026-08-12, och det är en vändning: fram till dess sade det här avsnittet att
appen var produkten, att tillägget var en gratis följeslagare, och att distributionen
låg i appen och inte i Chrome Web Store.

Tillägget lämnas in till Chrome Web Store och är hela produkten för den som spelar
musik i webbläsaren. Flow Desktop hämtas separat från produktsidan av den som spelar
musik i ett *program*, och lägger bara till den källan.

Tre skäl, och inget av dem är smak:

**Tillägget är den enda delen som fungerar på båda plattformarna.** Det stod redan i
[Golvet kräver ingen Mac](#golvet-kräver-ingen-mac) nedan — analysen drog åt det här
hållet innan produktformen gjorde det. Att låta distributionen hänga på Windows-appen
är att låta den hänga på den del som inte finns på macOS.

**Den delen är också den enda som går att bygga utan hårdvara vi inte har.**
Windows-appen byggs bara i GitHub Actions, och macOS-desktop är fortfarande obesvarad
och kräver en Mac. En lansering som förutsätter appen förutsätter det mest osäkra vi
har.

**Tabellens `Äger`-rad var redan fel åt andra hållet.** Registret ligger i
`extension/src/registry/providers.json` och hämtas av `registry.js`; inställningarna i
`chrome.storage.local`; gränssnittet i popup och inställningssida; turtillståndet i
`chrome.storage.session`. Appen är en CLI plus en WebSocket-server som äger token och
port — se `LinkStore.cs` — och därutöver per-process-volymen. Koden hade alltså redan
valt, och dokumentet beskrev en avsikt som aldrig blev av.

Priset är att vi lanserar utan vallgraven. Att dämpa ett `<video>`-element kan vem som
helst göra; det svåra är WASAPI per process. Tillägget först betyder att produktsidan
får bära berättelsen om taket tills appen finns att hämta.

Följden för tillägget är att det aldrig får förutsätta appen. Det gör det inte i dag —
`enabled` är `false` som standard i `desktop-link.js`, och `connect()` returnerar
direkt — men parkopplingen ska inte heller *erbjudas* i en butiksbyggd version förrän
appen går att ladda ner. Ett gränssnitt som erbjuder anslutning till något som inte
finns producerar bara felläget "appen svarar inte".

Grinden är `desktop.available` i registret, inte en konstant i koden. Den styr två
saker: om sektionen visas på inställningssidan, och om `connect()` över huvud taget
försöker. Båda behövs — att bara dölja gränssnittet hade lämnat den som redan
parkopplat med portsvepet igång och ingen knapp att stänga av det med.

Att den ligger i registret är hela poängen med valet: den dag produktsidan är live
höjs registerversionen och fältet blir sant, och alla har det inom tolv timmar utan en
ny butiksinlämning. En boolean ska inte vara gisslan hos en granskningskö. Priset är
en valideringsregel — strängen `"false"` är sann, så `validate()` avvisar en fjärrfil
där fältet inte är en äkta boolean, av samma skäl som för `reassertWhileDucked`.

Befintliga parkopplingar rörs inte när fältet är falskt. Token och `enabled` ligger
kvar i `storage.local`, så den som redan parkopplat är ansluten igen i samma stund
fältet blir sant — utan att köra `flow-probe pair` på nytt.

### Gränssnittet har ett tokenlager

Följden av beslutet ovan: är tillägget produkten är popupen det första man ser av den,
och då räcker det inte att den fungerar.

Färger, radier, rörelsetid och typsnitt bor i `extension/src/ui/theme.css` och ingen
annanstans. Popupen och inställningssidan hittar aldrig på egna värden — de får bara
lägga till *layout*. Regeln finns för att det motsatta redan hänt: knapparna var gröna
(`#1a7f37`) medan märket i `icons/flow.svg` är indigo, och två färger som inte är
släkt läser som två produkter.

Accenten är därför märkets `#4F46E5`, inte den gröna. Vit text på den ger 6.2:1;
`--brand-hi` (`#6366F1`) är ljusare och används till hovring och fokusringar, där
kontrastkravet är lägre.

Bara mörkt läge, och `color-scheme: dark` är inte kosmetik — utan den ritar Chrome sina
egna delar ljusa och en vit rullist lyser mitt i en mörk panel.

Inga emojier. De ritas av systemets teckensnitt, går inte att färga med tokens och står
utanför resten av ikonspråket; ikonerna är streck i en `<symbol>`-sprite i popupens
markup, alla med samma streckbredd. Musikikonen är samma tre staplar som märket.

Två fällor vid mätning i webbläsare: en flik som inte komposerar ramar (dold panel)
fryser alla `transition`, och då rapporterar `getComputedStyle` startvärdet — det ser
ut som att regeln inte gäller. `getComputedStyle` på `::-webkit-slider-runnable-track`
svarar inte heller om reglagets fyllnad; den måste ses.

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

Avsnittet handlar om mekanismen och gäller alla providers i det läget — Copilot är den
andra sedan 2026-08-09. Sajtfakta för de två ligger i
[`providers/claude-code.md`](providers/claude-code.md) respektive
[`providers/copilot.md`](providers/copilot.md).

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
eftersom `fadeInMs` var 450 ms då och andra signalen landade mitt i rampen. Men i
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

### Sensorn körde överallt, och dess signaler räknades överallt

Rättat 2026-08-14, efter en rapport om att musiken dämpades av sig självt: man satte
igång en låt, skrev i en kladdflik, och musiken sjönk utan att någon AI-tur var
inblandad.

`ai-sensor.js` registreras på **varje origin Flow har host permission till** — se
`syncNow()`, som tar hela `permissions.getAll()`. Det är rätt, för `media-tap` och
bron måste ligga där musiken spelas. Men sensorn följde med till musiksajterna i
manifestet och till varje origin användaren själv släppt in, och där skulle den
enligt sin egen kommentar vara passiv: *"Uteblir den är sajten ingen känd AI-tjänst,
och sensorn förblir passiv — lyssnarna ligger kvar men matchar ingenting."*

Kommentaren var falsk, och på tre nivåer:

**Enter-grenen faller tillbaka på "vilket redigerbart fält som helst"** när
registrets selektor missar. Fallbacken finns för att en sajt kan ändra sin markup,
och den är rätt i det syftet — men den var inte villkorad av att det fanns en
provider över huvud taget. Varje `<textarea>` och varje `contentEditable` på varje
insläppt origin räknades alltså som kompositionsfält.

**Klickgrenen matchar `stop|stoppa|avbryt|cancel`** i en knapps `aria-label`,
`data-testid` eller `title`. Sådana knappar finns i var och varannan dialog på vilken
sajt som helst.

**Service workern kontrollerade inte heller.** Av de fyra sensormeddelandena slog
`flow/ai-generating` och `flow/ai-idle` upp providern och returnerade tidigt
(`if (p?.completion !== 'dom') return`), medan `flow/ai-sent` slog upp providern och
använde svaret bara för att läsa `confirmWithinMs` — `p?.send?.confirmWithinMs ?? 10000`
gick vidare även när `p` var `null`. `flow/ai-stopped` slog inte upp någon provider alls.

Två hörbara följder, båda reproducerade mot den riktiga koden:

| handling i en flik utan provider | vad Flow gjorde |
|---|---|
| Enter i ett textfält | `dom-send` → musiken tillbaka, och ~10 s senare `dom-send-rollback` → **dämpning** |
| klick på en knapp märkt "Avbryt" | `abort-dom` → **dämpning direkt, utan andrum** |

Den första är den som förklarar rapporten. Ångerknappen i `noteUserSent` annonserar
skicket direkt och dämpar när ingen completion-request kommit inom `confirmWithinMs`,
och en dämpning tio sekunder efter ett tangenttryck läser inte som en följd av
tangenttrycket — den läser som att musiken sjunker av sig självt. Att den också körde
`state.activeAiTabId = tabId` betyder att en kladdflik dessutom tog över styrningen
enligt regel 5, från en riktig AI-flik som kunde ha en tur igång.

Spärren ligger nu i båda ändar, och det är avsiktligt och inte dubbelarbete. Sensorn
håller reda på `providerId` och rör sig inte utan en; workern släpper båda meddelandena
när `providerForTabUrl` ger `null`. Content scripts återinjiceras inte av Chrome vid en
uppdatering — se fällan nedan — så ett gammalt content script lever kvar i öppna flikar
tills de laddas om, och då är det workerns spärr som bär.

**Fallbacken är kvar, men bara i sitt syfte.** Den förutsätter att selektorn är
föråldrad, och det går att fråga: hittas `config.input` på sidan är den inte det. Enter
i en annan ruta på en AI-sajt — döpa om en chatt, ett sökfält, ett anteckningsfält — är
alltså inte längre ett skick, medan en sajt som faktiskt bytt markup fortfarande fångas
av det trubbiga testet. Det är samma kladdflik i sin trängre form, och den var kvar
efter att origin-spärren satt.

`tools/verify-sensor-scope.mjs` kör båda halvorna av det här — sensorn i en vm-kontext
med stubbat DOM, workern mot ett stubbat `chrome.*` — och håller isär de två fall som
måste förbli olika: en missad selektor ska falla tillbaka, ett annat fält ska inte.

### Regel 5 gällde bara åt ena hållet

Rättat 2026-08-14, efter en rapport om att flowet höll ihop med en AI-flik öppen och
föll sönder med två: *"när den andra skrev någonting, då förstördes hela flowet"*.

Regel 5 säger att bara den senast använda AI-fliken styr musiken. Den var byggd på
dämpningssidan — `onRequestEnd` och `noteDomIdle` jämförde mot `activeAiTabId` och
returnerade tidigt — men **inte på återupptagningssidan**. `onRequestStart` och
`noteDomGenerating` satte `activeAiTabId` villkorat och fyrade sedan `onGenerating`
oavsett vem som styrde.

Följden är värre än en missad dämpning, för asymmetrin lämnar tillståndet fel:

```
du läser i flik A, musiken är dämpad
flik B börjar skriva      → onGenerating passerar  → MUSIKEN KOMMER TILLBAKA
flik B blir klar          → onIdle stoppas av regel 5 → ingen dämpning
```

Musiken ligger alltså uppe tills *din* flik gör en hel tur. En signal som bara
fungerar åt ena hållet är inte hälften så bra som en som fungerar åt båda — den är
sämre än ingen, eftersom den lämnar systemet i ett läge det inte kan ta sig ur själv.

Regeln ligger nu i `mayAct()` och gäller varje väg till musiken: nätverkets båda
kanter, stopp-knappens båda kanter, avbrottet, och ångerknappen i `noteUserSent`.
Bokföringen är kvar oberoende av regeln — turen pågår i den fliken oavsett vem som
tittar, och tappar vi den står fliken kvar som genererande för alltid. Det är bara
musiken som är förbehållen den styrande fliken.

**Kallstarten är en egen fälla.** Med en spärr på `activeAiTabId` blir Flow stumt när
fältet är null, och varken `onActivated` eller `onFocusChanged` fyrar för ett tillstånd
som inte ändrat sig — sitter man redan i en AI-flik när webbläsaren startar vet Flow
det inte. Den frestande lösningen är att låta första signalen ta kontrollen. Den ser ut
att fungera och gör fel sak precis när det spelar roll: första signalen kommer lika
gärna från bakgrundsfliken som skriver för sig själv. `adoptFocusedAiTab()` slår därför
upp den fokuserade fliken i stället för att gissa, och att ingen tar över är ett
giltigt utfall — hellre en utebliven dämpning än en som kommer ur en flik användaren
inte tittar på.

### Låst flik — när regel 5 inte räcker

Regel 5 följer fokus, och det är rätt förvalt men fel så fort man arbetar i två
tjänster samtidigt: att klicka över till den andra fliken för att läsa flyttar
styrningen dit. Sedan 2026-08-14 går det därför att **låsa** styrningen till en flik i
popupen.

`pinnedAiTabId` slår `activeAiTabId` i `controllingTab()`, och låsningen håller mot
allt som annars flyttar styrningen: fokusbyten, requests i andra flikar,
stopp-knappar, och skick. Särskilt skick — `noteUserSent` sätter `activeAiTabId` utan
att kräva att fliken är `active`, eftersom ett skick är den starkaste viljeyttring som
finns, och utan en uttrycklig spärr hade ett Enter i den andra fliken kringgått valet.

Väljaren visas så fort en AI-flik är öppen. Tröskeln var först två, med motiveringen
att valet redan är gjort med en enda flik — samma skäl som håller de fem AI-tjänsterna
hopslagna till ett chip i statusrutan. Den motiveringen var fel om just den här
kontrollen, och det märktes direkt: en kontroll som bara finns ibland går inte att
hitta när man behöver den, och den som letar efter den och inte ser den kan inte skilja
"gömd med flit" från "trasig". Skillnaden mot statusrutans chips är att de *beskriver*
ett tillstånd, medan det här är något man ska kunna gå till. `status()` returnerar
dessutom samma lista, så `flowStatus()` i workerns konsol svarar på vilka flikar Flow
faktiskt ser.

Två saker som inte är godtyckliga:

**Låsningen bor i `storage.session`.** Ett flik-id betyder ingenting efter en omstart
av webbläsaren — det pekar då på någon annans flik, eller på ingen — och en låsning som
överlever sitt eget föremål är just den sortens tysta fel som är svårast att förstå.

**Stängs den låsta fliken släpps låsningen.** `forgetTab` gör det, och utan den raden
svarar `controllingTab()` med ett id som aldrig kan matcha: Flow rör aldrig musiken
igen, tyst, utan något i gränssnittet som förklarar varför.

`tools/verify-tab-control.mjs` kör den riktiga workern med två AI-flikar och en
musikflik, och håller isär de fyra fallen: bakgrundsflik rör ingenting, den man sitter i
ger `restore` + `duck`, låsningen vinner över både fokus och skick, och en stängd låst
flik lämnar styrningen brukbar.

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

**Kostnaden är per session — mätt 2026-08-13.** Först isolerades processtarten: `pair`
läser bara en fil och tar 0,10 s, så den self-contained exe:ns uppstart är inte
kostnaden. `smtc` 0,58 s, `list` 2,10 s.

Sedan mättes `list` i två olika maskintillstånd, vilket är det som ger modellen. Med
**en** utenhet hela tiden:

| ljudsessioner | före | efter |
|---|---|---|
| 2 (inget spelar) | 1338 ms | 598 ms |
| 4 (musik igång)  | 2133 ms | 757 ms |

En enda session till kostade ~400 ms i den gamla koden, fördelat på sex pass. Räknar man
bort start och de 250 ms mätningen sover går ekvationen ihop på **~66 ms per session och
pass**, plus en fast kostnad kring 33 ms per enhet. Det är alltså per-session-avläsningarna
som dominerar — inte enheterna, som första gissningen sade. Att maskinen 31 juli hade sex
utenheter förklarar ändå sina 2,4 s: varje enhet bär sin egen sessionslista, så fler
enheter betyder fler sessioner att gå igenom.

Måtten är inte jämförbara över tid, bara inom samma tillstånd — antalet sessioner ändrar
sig med vad som råkar vara öppet. Därför är raderna ovan parvisa körningar minuter isär,
inte siffror hämtade från olika tillfällen.

**Åtgärdat samma dag.** `ListWithPeakAsync` gjorde om hela passet en gång per sampel fast
bara mätarvärdet ändras. Nu görs ett pass, och `MasterPeakValue` läses om på de sessioner
passet redan håller. En omläsning kostar ~5–8 ms mot ~66 ms för att räkna upp sessionen
på nytt, alltså en tiondel — det är hela vinsten, och den växer med antalet sessioner.

Två saker följer med, båda avsiktliga. Sessionsobjektet behålls i stället för mätaren:
NAudios `AudioSessionControl` städar sina gränssnitt i sin finalizer, och en mätare vars
session hunnit samlas in mitt i fönstret hade yttrat sig som enstaka nollor i peak — det
vill säga "inget spelar" om något som spelar. Och allt utom peak kommer nu från passets
början i stället för dess slut. Det är ofarligt för de tre som läser listan: vakten kör
om varje sekund, `Warmed` är redan en sekund gammal, och `DuckAsync` läser volymen
färskt med `GetVolume` i samma ögonblick den dämpar. Listan väljer vem, aldrig vilket
värde.

**Prövat på hårdvara 2026-08-13**, båda binärerna mot varandra i samma maskintillstånd:
2133 → 757 ms med fyra sessioner, 1338 → 598 ms med två. Peak-detektionen är kontrollerad
i samma körning och lever — Spotify rapporteras `Spelar: ja` med peak 0.84 mot den gamlas
0.78, vilket var det som måste bevisas: ett peak-fönster som alltid gav noll hade betytt
att Flow tror att ingenting spelar.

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
3. **användaren** — vinner alltid, och sedan 2026-08-14 flyttar handen mitt i en
   dämpning grunden i stället för att avsluta dämpningen; se
   [Handen flyttar grunden](#handen-flyttar-grunden-inte-dämpningen)

Varken tidsfönstret eller värdejämförelsen räcker ensam. Ett event inom fönstret som
*inte* matchar vårt värde är en äkta användarhandling som råkade ske strax efter vårt
kommando, och den får inte sväljas.

### Dämpningsnivån är en andel, inte ett golv

`duckVolume` är en faktor på den volym som spelar: 0.15 betyder "dämpa till 15 % av
nuvarande volym". Fram till 2026-08-12 var den ett absolut golv, med
`to = Math.min(volume, from)` för att hålla löftet om att aldrig dämpa uppåt.

Den formen förutsätter att `element.volume` är den volym användaren upplever. Det är
den inte hos spelare som lägger en perceptuell kurva mellan sitt eget reglage och
elementet. Uppmätt på open.spotify.com 2026-08-12: reglaget kring 40 % ger
`element.volume` 0.086 — redan under golvet på 0.15. `Math.min` valde då 0.086,
elementet sattes till det värde det redan hade, `affected` räknades upp och
`duckedByUs` sattes. Flow rapporterade en lyckad dämpning som aldrig ägde rum.

Det tysta nollanropet är felets värsta egenskap. Ingen diagnostikpost skrevs, ingen
gren i attributionen nåddes, och statusvyn visade `duckedByUs: true` — den enda
avvikelsen var att `volume` låg *under* den inställda nivån, vilket är omöjligt för en
ramp som går nedåt mot ett golv. Det är också det som gör felet läsbart i efterhand:
ett dämpat element vars volym understiger `duckVolume` kan bara ha dämpats till sitt
eget utgångsvärde.

Som faktor bär formen sitt eget skydd. Faktorn är aldrig över 1, så `Math.min` behövs
inte längre för att aldrig höja, och nivån blir oberoende av var spelarens eget
reglage råkar stå.

**Lagren är eniga sedan 2026-08-14.** Appens `DuckAsync` läste talet som ett absolut
golv i två dygn efter att webblagret bytt form, och bar därför samma tysta nollanrop
mot en nedskruvad skrivbordsspelare: står Spotify på 10 % och golvet är 15 % returnerade
den utan åtgärd, och dämpningen som aldrig ägde rum rapporterades som lyckad. Ju tystare
musiken redan var, desto säkrare uteblev dämpningen.

Två följdändringar hörde till formen och inte till felet. `ReassertAsync` jämförde mot
ett gemensamt `targetVolume` på två ställen — nivån att försvara och nivån att skriva
tillbaka — vilket bara fungerar när alla källor ska till samma tal; med en andel har två
spelare på olika volym olika mål, och kontrollen hade försvarat fel nivå på alla utom
en. Den läser nu `_duckTarget` per process, och parametern är borta ur signaturen
eftersom en gemensam nivå inte längre finns att skicka. Och `DuckAsync` returnerar nu
tidigt för en källa vi redan dämpat: med ett golv var en andra dämpning ofarlig — samma
tal, samma nivå — men en andel räknas på det som spelar, så den hade multiplicerats med
sig själv och krympt musiken ett steg till för varje meddelande. Webblagret har haft
den spärren hela tiden i `if (s.duckedByUs) continue`.

### `resumeMode: "always"` slog upp musiken till max

Rättat 2026-08-14. `restore()` i tappen läste `const target = s.volumeBeforeDuck ?? 1`.

`volumeBeforeDuck` är null för allt Flow inte dämpat — en låt som startade efter
dämpningen, eller ett element där användaren själv tagit över reglaget. I
`respect-manual` spelade det ingen roll, för `if (!s.duckedByUs) continue` hann före.
I `always` fanns ingen sådan spärr, och `?? 1` betydde då **full volym vid varje
skickat meddelande**, på musik användaren kanske hade på 30 %.

Att det är fel syns tydligast mot löftet i [Dämpningsnivån är en andel](#dämpningsnivån-är-en-andel-inte-ett-golv):
Flow höjer aldrig musik över den nivå den själv sänkte den från. Ett värde vi aldrig
mätt kan per definition inte uppfylla det löftet, så `?? 1` var inte en försiktig
gissning utan ett sätt att gå runt regeln.

Inställningen handlar dessutom om **paus**, inte om volym. Popupens hjälptext säger
"oavsett vem som pausade senast", och `resumeAll` är där lägena faktiskt skiljer sig.
Uppgången till 1.0 var aldrig ett designat beteende, bara vad `?? 1` råkade göra när
minnet var tomt.

Utan uppmätt utgångsvärde hoppas elementet nu över, i båda lägena.

**Följden är att lägena sammanfaller i dämpningsläge**, och det är värt att skriva ut,
för det såg först ut att finnas ett undantag. Uppgivningen (`ducking-unsupported`)
släcker `duckedByUs` men behåller `volumeBeforeDuck`, så `always` borde kunna ta
tillbaka en spelare som vann volymstriden. Mätt: nej. Ger tappen upp står volymen redan
på `volumeBeforeDuck` — det var spelarens återskrivningar av just det värdet som fällde
den — och rör spelaren volymen därefter faller händelsen till användar-grenen, som
nollar minnet. Skillnaden mellan lägena lever alltså bara i `resumeAll`.

`tools/verify-restore-target.mjs` kör den riktiga tappen i en vm-kontext mot ett
påhittat `HTMLMediaElement` och **mäter volymen efter rampen**. Mot den gamla koden:
0.30 → 1.00.

### Ljusläget går att välja, och det kräver tre lägen — inte två

Tillagt 2026-08-22. Att följa `prefers-color-scheme` räckte inte: den som vill ha en
mörk popup på ett ljust system hade ingen väg dit. Inställningen `theme` är
`'system' | 'light' | 'dark'` och bor under **Utseende** på inställningssidan.

**Varför tre och inte två.** Ett kryss för "mörkt läge" hade tvingat ett val på den
som inte vill göra ett — och riktlinjerna varnar uttryckligen för att bygga egna
versioner av globala inställningar. Det som gör det här till ett tillägg och inte en
dubblett är att `system` är förvalet: den som inte bryr sig får det operativsystemet
redan bestämt, och stämpeln på `<html>` uteblir helt.

**Mönstret i CSS.** `system` stämplar ingenting, så media-frågan är då det enda som
gäller. Ett uttryckligt val stämplar `data-theme`, och måste vinna åt båda hållen:

```css
:root { color-scheme: light; /* ljus palett */ }

@media (prefers-color-scheme: dark) {
  :root:not([data-theme="light"]) { color-scheme: dark; /* mörk palett */ }
}

:root[data-theme="dark"] { color-scheme: dark; /* mörk palett igen */ }
```

Spärren `:not([data-theme="light"])` är den halva som är lätt att glömma. Utan den
förlorar ett uttryckligt ljust val mot ett mörkt system, och felet syns bara för den
kombinationen — alltså sällan, och aldrig hos den som skrev koden.

**Den mörka paletten står på två ställen, och det går inte att undvika.** CSS har
ingen väg att skriva en uppsättning tokens en gång och använda den både bakom en
media-fråga och bakom en attributväljare. Två kopior glider isär, och en färg som
bara rättas på ett ställe är osynlig tills någon byter läge — då ser felet ut som
"temat är trasigt" i stället för "en rad saknas". `verify-theme-modes.mjs` jämför
därför blocken token för token.

**Ett fel som redan låg i filen.** Greppet i strömbrytaren hade sin enda definition
inuti media-frågan (`.switch .track::after { background: #94a0b8 }`). Så länge lägena
bara följde systemet fungerade det. I samma stund ett manuellt val fanns hade greppet
blivit vitt på vit grund vid "valt ljust på mörkt system". Det är en token nu, och
provet avvisar varje färg som står utanför tokenlagret — undantagen är `#fff` på
fylld indigo (6,3:1 i båda lägena) och svart med alfa, som är skugga och inte färg.

**Uppmätt i webbläsare**, alla fyra kombinationerna: systemet mörkt/ljust × valt
ljust/mörkt. Var och en ger rätt palett, rätt `color-scheme` och rätt `--switch-knob`.

**Vad som inte går att stänga helt:** en ruta med fel palett. `theme-init.js` läser
valet ur `chrome.storage.local` i ett blockerande skript i `<head>`, men storage har
ingen synkron väg. För den som valt ett läge som skiljer sig från systemets är det en
kapplöpning mellan läsningen och första målningen. Priset för att vinna den säkert
vore att hålla sidan osynlig tills lagret svarat, och en blank popup är värre än en
rutas fel färg.

### Popupen har en höjdbudget, och den var överskriden

Omritad 2026-08-22 efter en genomgång mot Apples riktlinjer. Fyra saker höll inte,
och den femte var en följd av att rätta dem.

**Bara mörkt läge.** `theme.css` låste `color-scheme: dark`. Motiveringen var riktig
— utan den ritar Chrome sina egna delar ljusa mitt i en mörk panel — men den löste
fel problem: en popup öppnas ovanpå Chromes eget gränssnitt, så för den som kör ljust
system var Flow en svart rektangel i en ljus webbläsare. `color-scheme: light dark`
ger samma skydd åt båda hållen. Tokenlagret har nu ett komplett ljust set, och varje
kontrastvärde står uträknat i filens huvud.

**Träffytor under golvet.** Strömbrytaren låg på 38×22 och reglagets grepp på 14 px.
Golvet för skrivbord är 28×28, absolut minimum 20×20. Nu 44×26 respektive 20 px.

**Fast bredd och fasta pixlar.** `width: 300px` med `font-size: 13px` kapade innehållet
när någon höjde Chromes minsta teckenstorlek. Bredden är min/max och typografin i rem,
så popupen växer med texten i stället.

**Spärrade versaler.** `.eyebrow` var 10,5 px versaler med 0,07 em spärr — den minsta
texten i gränssnittet satt i den svåraste formen. `.glabel` är meningsversal med kolon.

**Och så höjden.** Chrome ger popupen 600 px och rullar allt därutöver. Den gamla
layouten låg på 590 px *med två öppna AI-flikar*, och den lodräta flikväljaren växte
39 px per ytterligare flik — vid tre rullade den. Att bara rätta träffytorna gjorde
det värre: 775 px. Höjden togs därför på tre ställen:

| ändring | vinst | varför den är rätt oavsett höjd |
|---|---|---|
| väljaren blev en rullgardin | −115 px | höjden blir *förutsägbar*, inte bara lägre — samma popup varje dag |
| statusraden tog över hjälptexterna | −64 px | de fyra texterna beskrev kontroller som stod en centimeter längre ner |
| `resumeMode` flyttade till inställningssidan | −74 px | den sätts en gång; en sådan sak ska inte betala hyra på den dagliga ytan |

Uppmätt efter, i en webbläsare med tokenlagret inbakat: **445 px** i viloläge, 360 i
pausläge, **505 px** i det högsta tillståndet (blockerad, med varning och åtgärdsknapp).
95 px marginal till taket i värsta fall.

**Statusraden är en tillståndsmaskin nu**, inte en mening som läser upp inställningarna.
Den är tyst när den inte har något eget att säga — och talar bara om det som *inte* går
att läsa ur kontrollerna: att Flow håller en dämpning just nu, eller att den inte
kommer åt fliken. Det senare har en «Ge åtkomst»-knapp; en varning utan utväg är en
återvändsgränd. Rutan är `role="status"` med `aria-live="polite"`, vilket den inte var.

**Tjänstechippet visar vem som styr**, inte hur många som är insläppta. Den gamla
siffran («5 AI-tjänster») ändrade sig aldrig, eftersom alla ligger i manifestet från
installation. Chipet bär tjänstens märkesfärg i en variant som klarar 4,5:1 mot båda
grunderna — märkenas egna toner gör inte det, Anthropics lera ger 3,1:1 mot vitt.
Färgen bär ingenting ensam: namnet står bredvid, och chipet har samma form oavsett
tjänst.

**Vad som INTE är mätt:** hur det ser ut i en riktig popup. Mätvärdena ovan kommer ur
en webbläsare med `theme.css` inbakad i `popup.html`, eftersom förhandsvisningen läser
relativa sökvägar ur en `data:`-URL och annars renderar popupen ostilad. Layouten är
alltså uppmätt, utseendet är sett — men inte i Chromes egen popup-ram.

### Cowork ärvde claudes nätverkssignal och dämpade mitt i svaret

Rättat 2026-08-22, efter en rapport från en riktig session: musiken startade som den
skulle vid skicket, men dämpades sedan medan stopp-knappen fortfarande stod kvar.

Cowork ligger på `claude.ai/cowork/cse_…`, och claudes `*://claude.ai/*` matchar det.
Utan egen post ärvde Cowork alltså claudes `network`-mönster —
`chat_conversations/*/completion` — som Cowork aldrig går genom.

Följden blev inte tystnad, vilket hade varit det uppenbara felet. Den blev värre:
DOM-skicket startade musiken, och tio sekunder senare löste ångern i `noteUserSent` ut,
eftersom ingen request bekräftat skicket. `dom-send-rollback` → `onIdle` → dämpning,
mitt i ett svar som fortfarande skrevs.

Det är samma fälla som Claude Code redan hade, och koden beskrev den redan i
kommentaren till `confirmWithinMs`: *"ångerknappen nedan hade då alltid löst ut — tio
sekunder in i ett svar som fortfarande skrevs."* Vad som saknades var inte insikten
utan en post för ytan.

Rättelsen är därför en registerpost och ingen kod: `cowork` före `claude`,
`completion: "dom"`, `confirmWithinMs: 0`, och claudes egna DOM-selektorer — som
mätningen visade träffar även här.

**Invarianten som fångar klassen fanns redan.** `verify-provider-patterns.mjs` provar
att `completion: "dom"` alltid följs av `confirmWithinMs: 0`, med exakt den här
motiveringen. Den skyddade inte Cowork, för Cowork hade ingen post — den föll igenom
till `claude`, som har nätverkssignal och därför inte omfattas. Lärdomen är att ett
prov över registrets poster inte säger något om en yta som saknas ur registret.

**Vad som inte är avgjort:** transporten. Att `chrome.webRequest` inte ser strömmen är
en slutsats av att ångern löste ut, inte en avläsning. Om det är WebSocket som i Claude
Code är oprövat, och `verified` i registret säger det rakt ut i stället för att gissa.
Det spelar ingen roll för rättelsen — tier 2 är rätt oavsett vilken osynlig transport
det är — men det ska inte stå som mätt.

### Att slå av Flow lämnade dämpningen kvar

Rättat 2026-08-21. `restore()` börjar med `if (!s.enabled) return []`, och ingenting
lyssnade på att inställningen ändrades — `case 'settings'` sparade bara värdet. Slog
man av Flow medan musiken stod på dämpningsnivån blev den kvar där: Flow fick inte
längre röra den, och svepet som hade räddat den körs bara vid laddning.

Vägen tillbaka var att slå på Flow igen och skicka ett meddelande, eller att skruva
upp volymen för hand. Det är samma upplevelse som kostade felsökningsrundor
2026-08-15 och som motiverade svepet — musiken nere från förra försöket — fast med
en annan ingång.

Felet syns inte i något gränssnitt. Popupen rapporterar avstängt, statusen är riktig,
allt ser lyckat ut. Musiken är bara fortfarande nere.

`releaseAll()` körs nu på **flanken på → av**, från båda vägarna som leder dit:
`case 'settings'` och kortkommandot `toggle-enabled`. Två saker är värda att skriva ut:

**Varför inte återanvända `restore()`.** Den frågar efter `resumeMode`, och `always`
hade tagit tillbaka även musik användaren pausat själv. Att stänga av Flow är städning
av vårt eget, inte en handling Flow utför på användarens musik — samma skäl som
[svepet](#tappen-överlever-en-omladdning-bron-gör-det-inte) har för att hårdkoda
`respect-manual`. Det gör också att avstängningen aldrig kan bli den väg som går runt
regel 1.

**Varför flanken och inte sluttillståndet.** `if (!after.enabled)` hade varit grönt på
det uppenbara provet och fel i praktiken: varje sparande medan Flow är avstängd hade
kört släppvägen, och ett sparande under en pågående dämpning hade tagit tillbaka
musiken mitt i den. Villkoret läser därför `before.enabled && !after.enabled`.

`tools/verify-release-on-disable.mjs` kör den riktiga workern mot ett stubbat `chrome.*`
med en flik bokförd i `duckedTabs` och läser **vilka kommandon som gick ut till fliken**,
inte vad workern svarade popupen. Mot den gamla koden: fem fel, inget kommando skickat.
Provet mäter också de tre fall som inte får släppa — en orelaterad patch, ett påslag,
och ett sparande på en redan avstängd Flow med något bokfört. Det sista fallet är
skälet till att de andra betyder något: utan bokföringen hade det blivit grönt av att
det inte fanns något att släppa i stället för av att flanken lästes.

### Handen flyttar grunden, inte dämpningen

Ändrat 2026-08-14, efter en rapport om att en höjning mitt i en session inte betedde
sig som en höjning: *"om jag höjer volymen under en session ska det fortsatt
höja/dämpa som vanligt"*.

Fram till dess nollade varje användarändring `volumeBeforeDuck` och släckte
`duckedByUs`. Det var regel 1 läst som att handen avslutar Flows ärende med
elementet — vilket är rätt för en paus, men fel för volymen, eftersom volymen inte är
ett tillstånd utan ett **förhållande**: dämpningen är en andel av en grund, och
handen rör bara den ena av de två.

Följden var att den enda gång man faktiskt vill röra reglaget — musiken är för svag
mitt under en AI-tur — kostade en både grunden och dämpningen:

| | gammalt | nytt |
|---|---|---|
| nivån man drog till | står kvar efter turen, som ny grund | den dämpade nivån, precis som innan man drog |
| efter turen | musiken stannar på den dämpade nivån | musiken går upp till grunden handen pekade ut |
| nästa dämpning | 15 % av den redan dämpade nivån | 15 % av den nya grunden |

Sista raden är den som gör felet hörbart över en hel session. Mätt i
`tools/verify-duck-rebase.mjs`: grund 0.40, dämpat till 0.06, handen drar till 0.12 —
andra dämpningen landade på **0.018** mot 0.120. Musiken kröp nedåt för varje
meddelande, och varje enskilt steg såg korrekt ut.

Ombaseringen räknar `volumeBeforeDuck = v / duckFactor`, klippt till 1. Att faktorn
sparas undan vid dämpningen och inte härleds ur förhållandet mellan `v` och `expected`
spelar roll i exakt ett fall: griper handen in **mitt i** nedrampningen är `expected`
ett mellanläge som aldrig var ett dämpningsmål, och grunden hade räknats mot ett tal
utan betydelse.

Vi skriver aldrig tillbaka. Nivån är användarens — det enda som ändras är vad Flow
tror att den betyder. Det är också varför ombaseringen inte kan starta ett nytt
volymkrig: efter den gäller `expected == duckFactor * volumeBeforeDuck` igen, alltså
precis den invariant återdämpningen försvarar.

**Tre fall faller igenom med flit.**

- **Faktorn 0.** Tystnad bär inget förhållande att bevara — varje tal delat med noll är
  inte en grund. Handen tar över som förut. Sedan reglaget bottnar på 1 % går faktorn
  inte längre att nå därifrån, men fallet står kvar: en sparad nolla från en äldre
  version kan fortfarande nå hit.
- **Spelaren.** En spelare som skriver tillbaka sitt eget värde träffar
  återdämpningsgrenen och returnerar före ombaseringen. Utan den ordningen hade
  volymkriget vunnits på walkover och `ducking-unsupported` aldrig kunnat inträffa —
  det är den viktigaste regressionsvakten i testet.
- **Rampen upp.** Där är turen över och Flow på väg bort, så det finns ingen dämpning
  att ombasera. Handen vinner rakt av, och rampen avbryts i stället för att skriva
  över de sista 400 ms. Det senare var trasigt även före den här ändringen: `restore`
  fadade vidare till sitt mål oavsett vad användaren gjorde under uppgången.

Sänkning är samma regel. Symmetrin är inte en bekvämlighet — den är påståendet: det
är förhållandet som står still och grunden som flyttar, oavsett åt vilket håll.

**Lägena påverkas.** `respect-manual` hoppar över element där `duckedByUs` är släckt,
och en höjning släcker den inte längre. Läget handlar fortfarande om **paus** — det
är där `resumeAll` skiljer sig, se ovan — men för volymen betyder ändringen att en
höjning mitt i turen inte längre är ett sätt att be Flow hålla sig borta. Det är
avsikten: att be Flow hålla sig borta gör man med reglaget i popupen eller genom att
stänga av, inte genom att råka röra volymen.

#### Ägarskapet till en dämpning kan inte läsas ur `duckedByUs`

**Regeln:** släppet av reglaget ska lämna kvar den nivå man just lyssnat sig fram till
om en AI-tur äger dämpningen, och ta bort den helt om previewen själv gjorde den. Vem
som äger står i `duckedByTurn` — aldrig i `duckedByUs`, som sätts av båda.

Skillnaden lever i uppgångens 800 ms. `preview-end` rampar upp och nollar sina flaggor
först när rampen är klar, så en andra dragning som börjar inne i det fönstret läste
`duckedByUs` som sann, trodde att en tur ägde dämpningen och lämnade musiken nere. Att
prova flera nivåer i rad är precis vad reglaget finns för, så fönstret träffades varje
gång någon faktiskt använde det.

Ägarskapet bokförs därför per element i `previewPrev`, en ögonblicksbild tagen av
dragningens FÖRSTA preview. Popupen kan inte hålla den sanningen åt oss: den läser en
statusbild när den öppnas, och den bilden är antingen inte klar än eller beskriver ett
element som hunnit ändra sig. Två fel följde av att den ändå försökte — hann handen före
svaret skickades ingenting alls, och en dämpning som en tidigare preview lämnat kvar
låste läget för varje ny popup.

Prövat i riktig Chromium 2026-08-20 med `tools/probe-slider-live.mjs`, med riktig mus,
riktig popup och musikfliken i bakgrunden med Chromes timerstrypning på:

| | |
|---|---|
| fyra dragningar i rad, var och en påbörjad 250 ms in i föregående uppgång | musiken tillbaka på 0.800 |
| samma dragning mitt i en tur, släppt på 40 % | musiken står kvar på 0.320, och turens `restore` tar den till 0.800 |

Det svarar på frågan de stubbade proven inte kunde: att det håller också när tiden är
riktig och rutorna kommer när de kommer.

#### Appen ser bara en bråkdel av rörelserna

Webblagret har `volumechange` och ser varje rörelse. Appen har ingenting att
prenumerera på: `ReassertAsync` är det enda som läser av volymen, den startar efter
dämpningen och är slut efter drygt en sekund. En höjning två minuter in i en tur
passerade alltså helt obemärkt, och `RestoreAsync` fadade tillbaka till talet den mätte
vid dämpningen — rakt över det användaren just ställt in.

Därför läser `RestoreAsync` av volymen innan den rampar, och jämför mot `_duckTarget`
i stället för att lita på sitt minne. Står källan någon annanstans än där vi lämnade
den har någon rört reglaget, och grunden flyttar med rörelsen. Det är samma regel som
i tappen, härledd ur två avläsningar i stället för ur en händelse.

`_duckTarget` finns för att en avläsning ensam inte går att tolka: ett tal säger
ingenting om huruvida källan står kvar där vi lämnade den. Ombaseringen skriver om
båda talen i samma andetag, annars skalas samma rörelse en gång till — först i
återdämpningsloopen, sedan i `RestoreAsync`.

Risken i den här riktningen — att en spelare, och inte en hand, flyttar grunden uppåt —
står under [När spelaren lägger tillbaka sitt eget värde](#när-spelaren-lägger-tillbaka-sitt-eget-värde).

**Uppmätt i appen 2026-08-15**, mot en genererad kontinuerlig ton i en egen process:

| Prov | Utfall |
|---|---|
| Nedskruvad spelare dämpas alls — `duck <pid> 0.15` mot en källa på 10 % | 10 % → **1,5 %**. Samma anrop mot binären utan `fd88f37` lämnade den på 10 % |
| Höjning mitt i turen ger uppgång till den nya grunden | 60 % → dämpad 9 % → handen drar till 40 % → **tillbaka till 100 %**, med rätt loggrad. 0,60 × (0,40 / 0,09) = 2,67, kapat till 1,0 |
| Tyst logg under en tur där ingen rört ett reglage, passiv spelare | tom logg, tillbaka till exakt 60 % |
| Tyst logg när **spelaren** skriver tillbaka sitt eget värde | tom logg, tre varv av tre — men först efter rättelsen nedan |

Den första raden är ett riktigt A/B: två binärer, samma maskintillstånd, minuter isär.

Mätt mot en ton och inte mot Spotify, av två skäl som båda hör till maskinen och inte
till koden. Spotify spelar här via Connect och har ingen egen WASAPI-session att dämpa,
och en ringsignal med tystnader flappar mot `SilenceThreshold`. Tonen ligger stabilt
160 gånger över tröskeln.

Handen härmas av `tools/vol.ps1`, som skriver genom `ISimpleAudioVolume` med nollad
event-context — samma väg som mixern, så appen ser en volym den inte satt själv. Utan
verktyget går raderna ovan inte att upprepa: en hand går inte att schemalägga, och
rörelsen måste ske i ett fönster på några sekunder mitt i en tur.

Två fällor i själva mätandet, båda dyrköpta. Appens diagnosrader går till **stderr**, så
en körning som bara fångar stdout ser tyst ut även när den har något att säga. Och tiden
går inte att räkna på: den self-contained exe:n behöver ett par sekunder innan
dämpningen ens börjar, så en hand som flyttar reglaget efter klockan landar mitt i
dämpningens fade och mäts som utgångsläge i stället för som en rörelse. Synka mot
appens egen rad `Återställer om 5 s...` i stället.

#### Spelaren som lade tillbaka sitt eget värde lästes som en hand

Sista provet föll först, tre gånger av tre, med `flow-probe fight` som motpart:

```
fight håller pid 25004 på 60 %   demo dämpar till 9 %
-> nivån flyttad under turen — tillbaka till 100 % i stället
```

Ingen hand rörde någonting, och rampen gick mot en volym **högre** än den musiken
började på. Att slutvolymen ändå blev 60 % berodde bara på att motparten fortsatte
skriva; slutar spelaren skriva står uppgången kvar.

Felet var en asymmetri mellan två avläsningar av samma sak. Återdämpningsloopen skiljer
hand från spelare genom att jämföra mot `before` — står källan på sin egen gamla volym
är det spelaren som bråkar. `RestoreAsync` gjorde aldrig den jämförelsen; den frågade
bara om källan flyttat sig från `target`, vilket en spelare som lägger tillbaka sitt
gamla värde uppfyller varje gång. Loopen kunde ha fällt fallet men hinner ta slut efter
drygt en sekund, och efter den fanns ingen diskriminering alls kvar.

`RestoreAsync` kräver nu att källan står långt från **båda** talen. Det är inte en
dubblett av loopen — det är samma regel på det enda ställe som är kvar när loopen är
över.

### Ramperna mäts i dB i båda lagren

Uppgången lät som ett påslag och inte som en fade — påpekat 2026-08-13, och två fel
låg bakom.

**Kurvan.** `element.volume` och `ISimpleAudioVolume` tar amplitud, men örat hör
logaritmiskt. Webblagret interpolerar därför i dB (`gainAt`), medan appens `FadeAsync`
låg kvar i rak amplitud. Rakt i amplitud lägger nästan hela den upplevda förändringen i
rampens första ögonblick, och det hörs mest på vägen upp: musiken tycks slås på och
kryper sedan sista biten. Samma fade lät alltså olika beroende på om musiken spelade i
en flik eller i en app. Appen använder nu samma exponentialkurva med samma smoothstep
och samma golv på −80 dB.

**Längden.** `fadeInMs` gick från 450 till 800 ms. Asymmetrin mot nedgångens 900 ms är
fortfarande avsiktlig, men mindre: örat märker att ljud *kommer* långt tidigare än att
ljud försvinner, så en uppgång behöver nästan lika lång tid för att uppfattas som
lika mjuk.

**Fällan som gjorde ändringen osynlig.** `fadeInMs` går inte att ställa in i något
gränssnitt, men `settings`-patchen skrev tillbaka hela det DEFAULTS-fyllda objektet.
Första knapptrycket i popupen frös alltså en kopia av ramplängderna i
`chrome.storage.local`, och därefter vann kopian över koden för alltid. Ett tyst
nollanrop av samma sort som golvet ovan: allt rapporterar lyckat, musiken beter sig
bara som förut. `CODE_OWNED` i service workern rensar de nycklarna både vid läsning —
så gamla installationer tinar utan migrering — och före skrivning.
`tools/verify-settings-persistence.mjs` kör den riktiga workern mot ett stubbat
`chrome.*` och faller om någon av dem hamnar i lagret igen.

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

**Lagren är inte längre eniga, och priset steg 2026-08-14.** Appens `ReassertAsync` gör
fortfarande det rent värdebaserade testet — se
[`protocol.md`](protocol.md#fallbacken-när-dämpningen-inte-biter). En skrivbordsspelare
som beter sig som YouTube skulle alltså läsas som användarens hand där. Ingen mätning
säger att någon gör det, och `flow-probe fight` kan inte visa det eftersom motparten
håller processen på just dess *gamla* volym. Antagandet är därmed känt otillräckligt i
ett lager och oprövat i det andra.

Det som ändrades är följden av att gissa fel. Förut släpptes en felläst källa bara — vi
rörde den inte mer, och musiken stod kvar där spelaren ville. Nu ombaseras den, och en
spelare som hoppar tillbaka till sitt eget minne långt över dämpningsnivån flyttar
grunden uppåt: `before * now/target` med ett stort `now` klipps till 1.0, och då kommer
musiken tillbaka **högre** än den var när turen började. Det bryter mot löftet i
[Dämpningsnivån är en andel](#dämpningsnivån-är-en-andel-inte-ett-golv), och det är
priset för att handen ska kunna flytta grunden i den riktning användaren faktiskt bad om.

Tempotestet som skiljer hand från spelare i webblagret går inte att flytta hit rakt av.
Det bygger på att ett finger på reglaget ger händelser tiotals millisekunder isär medan
en spelare landar på samma tal varje gång — och appen har inga händelser, bara
avläsningar med 400 ms i återdämpningsloopen och ~1 s i vakten. På den takten ser en
dragrörelse som hunnit ta slut likadan ut som en spelares enda skrivning. Skillnaden
kräver alltså att en spelare av den sorten först mäts upp, inte att koden gissar bättre.

Det som gör risken hanterbar under tiden är att den hörs och loggas: `grunden flyttas
till N %` i serverloggen, utan att någon rört ett reglage, är hela fyndet. Står det där
är svaret att ge appen samma klättringstest som webblagret — med en uppmätt motpart att
skriva det mot.

Lägen: **A) Respektera manuell paus** (default, vi rör bara det vi själva dämpat) och
**B) Alltid återuppta**.

### Den som sänker volymen förstör sökningen efter sig själv

**Regeln:** `broadcast` letar upp mottagare med `tabs.query({ audible: true })`. Varje
kommando som gör en flik tystare kan därför göra den omöjlig att hitta för det kommando
som ska höja den igen. Den som sänker måste bokföra sina flikar, och den som höjer måste
adressera dem uttryckligen genom `alsoTabs` — aldrig bara söka på nytt.

Tre kommandon har haft felet, och de upptäcktes ett i taget över två veckor:

| Kommando | Upptäckt | Hur det såg ut |
|---|---|---|
| `pause` | först | musiken stannade när svaret blev klart och kom aldrig tillbaka |
| `preview` | 2026-08-15 | reglaget "dämpa till" lämnade musiken där man drog den |
| `duck` | 2026-08-15 | oupptäckt i drift — hittad genom att leta efter samma form |
| `preview` igen, i samma drag | 2026-08-20 | musiken följde inte med reglaget tillbaka upp |

Att `duck` bar felet ohört betyder inte att det var ofarligt: en tillräckligt djup
dämpning bryter produktens hela löfte, och hur djupt är en inställning användaren själv
väljer. Det stod som en förutsägelse här — "samma fälla väntar dämpningen den dag
`duckVolume` får vara 0" — och förutsägelsen hade redan slagit in utan att någon märkt
det, eftersom reglaget går till 0.

`tools/verify-quiet-tab-reach.mjs` kör den riktiga service workern mot ett stubbat
`chrome.*` där flikens `audible` följer dess volym. Negativprov fäller fyra kontroller:
`preview-end` och `restore` når aldrig fram, och volymen står kvar på 0.00 respektive
0.02. Verifierat för hand 2026-08-15: dra reglaget hela vägen till 0 och släpp — musiken
kommer tillbaka.

**Felet överlevde tre rättelser, och det är metodfelet som är värt att minnas.** De två
prov som skrevs för att fånga det stubbade båda bort just det lager felet bodde i: det
ena körde tappen utan worker, det andra popupen utan worker. Ett fel kan inte fångas av
ett prov som ersätter platsen där det bor med en stubb som alltid lyckas. Det blev
möjligt att halvera först när previewvägen gick att köra från workerns konsol —
`flowPreview` och `flowPreviewEnd` finns för det.

#### Pausläget måste minnas sina flikar

Dämpningen kan fråga Chrome vem den ska prata med varje gång: en nedskruvad flik låter
fortfarande, och `tabs.query({ audible: true })` hittar den lika bra på väg upp som på
väg ner — så länge den inte dragits under tröskeln, vilket är regeln ovan. Pausen har
inte ens den marginalen. En pausad flik är inte `audible` alls, så `resume` gick till en
lista som pausen just tömt — musiken stannade när svaret blev klart och kom aldrig
tillbaka.

Felet gick inte att läsa av förrän desktop-lagret slutade störa: före `e1eee26` dämpade
appen även när läget var "pausa", så en körning i pausläge blandade två lager och sade
ingenting entydigt om vilket av dem som svek.

Pausläget bokför därför flikarna själv, i `storage.session`, och bara de som hade något
att pausa — en flik som redan stod stilla är inte vår att starta. Listan slås upp på
nytt vid `resume` i stället för att lita på det sparade: fliken kan ha stängts, och
`url` fylls i bara för origins vi har host permission till. Den rensas oavsett utfall,
av samma skäl som appens `_pausedByUs`.

#### Previewen tappar sitt eget element mitt i dragningen

Fjärde fallet, och det första som slår till **inne i** en enda dragning i stället för
mellan två kommandon. Reglaget går till 0, och 0 betyder tystnad. Stannar handen till i
botten — vilket den gör, det är hela poängen med att lyssna sig fram till en nivå —
tappas elementet i två lager samtidigt, och musiken följer inte med tillbaka upp hur
långt man än drar. Först vid släppet kommer den tillbaka, eftersom `preview-end`
adresserar sina flikar ur bokföringen.

Uppmätt i riktig Chromium 2026-08-20 med `tools/probe-slider-live.mjs`:

| | |
|---|---|
| `preview(0)` | `affected: 1`, volymen 0 |
| `preview(0.5)` direkt efter | **`affected: 0`**, volymen kvar på 0 — kommandot går fram, tappen tar det inte |
| `audible` efter 1 s på noll | fortfarande `true` |
| `audible` efter 2 s på noll | `false` — och då svarar `broadcast` med tom lista |
| `audible` vid volym 0.004 | `true` — flaggan slår om vid **exakt** noll, inte vid en tröskel |

Sista raden är den som avgjorde vad som gjordes åt saken. Fällan är en nollfälla och
inte en tröskelfälla, alltså räcker det att reglaget inte når noll: **det bottnar på
1 %**, vilket på en normal volym är ~0.008 och därmed på rätt sida om båda lagren. Att
0 dessutom är en dålig inställning gjorde valet enkelt — 0 är inte en dämpning utan
tystnad, och tystnad har Flow redan en kontroll för. Pausläget gör det spelaren
förväntar sig i stället för att låta den spela vidare för döva öron, och popupens
hjälptext säger det på plats när man bottnar.

Golvet ligger i `persistSettings` **och** i `getSettings`, inte bara på `<input min>`:
en sparad nolla från en äldre version är annars kvar som dämpningsnivå för en tur, och
en tur som dämpar till noll tappar sin egen flik på samma sätt. Rättelserna nedan står
kvar ändå. Golvet stänger vägen in i fällan; de tar bort klassen, och `preview(0)` går
fortfarande att nå från konsolen och från kod som inte är reglaget.

De två raderna i mitten är två olika fel med samma symtom. Det ena är tappens eget
urval: `preview` valde sina element med `isPlaying`, som kräver volym över noll — och
previewen är det enda i Flow som med flit sätter volymen till noll. Den gjorde alltså
sitt eget element osynligt för sig själv. `heldByPreview` finns för det: ett element som
en pågående dragning redan tagit räknas som spelande oavsett volym, och fönstret är
exakt dragningens längd eftersom `previewPrev` sätts av första previewen och nollas av
släppet. Första previewen väljer fortfarande bara det som faktiskt låter — det är där
urvalet hör hemma.

Det andra är regeln ovan, en gång till: `preview` bokförde sina flikar men skickade sitt
nästa kommando utan `alsoTabs`. Bokföringen fanns för släppets skull, och att den
behövdes redan av nästa preview i samma drag såg ingen, eftersom Chromes eftersläpning
på `audible` döljer felet i drygt en sekund. Det är den eftersläpningen som gör fallet
svårt att träffa för hand: en snabb dragning genom botten klarar sig, en dragning som
stannar till gör det inte.

### Tappen överlever en omladdning, bron gör det inte

**Regeln:** en omladdning av tillägget tömmer workerns minne men inte flikens. Allt
som ska tas tillbaka efter en omladdning måste därför begäras av workern vid start —
värdet att gå tillbaka till finns kvar, men ingen frågar efter det av sig själv.

Uppmätt i riktig Chromium 2026-08-20 med `tools/probe-extension-reload.mjs`, med
musiken dämpad från 0.80 till 0.12 när tillägget laddades om:

| | |
|---|---|
| `media-tap.js` (MAIN world) | **lever kvar**, med `volumeBeforeDuck` 0.80 och `duckedByUs` true |
| `music-agent.js` (isolerad värld) | föräldralös — `Could not establish connection` |
| ny injicering av bron | **fungerar**, och tappen svarar med sitt gamla tillstånd |
| `chrome.storage.session` | **tömd** av omladdningen; `chrome.storage.local` står kvar |

Skillnaden mellan de två världarna är hela förklaringen: MAIN world är sidans egen
JS-värld och har ingen extension-kontext att ogiltigförklara, så tappen fortsätter
köra som vilken sidkod som helst. Den isolerade världen dör med tillägget.

**README påstod till 2026-08-20 motsatsen** — att den nya tappen är tom och att
musiken därför inte kunde komma tillbaka — och drog slutsatsen att man måste ladda om
musikfliken varje gång man laddar om tillägget. Påståendet var resonerat, inte mätt,
och det kostade dyrt: hela felsökningsrundan 2026-08-15 utgick från att musiken nere
från förra försöket var normalt och oundvikligt, så varje rättelse såg verkningslös ut
oavsett vad den gjorde.

Det som faktiskt saknades var någon som bad om en `restore`. Turen som dämpade tog
aldrig slut — sensorn som skulle rapportera att svaret var klart dog med sin
extension-kontext, och workern som skulle skicka kommandot startade med tomt minne.

`recoverAfterReload()` i workern gör det numera vid varje laddning: injicerar bron på
nytt i varje flik vi får röra och skickar `restore` och `resume`, båda med
`respect-manual` så att tappen bara rör det Flow själv tagit. Svepet kan inte gå på
`audible` — en flik dämpad till noll låter inte, och en pausad flik låter aldrig — och
det frågar inte efter `enabled`: att städa upp sitt eget är inte en handling Flow
utför på användarens musik.

Att svepet ska ske en gång per **laddning** och inte per **uppvaknande** hänger på
markören `flow/booted` i `storage.session`, och därmed på mätningen ovan: den
lagringen töms av en omladdning men överlever sömn. `chrome.runtime.onInstalled` vore
det uppenbara alternativet och fyrar mycket riktigt med `reason: "update"` vid en
omladdning, men skälet att svepa är inte att ett installationsskäl inträffat — det är
att minnet är tomt medan sidorna fortsatte spela. Markören säger exakt det.

`tools/verify-reload-recovery.mjs` kör den riktiga workern mot stubbade flikar och
fäller sex kontroller utan rättelsen. `tools/probe-extension-reload.mjs` kör hela
kedjan i en riktig Chromium: dämpa, ladda om, och musiken går tillbaka till 0.80 utan
att någon injicerar eller ber om det.

**Desktop-lagret har kvar samma fälla.** Appen bokför volymen-innan-dämpning per
process och tar tillbaka den åt vilken anslutning som helst, men ingenting återställer
när den sista anslutningen dör — och vid workerstart är socketen ännu inte uppe, så
svepet kan inte skicka dit. Kedjan är avstängd i registret på utvecklingsmaskinen och
felet är därför inte mätt där. Rättelsen hör ihop med att `desktopRestore` behöver ett
"när anslutningen är uppe"-läge, inte med svepet.

### Spotify Connect gör två sessioner av en uppspelning

Uppmätt 2026-08-13, med musik på `open.spotify.com` och skrivbordsappen öppen men tyst.
SMTC visar då **två** sessioner för samma låt:

```
SpotifyAB.SpotifyMusic_zpdnekdr.   Playing   Paus: ja   pid 28628
Chrome                             Playing   Paus: ja   webbläsare   <- aktuell
```

Skrivbordsappen påstår `Playing` utan att låta. WASAPI säger sanningen om samma process:
`Peak 0.0000`, `Spelar: nej`. Lagren är alltså oense om vad "spelar" betyder, och det är
Connect som speglar tillståndet till appen som inte har ljudet.

**Dämpningen berörs inte.** `DuckPlayingAsync` filtrerar på `IsPlaying`, och peak är noll,
så spegelsessionen hoppas över.

**Pausen ser den däremot**, för `PauseAsync` läser `PlaybackStatus` och inte peak, och en
spegelsession är ingen webbläsare — uteslutningen kan inte fånga den. Det såg ut som ett
hål: två lager som pausar samma uppspelning, appen via Connect och tillägget via
elementet i fliken.

**Prövat skarpt 2026-08-13, och det håller.** En hel tur i pausläge med Connect igång:
musiken pausas rent och kommer tillbaka rent, ingen studs och ingen utebliven återstart.
Skyddet ligger i att båda lagren bara rör sitt eget — `_pausedByUs` respektive
`pausedTabs` — så en dubbel paus är idempotent och en dubbel återstart likaså. Att det
var idempotensen och inte uteslutningen som bar är värt att veta den dag någon frestas
att förenkla någondera.

**Appens paus av spegeln är ett tyst nollanrop, uppmätt 2026-08-15.** Med musiken i
webbappen och skrivbordsappen öppen men utan egen WASAPI-session svarade `TryPauseAsync`
**sant** på `Spotify.exe` — appen bokförde en paus i `_pausedByUs` — medan ingenting
pausades: alla tre sessionerna stod kvar på `Playing` och Chrome-ljudet fortsatte på
peak 0.48. Att turen 13 augusti "pausade rent" var alltså tillägget som pausade fliken,
inte appen som pausade spegeln.

Felbokföringen städar sig själv, och av ett skäl som inte skrevs för den. `ResumeAsync`
kräver `IsPlayEnabled`, och en session som aldrig slutade spela har den falsk — så
`återupptog 0 spelare`, ingen falsk återstart. Regel 1-spärren mot användarens egen
hand fångar även en paus vi trodde vi ägde.

### `_crx_`-grenen är prövad, och den bär inget eget fall

Uppmätt 2026-08-15, Spotify startad från sin installerade Chrome-app och spelande:

```
Chrome._crx_pjibgdaldikeohf.UserData.Profile1   Playing   Paus: ja   webbläsare
chrome  pid 29888   100 %   peak 0.0999   Spelar: ja   (webbläsare — styrs av extensionen)
```

Båda lagren utesluter alltså samma uppspelning, oberoende av varandra.

Försöket 2026-08-13 gav fel form därför att appen fanns i **`Profile 1`** och den öppna
profilen var en annan. En flik ger AppId exakt `Chrome`, utan punkt, och fångas bara av
processnamnsgrenen (`BrowserProcesses`, `OrdinalIgnoreCase`). Profilen står med i AppId:t,
så samma app i två profiler ger två olika AppId.

**Varje gren bär sitt eget fall.** Det såg först ut som att `_crx_` var en dubblett av
`Chrome.` — båda fäller den installerade appen. Sedan slutade App-ID-kolumnen trunkera,
och en fjärde form kom fram i samma körning:

| form | uppmätt | vad som fäller den |
|---|---|---|
| `Chrome` | 2026-08-13 | processnamnet — och **bara** det |
| `Chrome.M4WSXW6FALTLTS4WFZVE6NQWIQ` | 2026-08-15 | `StartsWith("Chrome.")` — och **bara** det |
| `Chrome._crx_<id>.UserData.<profil>` | 2026-08-15 | `_crx_` först, men `Chrome.` räcker |
| `MSEdge.…` | aldrig | `StartsWith("MSEdge.")` — oprövad |

Den hashade formen är en **flik i en icke-Default-profil**: Chrome ger sina fönster ett
profilberoende AppId, och bara Default-profilen får det nakna `Chrome`. Att hashen
motsvarar profilen är läsningen, inte mätningen — det mätta är formen och att varken
processnamnet eller `_crx_` ser den.

Slutsatsen "flik ger `Chrome`" från 2026-08-13 gäller alltså bara den profil den mättes i.
`_crx_` är den enda gren som ännu inte bär ett eget mätt fall; den står kvar för
`Chromium._crx_…` och sina släktingar, som är påhittade tills någon mätt dem.

**`_crx_`-id:t är inte tilläggets id.** Mappen heter `_crx_pjibgclleladliembfgfagdaldikeohf`
(32 tecken); AppId:t bär `pjibgdaldikeohf` (15). Chrome kortar varje led i mitten — fem
tecken från början, tio från slutet — för att hålla AppUserModelId under Windows
längdgräns. En framtida koppling från SMTC-session till en **utpekad** webbapp går alltså
inte att bygga på likhet mot id:t.

Att formen kunde stå avhuggen i koden i två veckor var `flow-probe smtc` eget fel:
App-ID-kolumnen var 32 tecken, och strängen är 45. Kolumnen trunkerar inte längre — och
den fjärde formen ovan kom fram i den allra första körningen efter att den slutade.

**Pausprovet, uppmätt 2026-08-15** med `serve` igång och båda webbläsarformerna live och
`Playing` samtidigt:

```
pause   -> ack affected []              loggen: pausade 0 spelare
```

Med skrivbords-Spotify öppen tillkommer en icke-webbläsarsession, och då blir det
`affected ["Spotify.exe"]` — alltså är nollan uteslutningen och inte en död kodväg.

Provet gjordes utan tillägget, med `node tools/flow-say.mjs pause` — skriptet talar
protokollet direkt, med Origin och token som sensorn, och kringgår ingenting. Kedjan
tillägg → app är avstängd via `desktop.available: false`, och den frågan hör inte hemma
i det här provet. Ett försök utan Origin-headern avvisades — `avvisade anslutning med
Origin (saknas)` — vilket blev ett oavsiktligt negativprov på vakten.

`id` måste vara ett **tal**. Servern läser fältet bara när `ValueKind` är `Number` och
svarar annars `id: null`, vilket hos sensorn hade blivit fem sekunders väntan på ett svar
som redan kommit. Tillägget skickar `nextId++` och är alltså rätt; det är värt en rad här
eftersom protokolltabellen bara säger "bär ett `id`".

Så såg det provet ut för fliken, verifierat 2026-08-01: två turer i pausläge med musiken
i en Chrome-flik, musiken stannade när svaret blev klart och kom tillbaka vid nästa
skick, medan appen rapporterade "pausade 0 spelare" båda gångerna. Att den siffran är
noll är halva provet — webbläsaren styrs inifrån sidan, och appen ska aldrig röra den.

Samma fälla väntade dämpningen, och väntan är över: den slog in 2026-08-15, se
[Den som sänker volymen förstör sökningen efter sig själv](#den-som-sänker-volymen-förstör-sökningen-efter-sig-själv).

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

### Varje uppmätt provider har en egen fil

Regeln gäller alla, **också musikprovidrarna** — avgjort 2026-08-09, när YouTube och
YT Music fick sina filer och `providers/` blev komplett. Frågan hade legat öppen sedan
2026-08-03 med de två som enda undantag.

Registret bär vad Flow gör; filen bär varför, och vad som mättes för att komma dit.
Skillnaden är inte akademisk. Innan filerna fanns låg YouTubes mätning i
kodkommentarer kring `RAPID_REASSERT_MS` — rätt plats för att förklara raden
nedanför, fel plats för att förklara varför flaggan blev en boolean i stället för en
siffra, och osynlig för den som letar efter vad vi vet om en tjänst.

En provider utan mätning behöver ingen fil. De fem musiktjänster som bara har
`strategy: "generic"` och ingen `verified` är just sådana: de fungerar, och det finns
inget att skriva.

**Inga undantag kvar.** `claude-code` var det sista — den hade ett `verified`-block men
ingen fil, eftersom mätningen låg i
[När tier 1 inte finns alls](#när-tier-1-inte-finns-alls) ovan. Delningen gjordes
2026-08-09 i stället för att flytta hela avsnittet:
[`providers/claude-code.md`](providers/claude-code.md) bär sajtfakta — mönsterordning,
transport, selektorer, mätvärden — och avsnittet ovan behåller mekanismen, för den
handlar om SignalStack och inte om claude.ai. Att Copilot ärvde hela den formen utan
att vara samma sajt är beviset på att den ligger rätt.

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
behövs fortfarande som tillval, men den kan inte dogfoodas här.

**Steg 6 är skrivet under den gamla produktformen.** "Full state-maskin i appen" följde
av att appen var produkten. Med vändningen 2026-08-12 äger tillägget state-maskinen, och
steget behöver avgöras på nytt innan det påbörjas — det är inte längre självklart att det
ska finnas.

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
macOS, men det behöver inte byggas.

Det är den delen som är säljbar idag, och argumentet som avgjorde produktformen
2026-08-12: tillägget är den enda delen som fungerar på båda plattformarna. Se
[Distributionen ligger i tillägget](#distributionen-ligger-i-tillägget).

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
