# Överlämning — endast för kodläget vid `38ebab3`

**Radera den här filen när punkterna nedan är avgjorda.** Den beskriver ett läge, inte
kunskap. Svarar

    git log -1 --format=%h -- extension tools

med något annat än `38ebab3`, eller är ställningen nedan borttagen, är filen falsk och
ska bort — inte uppdateras. Att peka ut koden och inte den allra sista commiten är med
flit: en överlämning som mäts mot `git log -1` blir falsk av att den själv skrivs, och
den regeln har vi redan brutit mot tre gånger. Allt som ska överleva hör hemma i
[`architecture.md`](architecture.md) och ligger redan där.

## Läget

`main` = `38ebab3`, allt pushat. `tools/verify-*.mjs` är grön, tolv prov.
Utanför sviten ligger två prov som kräver playwright och en riktig Chromium:
`probe-extension-reload.mjs` och `probe-slider-live.mjs` — det senare måste köras
headful (`xvfb-run -a node ...`), eftersom headless aldrig rapporterar `audible: true`
och provet då blir grönt av fel skäl.

**Receptet nedan är kört på användarens maskin, med Spotify, och gick igenom.** Det var
det som saknades i tre överlämningar i rad. Reglaget tar tillbaka musiken efter varje
släpp, dämpar först när svaret är klart, och bottnar på 1 %.

Vad som gjordes på vägen dit:

- **Omladdningsfällan är borta.** Workern sveper vid varje laddning och tar tillbaka en
  dämpning som stod kvar. Se [Tappen överlever en omladdning, bron gör det
  inte](architecture.md#tappen-överlever-en-omladdning-bron-gör-det-inte).
- **`d92e2b8` är prövad med en riktig mus i en riktig webbläsare**, och därefter för
  hand med Spotify. Se [Ägarskapet till en dämpning kan inte läsas ur
  `duckedByUs`](architecture.md#ägarskapet-till-en-dämpning-kan-inte-läsas-ur-duckedbyus).
- **Ett fel ingen letat efter**: en dragning som stannar till i botten tappade elementet
  i två lager samtidigt. Rättat i `130eb4b`, och vägen dit stängd med ett golv på 1 %
  i `6207865`. Se [Previewen tappar sitt eget element mitt i
  dragningen](architecture.md#previewen-tappar-sitt-eget-element-mitt-i-dragningen).
- **En logg som överlever att workern dör** (`960a8c0`), eftersom de fel som är kvar är
  de tidsberoende — och för dem ändrar en öppen DevTools det som mäts.

## Vad som INTE är avgjort

**En enstaka observation som inte gick att upprepa.** Rapporterad 2026-08-21: efter ett
färdigt svar ändrades nivån flera gånger i rad, och till slut gick musiken upp till
normal volym i stället för att stanna på den valda nivån. Vid omkörning gick allt rätt,
och loggen var därför tom när den lästes av.

Den gick inte att framkalla i provet heller: fyra dragningar i följd mitt i en tur mot
ett rent ljudelement beter sig rätt, och släppet rapporterar `0 element återställda`
varje gång, alltså att turen fortfarande äger dämpningen. `duckedByTurn` nollas bara av
turens egen restore, och den vägen är läst rad för rad.

Kvar står tre möjligheter, och de skiljs åt av en enda rad i `flowTrace()`:

| raden | vad det betyder |
|---|---|
| `... → musik tillbaka (signal: ...)` | sensorn beslöt att turen var slut. Då är full volym **rätt** beteende, inte ett fel |
| `släpp efter N preview(ar): ... 1 element återställda` utan raden ovan | släppet tog tillbaka musiken fast en tur ägde dämpningen — ett riktigt fel |
| `dämpningen bet inte i flik N` | Spotify skrev tillbaka sin egen volym och Flow föll tillbaka på paus |

Nätet är alltså utlagt. Jaga inte spöket i kod — vänta på att det fastnar i loggen.

## Nästa steg

Receptet är kört och grönt. Det som återstår är inte fler rättelser utan användning:

1. **Använd Flow som vanligt en tid.** Fastnar observationen ovan i loggen, läs av med
   `flowTrace()` direkt — raderna lever tills webbläsaren stängs, inte längre.
2. **Uteblir den, plocka bort ställningen** enligt listan nedan, och radera den här
   filen.
3. **Klar.** `main` bär allt igen (`cb9e443`, snabbspolad från
   `claude/vi-fortsatter-90tphm`). Klyftan var inte kosmetisk: användarens klon stod på
   en gammal sessionsgren, och en omladdning i Chrome hämtade då troget in veckogammal
   kod — vilket kostade en runda och såg ut som ett kodfel. Står klonen på `main` räcker
   `git pull` i fortsättningen.

**Så här mäts något som bara händer ibland:** kör `flowTraceClear()` i workerns konsol,
**stäng DevTools**, gör det som brukar fela, öppna konsolen och kör `flowTrace()`.
Ordningen är inte pedanteri — MV3 river workern efter en stunds stillhet och tar
konsolen med sig, och en öppen DevTools hindrar det genom att hålla workern vaken. Är
felet tidsberoende är det alltså borta så länge man tittar på det.

## Ställning som ska plockas bort — men inte än

Ren felsökningsställning, tillagd `13db942` och `d7179ed`. Villkoret för att ta bort den
har ändrats en gång och står nu så här: **den stannar tills observationen ovan antingen
fastnat i loggen eller uteblivit under en tids normal användning.** Att plocka bort
mätpunkterna direkt efter ett fel man inte lyckats fånga är att kasta nätet innan man
sett efter om något simmat i det.

Argumentet som talade för att ta bort den — "en logg per släpp är brus i normal drift" —
gäller inte längre på samma sätt: raderna går till `storage.session` och syns bara för
den som frågar efter dem med `flowTrace()`.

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
