# Överlämning — endast för commit `6207865`

**Radera den här filen när punkterna nedan är avgjorda.** Den beskriver ett läge, inte
kunskap. Står `git log -1` på något annat, eller är ställningen nedan borttagen, är
filen falsk och ska bort — inte uppdateras. Allt som ska överleva hör hemma i
[`architecture.md`](architecture.md) och ligger redan där.

## Läget

`main` = `6207865`, allt pushat. `tools/verify-*.mjs` är grön, tolv prov. Utanför sviten
ligger två prov som kräver playwright och en riktig Chromium:
`probe-extension-reload.mjs` och `probe-slider-live.mjs` — det senare måste köras
headful (`xvfb-run -a node ...`), eftersom headless aldrig rapporterar `audible: true`
och provet då blir grönt av fel skäl.

Två saker har hänt sedan förra överlämningen.

**Omladdningsfällan är borta.** Workern sveper vid varje laddning av tillägget och tar
tillbaka en dämpning som stod kvar. Förra rundans diagnos visade sig fel: tappen är inte
tom efter en omladdning, den är oåtkomlig tills bron injiceras om, och `volumeBeforeDuck`
står kvar orört i MAIN world. Se
[Tappen överlever en omladdning, bron gör det inte](architecture.md#tappen-överlever-en-omladdning-bron-gör-det-inte).

**`d92e2b8` är prövad med en riktig mus i en riktig webbläsare.** Fyra dragningar i rad,
var och en påbörjad 250 ms in i föregående uppgång — alltså mitt i 800 ms-fönstret där
felet bodde — och musiken är tillbaka på 0.800 varje gång. En dragning mitt i en tur
lämnar musiken på den nivå man just lyssnat sig fram till. Se
[Ägarskapet till en dämpning kan inte läsas ur `duckedByUs`](architecture.md#ägarskapet-till-en-dämpning-kan-inte-läsas-ur-duckedbyus).

Provet hittade dessutom ett fel ingen letat efter: en dragning som stannar till i botten
tappade elementet i två lager samtidigt, och musiken följde inte med tillbaka upp förrän
man släppte. Rättat i `130eb4b`, uppmätt och beskrivet under
[Previewen tappar sitt eget element mitt i dragningen](architecture.md#previewen-tappar-sitt-eget-element-mitt-i-dragningen).

## Vad som INTE är avgjort

**Ingenting av det här är prövat på användarens maskin.** Logiken är prövad så långt den
går att pröva utan den: riktig popup, riktig mus, riktig tid, musikfliken i bakgrunden
med timerstrypning. Det som återstår är spelarspecifikt — Spotify Web har ett
perceptuellt volymreglage och skriver tillbaka volymen på sitt eget sätt, och det syns
inte mot ett `<audio>`-element som spelar en ton. Går steg 3 nedan igenom är frågan
avgjord för gott.

**Desktop-lagret har kvar samma strandning.** Appen bokför volymen-innan-dämpning per
process och tar tillbaka den åt vilken anslutning som helst, men ingenting återställer
när sista anslutningen dör, och vid workerstart är socketen ännu inte uppe — svepet kan
alltså inte skicka dit. Kedjan är avstängd i registret här, så felet är inte mätt på den
här maskinen. Rättelsen hör ihop med att `desktopRestore` behöver ett "när anslutningen
är uppe"-läge, inte med svepet.

## Så fångas ett fel som bara händer när ingen tittar

Rapporterna "första gången hände ingenting, andra gången fungerade det" gick inte att
avgöra ur prosa, och workerns konsol duger inte till dem: den dör med workern, och står
DevTools öppet för att hindra det hålls workern vaken och det tidsberoende felet
försvinner. `trace()` skriver därför också till `storage.session`, som lever så länge
webbläsaren gör det. Uppmätt: raderna från ett drag före workerns död finns kvar efter
att den startat om.

Ordningen som inte förstör mätningen:

1. öppna workerns konsol, kör `flowTraceClear()`, **stäng DevTools**
2. gör provet
3. öppna konsolen igen och kör `flowTrace()`

## Nästa steg

1. **Synka den okompakterade kopian.** Tillägget laddas från
   `C:\Users\ELMA0022\Downloads\extension`, och den kopian står på `a4ac4b9` — alltså
   utan svepet. Kopiera om, eller peka om `chrome://extensions` på repots `extension/`.
   Görs inte det mäter provet nedan gammal kod.
2. Ladda om Flow i `chrome://extensions` och öppna workerns konsol. Den ska säga
   `svep efter omladdning: N element tillbaka i M flik(ar)`. Stod musiken dämpad när du
   laddade om ska den komma tillbaka av sig själv, utan att du rör musikfliken.
3. Skicka ett meddelande till AI:n och dra i reglaget **flera gånger** medan svaret
   strömmar. Väntat: musiken går upp efter varje släpp, och dämpas först när svaret är
   klart — till den nivå som senast valdes. Workerns konsol ska visa tre `[popup]`-rader
   per släpp följt av `släpp efter N preview(ar): 1 flik(ar), 1 element återställda`.
4. Dra en gång **hela vägen ner i botten, vänta två sekunder, och dra upp igen utan att
   släppa.** Musiken ska följa med upp medan knappen fortfarande är nere. Det är felet
   som rättades i `130eb4b`, och tvåsekunderspausen är vad som krävs för att träffa
   det — en snabb dragning genom botten klarar sig ändå. Reglaget tar stopp på **1 %**;
   det är avsiktligt (`6207865`), och hjälptexten under det säger varför när man
   bottnar.

Går steg 3 och 4 igenom är frågan avgjord på riktig utrustning, ställningen nedan ska
bort och den här filen med den.

## Ställning som ska plockas bort när det är klart

Ren felsökningsställning, tillagd `13db942` och `d7179ed`. Den har inget värde efter att
frågan är avgjord, och en logg per släpp är brus i normal drift.

- `extension/src/ui/popup.js` — `mark()` och dess tre anrop i `change`-hanteraren
- `extension/src/background/index.js` — `case 'log'`, `previewsSinceRelease`,
  `previewsMissed` och loggraden i `previewEnd`

`trace()` och `flowTrace()` hör INTE dit. De är inte ställning utan en kanal: workern
rivs efter en stunds stillhet och tar konsolen med sig, och att hålla DevTools öppet
för att slippa det håller workern vaken — mätningen ändrar då det som mäts. Det är
värt att behålla oavsett hur den här frågan slutar. Det som ska bort är bruset som
skickas in i den, inte kanalen.

Behåll däremot `flowPreview` / `flowPreviewEnd` (`b2c9efd`), statusfälten
`duckedByTurn` / `previewPending` (`8aedc73`) och raden i `sweepStrandedTabs` — de två
första gjorde det möjligt att halvera problemet, den tredje svarar på hela
beslutsträdet efter en omladdning och skrivs en gång per laddning.

## Två saker att inte upprepa

**Stubba inte bort lagret felet kan bo i.** Två prov skrevs för att fånga tröskelfelet
och båda missade det: det ena körde tappen utan worker, det andra popupen utan worker.
`verify-slider-end-to-end.mjs` finns för att täcka skarven.

**Mät före rättelse — och mät om en förklaring som bara är resonerad.** Diagnosen "den
nya tappen är tom" stod i README i fem dagar och styrde både felsökningen och en ritual
för användaren. Den gick att falsifiera på tjugo minuter med en riktig Chromium, och
allt som behövdes var att fråga tappen om den fortfarande fanns.

## Miljö

- Tillägget laddas okompakterat från `C:\Users\ellio\Documents\flow\extension`, alltså
  **från en klon av repot** — avläst i `chrome://extensions` 2026-08-21. Tidigare
  överlämningar påstod `C:\Users\ELMA0022\Downloads\extension`; det stämmer inte, och
  den felaktiga uppgiften kostade en runda. Vill du veta var koden kommer ifrån, läs
  sökvägen under kortet i `chrome://extensions` — den är det enda som svarar på frågan.
- **Klyftan är inte repo mot kopia, den är gren mot gren.** Klonen stod på en gammal
  sessionsgren (`claude/flow-latest-update-c124cu`) medan arbetet låg på en ny, så en
  omladdning i Chrome hämtade troget in kod som var flera veckor gammal. Receptet efter
  varje push är därför: `git fetch origin` → `git checkout <grenen>` → `git pull` i
  `C:\Users\ellio\Documents\flow`, sedan omladdningsknappen på Flow-kortet och en
  omladdning av musikfliken. Kontrollera med `git --no-pager log --oneline -1` att
  klonen står på den commit som väntas — inte på att omladdningen "gick igenom".
- Spotify körs som Chrome-app i **`Profile 1`**, inte i `Default`.
- Ingen .NET SDK på maskinen. Appen byggs i CI (`desktop.yml`, `workflow_dispatch`,
  artefakt `flow-probe`). `dist/flow-probe.exe` är byggd från `ffd12d3`.
- Kedjan tillägg → app är avstängd via `desktop.available: false` i registret. Appen
  körs för hand med `tools/flow-say.mjs`, handen i mixern med `tools/vol.ps1`.
- `probe-extension-reload.mjs` kräver playwright (`npm i -g playwright`) och en Chromium
  med tilläggsstöd — headless shell laddar inga tillägg.
