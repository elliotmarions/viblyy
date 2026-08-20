# Överlämning — endast för commit `e7753c6`

**Radera den här filen när punkterna nedan är avgjorda.** Den beskriver ett läge, inte
kunskap. Står `git log -1` på något annat, eller är ställningen nedan borttagen, är
filen falsk och ska bort — inte uppdateras. Allt som ska överleva hör hemma i
[`architecture.md`](architecture.md) och ligger redan där.

## Läget

`main` = `e7753c6`, allt pushat. `tools/verify-*.mjs` är grön, tolv prov.
`tools/probe-extension-reload.mjs` ligger utanför sviten och kräver playwright.

Sedan förra överlämningen är omladdningsfällan borta: workern sveper vid varje laddning
av tillägget och tar tillbaka en dämpning som stod kvar. Det som mättes fram var att
förra rundans diagnos var fel — tappen är inte tom efter en omladdning, den är
oåtkomlig tills bron injiceras om, och `volumeBeforeDuck` står kvar orört i MAIN world.
Regeln och mätvärdena står i architecture.md under
[Tappen överlever en omladdning, bron gör det inte](architecture.md#tappen-överlever-en-omladdning-bron-gör-det-inte).

## Vad som INTE är avgjort

**`d92e2b8` (`duckedByTurn`) är fortfarande aldrig bekräftad i skarp drift.** Oförändrat
sedan förra överlämningen: den är mätt i `verify-preview-restore.mjs` med negativprov
och rättar ett verkligt fel — en andra dragning inom uppgångens 800 ms-ramp läste
previewens egen flagga som turens ägarskap — men användaren har aldrig kunnat pröva den.
Skälet var omladdningsfällan, och det skälet finns inte längre.

**Desktop-lagret har kvar samma strandning.** Appen bokför volymen-innan-dämpning per
process och tar tillbaka den åt vilken anslutning som helst, men ingenting återställer
när sista anslutningen dör, och vid workerstart är socketen ännu inte uppe — svepet kan
alltså inte skicka dit. Kedjan är avstängd i registret här, så felet är inte mätt på den
här maskinen. Rättelsen hör ihop med att `desktopRestore` behöver ett "när anslutningen
är uppe"-läge, inte med svepet.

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

Går steg 3 igenom är `d92e2b8` bekräftad, ställningen nedan ska bort och den här filen
med den.

## Ställning som ska plockas bort när det är klart

Ren felsökningsställning, tillagd `13db942` och `d7179ed`. Den har inget värde efter att
frågan är avgjord, och en logg per släpp är brus i normal drift.

- `extension/src/ui/popup.js` — `mark()` och dess tre anrop i `change`-hanteraren
- `extension/src/background/index.js` — `case 'log'`, `previewsSinceRelease` och
  loggraden i `previewEnd`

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

- Tillägget laddas okompakterat från `C:\Users\ELMA0022\Downloads\extension`, **inte**
  från repot. Kopian är synkad med `a4ac4b9` och är alltså inte aktuell — se steg 1 ovan.
- Spotify körs som Chrome-app i **`Profile 1`**, inte i `Default`.
- Ingen .NET SDK på maskinen. Appen byggs i CI (`desktop.yml`, `workflow_dispatch`,
  artefakt `flow-probe`). `dist/flow-probe.exe` är byggd från `ffd12d3`.
- Kedjan tillägg → app är avstängd via `desktop.available: false` i registret. Appen
  körs för hand med `tools/flow-say.mjs`, handen i mixern med `tools/vol.ps1`.
- `probe-extension-reload.mjs` kräver playwright (`npm i -g playwright`) och en Chromium
  med tilläggsstöd — headless shell laddar inga tillägg.
