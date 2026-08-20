# Flow

Dämpar musiken när ett AI-svar är färdigströmmat och tar tillbaka den när du
skickar nästa meddelande.

Inte vid första token — musiken ska spela under hela genereringen. Det är efteråt,
när du ska läsa och tänka, tystnaden behövs.

## Vad som finns

| Del | Var | Status |
|---|---|---|
| Chrome-tillägg (MV3) | `extension/` | fungerar: Claude + webbaserade musikspelare |
| Windows-app (WASAPI) | `desktop/` | fungerar: ducking per process verifierad |
| Kopplingen dem emellan | WebSocket på loopback | fungerar: hela kedjan verifierad |
| Provider-registret | `extension/src/registry/providers.json` | fungerar: fjärruppdatering på plats, publikt repo live |

Arkitekturen och skälen bakom den finns i [`docs/architecture.md`](docs/architecture.md).
Verifierade mätningar per tjänst i [`docs/providers/`](docs/providers/).

## Installation

Tillägget:

1. `chrome://extensions` → slå på **Utvecklarläge**
2. **Läs in okompakterat tillägg** → välj mappen `extension`
3. Öppna tilläggets inställningar och släpp in de tjänster du använder

Tillägget begär inga host permissions vid installation. Du godkänner varje tjänst
själv i inställningarna, och Flow ser aldrig adresser till sajter du inte valt.

Windows-appen behövs bara om du spelar musik i ett **program** — Spotifys
skrivbordsapp, Tidal, foobar2000, VLC. Spelar du i webbläsaren, inklusive
Spotify installerad som webbapp, räcker tillägget. Appen byggs i GitHub Actions;
hämta artefakten `flow-probe` från senaste körningen.

## Koppla ihop tillägget med appen

**Parkopplingen är dold tills appen går att ladda ner.** Registret bär fältet
`desktop.available`, och är det falskt visas ingen parkopplingsruta på
inställningssidan — tillägget försöker då inte heller ansluta. Skälet är att en ruta
som ber om en token till en app som ännu inte finns bara kan sluta i "appen svarar
inte". Utvecklar du lokalt pekar du registeradressen längst ned på inställningssidan
på en fil där fältet är sant. Bakgrunden står i
[`docs/architecture.md`](docs/architecture.md#distributionen-ligger-i-tillägget).

```
flow-probe serve     # startar servern — låt fönstret stå öppet
flow-probe pair      # visar din token, i ett ANDRA fönster
```

`serve` skriver aldrig ut token. Att visa den i fönstret som måste förbli öppet
bjuder in till att man markerar och trycker Ctrl+C, vilket utan markering är avbryt
och inte kopiera — och då dör servern medan du står och undrar varför tillägget
säger att appen inte svarar.

Kopiera token, öppna tilläggets inställningar, klistra in den under **Flow Desktop**
och tryck Anslut. Chrome frågar då om åtkomst till `127.0.0.1` — det är kopplingen
till din egen maskin, och den begärs först här just för att den inte ska stå i
installationsdialogen för alla som bara spelar musik i webbläsaren.

Anslutningen går bara över loopback. Två saker krävs för att den ska släppas in:
`Origin` måste vara just det här tillägget, och token måste stämma. Varför båda, och
vad som skickas fram och tillbaka, står i [`docs/protocol.md`](docs/protocol.md).

Token ligger i `%LOCALAPPDATA%\Flow\link.json` och överlever omstart. Tappar du bort
den räcker `flow-probe pair`.

## Lägga till en ny tjänst

All kunskap om enskilda sajter ligger i `providers.json`. Ingen kod ska behöva
ändras.

**Gissa aldrig endpoints eller selektorer.** Kör inspektionsscriptet och mät:
se [`docs/inspection.md`](docs/inspection.md).

En AI-tjänst:

```json
{
  "id": "exempel",
  "label": "Exempel",
  "match": ["*://exempel.se/*"],
  "network": ["*://exempel.se/api/*/completion*"],
  "networkExclude": ["*://exempel.se/api/*/title*"],
  "abort": ["*://exempel.se/api/*/stop*"],
  "send": { "source": "dom", "confirmWithinMs": 10000 },
  "dom": {
    "stopButton": "button[aria-label=\"Stop\"]",
    "input": "div[data-testid=\"composer\"]"
  },
  "heuristic": { "enabled": false }
}
```

Saknar tjänsten användbar nätverkssignal — strömmen går över WebSocket, som
`chrome.webRequest` inte ser — sätter posten i stället:

```json
{
  "completion": "dom",
  "send": { "source": "dom", "confirmWithinMs": 0 },
  "dom": { "stopButton": "button[aria-label=\"Stop\"]", "input": "div[aria-label=\"Prompt\"]" }
}
```

Då är stopp-knappen completion-signalen. `confirmWithinMs: 0` är inte en detalj:
utan den väntar Flow på en request som aldrig kommer och dämpar musiken mitt i
svaret. **Ordningen i `ai`-listan spelar roll** — första matchande posten vinner,
så en post med snävare `match` måste ligga före den bredare.

Det som gör eller stjälper posten:

- **`network` måste vara snävt.** Under samma prefix ligger nästan alltid
  titelgenerering och avbrottskommandon, ofta som POST. Träffar mönstret dem
  dämpas musiken vid fel tillfälle. Använd `networkExclude` när prefixet inte går
  att särskilja.
- **`abort` hoppar över andrummet.** Ett användaravbrott är entydigt och ska ge
  tystnad direkt, utan de 1200 ms som skyddar mot flerströmsturer.
- **`heuristic` ska normalt vara av.** Tystnadsheuristiken tolkar en paus som att
  svaret är slut, och tjänster med resonemangsläge är tysta i flera sekunder mitt
  i ett svar. Slå bara på den för tjänster utan användbar nätverkssignal, och då
  med tröskel kring 15 sekunder.

En musiktjänst behöver oftast bara detta:

```json
{ "id": "exempel", "label": "Exempel", "match": ["*://exempel.se/*"], "strategy": "generic" }
```

Det generiska lagret klarar nästan allt. En anpassning behövs bara om spelaren
skriver tillbaka sin egen volym, och det märks i diagnostikvyn.

Skriver den tillbaka **sitt eget sparade värde** i stället för värdet före dämpningen
räcker inte den generiska spärren — den letar efter fel tal och släpper dämpningen
tyst. Då sätts `"reassertWhileDucked": true` på posten, som för `youtube` och
`ytmusic`. Flaggan låter tappen ta tillbaka volymen utan att titta på vilket värde den
landat på, så den ska aldrig sättas på en gissning: mät först, och läs
`player-restored-volume-late` i diagnostikvyn som bevis på att det verkligen är
spelaren och inte du som höjer.

Lägg också till tjänsten i katalogen överst i `extension/src/ui/options.js` så den
går att slå på i gränssnittet.

## Hur registret uppdateras

Tre källor, högsta versionsnummer vinner:

1. **bundlad** — `extension/src/registry/providers.json`, fungerar utan nät
2. **cache** — senast hämtade fjärrversion, i `storage.local`
3. **fjärr** — hämtas var tolfte timme

För att publicera en ändring: höj `version`, pusha filen till
[`elliotmarions/flow-registry`](https://github.com/elliotmarions/flow-registry) — som
serveras på `https://elliotmarions.github.io/flow-registry/providers.json` — klart.
Användarna får den inom tolv timmar utan att installera om. Glöm inte höjningen: en
fjärrfil med samma eller lägre version än den bundlade räknas som redan känd och
ignoreras utan att det ser ut som ett fel.

Fjärrfilen valideras innan den accepteras — saknade mönster, fel typer eller tom
provider-lista avvisas och den gamla versionen ligger kvar. **Registret innehåller
bara data, aldrig kod.** En fjärrhämtad fil som kunde köra något vore en bakdörr
in i varje installation.

URL:en ställs in längst ned på inställningssidan, tillsammans med aktuell version
och en knapp för att hämta direkt.

## Felsökning

Öppna service workerns konsol: `chrome://extensions` → **tjänstefunktion** på
Flow-kortet.

**Ingenting händer när ett svar blir klart.**
Kontrollera `(await flowStatus()).detection.hasWebRequest`. Är den `false`, ladda
om tillägget. Kontrollera sedan att AI-tjänsten finns i `grantedOrigins` — utan
host permission levererar Chrome inga nätverkshändelser för sajten, oavsett att
behörigheten finns.

**"Något spelar, men Flow saknar åtkomst."**
Musikfliken är inte insläppt. Öppna inställningarna och slå på tjänsten. Flow kan
inte se vilken sajt det är innan du gjort det — det är avsikten.

**Musiken dämpas inte fast svaret är klart.**
Kör `(await flowStatus()).agents` och titta på `elements`. Är listan tom hittar
tappen inget media-element. Kontrollera att sidan laddats om efter att tjänsten
släpptes in; content scripts injiceras bara vid sidladdning.

**Volymen studsar tillbaka när Flow dämpar.**
Spelaren skriver tillbaka sitt eget värde. Diagnostikvyn visar
`player-restored-volume`. Flow tar tillbaka volymen tre gånger och ger sedan upp
med `ducking-unsupported` — då behöver tjänsten en anpassning.

**Dämpningen släpper efter några sekunder, utan att något syns i diagnostikvyn.**
Spelaren lägger tillbaka sitt eget sparade värde, vilket inte matchar det Flow letar
efter, så händelsen bokförs som att du höjde volymen. Står det
`spelaren återställde volymen efter N s` i diagnostikvyn är det bekräftat, och
tjänsten behöver `"reassertWhileDucked": true` i registret.

**Volymen jag själv drar upp åker ner igen.**
På en tjänst med `reassertWhileDucked` känns handen igen först när värdet klättrar,
alltså vid andra höjningen. Dra i reglaget så vinner du direkt; ett enstaka tryck på
piltangenten dras ner en gång först.

**Höjer jag volymen mitt i en AI-tur, vad händer då?**
Grunden flyttar med, och andelen står still. Drar du den dämpade musiken till dubbla
nivån säger du att hela volymen ska vara dubbelt så hög: musiken går upp dit när turen
är slut, och nästa dämpning räknar sina procent på den nya grunden. Flow skriver aldrig
tillbaka nivån du ställde in — den är din, det enda som ändras är vad Flow tror att den
betyder. Sänkning fungerar likadant.

Före 2026-08-14 släppte Flow i stället taget: nivån du drog till blev kvar som den nya
normalvolymen, och nästa dämpning räknade sina 15 % på den redan dämpade nivån. Musiken
kröp nedåt för varje meddelande. Ser du det beteendet är tillägget inte omladdat.

Ett undantag med flit: rör du volymen medan musiken redan fadar tillbaka upp vinner
handen rakt av — då är turen slut och det finns ingen dämpning kvar att flytta.

Vill du se vad Flow tror om grunden: `(await flowStatus()).agents` visar
`volumeBeforeDuck` per element. Det är den volymen musiken går tillbaka till, och det
är den nästa dämpning räknar sina procent på.

**Musiken kom tillbaka fast jag inte skickade något.**
DOM-sensorn tolkar varje Enter i skrivfältet som ett skick, med flit: att vänta på
bekräftelse skulle kosta de sekunder den finns för att vinna. Följer ingen
förfrågan inom tio sekunder dämpar Flow igen.

**Musiken sänks fast ingen AI-tur pågår.**
Enter i skrivfältet är det enda som ska kunna ge det, via ångerknappen ovan — och
dämpningen kommer då tio sekunder senare, vilket är långt nog efter tangenttrycket
för att inte läsa som en följd av det. Sker det utan att du rört ett skrivfält på en
AI-tjänst är det ett fel: sensorn körde tidigare på varje insläppt origin och
räknade Enter i vilket textfält som helst — och klick på vilken knapp som helst
märkt "Avbryt" — som AI-signaler. Rättat 2026-08-14. Sidans konsol ska säga
`[Flow/sensor] passiv — ingen känd AI-tjänst på den här sajten` på en musiksajt.
Gör den inte det är fliken inte omladdad sedan uppdateringen; content scripts
återinjiceras inte av Chrome.

**Reglaget "dämpa till" går inte längre ner än 1 %.**

Med flit. 0 % är inte en dämpning utan tystnad, och för tystnad finns pausläget — det
gör dessutom det spelaren förväntar sig i stället för att låta den spela vidare för
döva öron. Det finns ett tekniskt skäl också: vid exakt 0 slutar Chrome räkna fliken
som ljudande, och då hittar Flow den inte medan du fortfarande drar. Musiken följde
inte med tillbaka upp förrän du släppte. 1 % ligger på rätt sida om den gränsen.

**Musiken står kvar på en dämpad nivå efter att du laddat om tillägget.**
Ska inte hända sedan 2026-08-20: workern tar själv tillbaka dämpningen vid varje
laddning, och loggen säger då `svep efter omladdning: N element tillbaka i M flik(ar)`.
Gör den inte det, kontrollera i den ordningen:

1. **Står raden i workerns konsol?** Uteblir den helt kom svepet aldrig igång — öppna
   `chrome://extensions`, klicka på *service worker* och kör `flowRecover()` för hand.
2. **Står det 0 element?** Då nådde svepet fram men tappen hade inget att lämna
   tillbaka. Är musikfliken laddad efter att tappen senast ändrades? Content scripts
   återinjiceras inte av Chrome, och en tapp från före `duckedByTurn` känner inte igen
   sitt eget ägarskap.
3. **Nämns inte fliken alls?** Svepet rör bara flikar vars adress Flow ser, alltså
   origins du släppt in i inställningarna — och aldrig bortkastade flikar.

Sista utvägen är densamma som förr: dra upp spelarens eget reglage, eller ladda om
musikfliken.

Att fällan fick stå kvar kostade dyrt, och skälet är värt att minnas: den
här texten förklarade tidigare felet med att den nya tappen var tom. Så var det inte —
tappen kör i sidans egen värld och överlever en omladdning med hela sitt minne, det är
bron mot workern som dör. Förklaringen var resonerad, inte mätt, och den gjorde
"musiken kommer inte tillbaka" till något man skulle stå ut med. Mätningen finns i
[architecture.md](docs/architecture.md#tappen-överlever-en-omladdning-bron-gör-det-inte)
och görs om med `node tools/probe-extension-reload.mjs`.

**Tillägget hittar inte appen.**
Kontrollera `(await flowStatus()).desktop`. `error` säger vilket av tre fel det är:
*appen svarar inte* (inget `flow-probe serve` igång, eller alla fem portar upptagna),
*appen avvisade token* (token bytt sedan du parkopplade — kör `flow-probe pair` igen),
eller *åtkomst till 127.0.0.1 saknas* (behörigheten togs bort). Flow fortsätter
försöka i bakgrunden; du behöver inte trycka Anslut om igen för de två första.

**Loggen säger "musiken rörs inte (regel 5)".**
Signalen kom från en annan AI-flik än den som styr. Bakgrundsflikar får inte röra
musiken — varken dämpa den eller ta tillbaka den.

**Med två AI-flikar öppna hoppar musiken upp och ner.**
Regel 5 följer den flik du senast använde, så att klicka över till den andra fliken
flyttar styrningen dit. Öppna popupen och välj flik under **Vilken flik styr musiken**
— den låsta fliken styr tills du släpper låsningen, och andra AI-flikar kan skriva
klart utan att det hörs. Står det `(regel 5, låst)` i loggen är det låsningen som
stoppar en signal, inte fokus.

**Väljaren "Vilken flik styr musiken" syns inte.**
Den döljs bara när Flow inte ser någon AI-flik alls. Kör `await flowTabs()` i service
workerns konsol. Musik behöver inte spela — väljaren listar AI-flikar och tittar aldrig
på ljud.

- `flowTabs is not defined` → tillägget kör äldre kod än den här. Ladda om det på
  `chrome://extensions`, och flikarna efter det.
- `tabs: []` → Flow ser inga AI-flikar. Antingen är tjänsten inte insläppt, eller så
  står fliken på en adress som inte matchar providerns mönster.
- full lista men ingen sektion i popupen → popupen är gammal, ladda om som ovan.

Kör inte `chrome.runtime.sendMessage` från workerns konsol för att fråga samma sak: ett
meddelande från workern levereras aldrig till workerns egen lyssnare, så det ser ut som
att tillägget är trasigt fast det bara är fel väg att fråga.

**Musiken slås upp till full volym när jag skickar.**
Fanns i `resumeMode: "always"` fram till 2026-08-14: `restore` gick till volym 1.0 på
allt Flow inte själv dämpat. Rättat — utan en uppmätt utgångsvolym rörs elementet inte
alls. Händer det ändå är tillägget inte omladdat.

## Utveckling

Windows-delen byggs i GitHub Actions — det finns ingen lokal .NET-kedja. Se
`.github/workflows/desktop.yml`.

### Tilläggets identitet

`key`-fältet i `extension/manifest.json` låser tilläggets ID till
`fkfinomohnahlbcnpfaehlhpmelkhdgo` oavsett var mappen ligger. Utan det härleds
ID:t ur sökvägen och byts varje gång projektet flyttas — vilket nollställer alla
beviljade behörigheter och bryter desktop-appens handskakning, som kontrollerar
`Origin` mot just det ID:t.

Motsvarande privata nyckel är `flow-key.pem` i repo-roten. Den är gitignorerad,
committas aldrig, och måste säkerhetskopieras: utan den går det inte att publicera
uppdateringar till samma tillägg — Chrome Web Store skulle se en ny produkt.

Lägg inga kommentarer i manifestet. JSON saknar kommentarssyntax, och Chrome
flaggar varje okänd nyckel — även knep som `"//key"`.
