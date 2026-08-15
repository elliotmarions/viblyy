# Överlämning — endast för commit `a4ac4b9`

**Radera den här filen när punkterna nedan är avgjorda.** Den beskriver ett läge, inte
kunskap. Står `git log -1` på något annat, eller är ställningen nedan borttagen, är
filen falsk och ska bort — inte uppdateras. Allt som ska överleva hör hemma i
[`architecture.md`](architecture.md) och ligger redan där.

## Läget

`main` = `a4ac4b9`, allt pushat. Grenen `claude/latest-update-1bd4d8` är mergad och
borttagen. Hela `tools/verify-*.mjs` är grön, elva prov.

Dagen gick åt till ett rapporterat fel: **musiken kommer inte tillbaka när man dragit i
reglaget "dämpa till"**. Sex rättelser, fem verkliga fel, men bara ett av dem var
användarens.

## Vad som är avgjort

| | |
|---|---|
| `4cb54b9` tröskelfelet | **bekräftat av användaren.** Var det ursprungliga felet |
| Tappen och workern | **mätt hela** via `flowPreview` + `flowPreviewEnd` från workerns konsol |
| Popupens logik | **mätt hel** via `tools/verify-slider-end-to-end.mjs` |

Regeln bakom tröskelfelet står i architecture.md under
[Den som sänker volymen förstör sökningen efter sig själv](architecture.md#den-som-sänker-volymen-förstör-sökningen-efter-sig-själv).

## Vad som INTE är avgjort

**`d92e2b8` (`duckedByTurn`) är aldrig bekräftad i skarp drift.** Den är mätt i
`verify-preview-restore.mjs` med negativprov, och rättar ett verkligt fel — en andra
dragning inom uppgångens 800 ms-ramp läste previewens egen flagga som turens ägarskap.
Men användaren har aldrig kunnat pröva den från ett rent utgångsläge, av skälet nedan.

**Sista rapporten är sannolikt inte ett kodfel.** Loggen visade
`kommandot nådde inte flik <id>  Could not establish connection`, alltså en föräldralös
tapp efter en omladdning av tillägget. `ensureAgent` injicerar en ny, men den nya är
tom: `volumeBeforeDuck` bor i scriptets minne, så en dämpning som pågick när tillägget
laddades om har inget värde att gå tillbaka till. Musiken strandar där den står.

Följden är att varje felsökningsrunda startade med musiken nere från förra försöket, och
varje rättelse såg verkningslös ut oavsett vad den gjorde. Det står i
[README](../README.md) under "Musiken står kvar på en dämpad nivå efter att du laddat om
tillägget".

## Nästa steg

Kör provet från ett **rent** utgångsläge, i den här ordningen:

1. ladda om Flow i `chrome://extensions`
2. **ladda om musikfliken** — alltid, inte bara när tappen ändrats
3. kontrollera att musiken låter normalt; gör den inte det, dra upp spelarens eget reglage
4. skicka ett meddelande till AI:n, och dra i reglaget **flera gånger** medan svaret strömmar

Väntat: musiken går upp efter varje släpp, och dämpas först när svaret är klart — till
den nivå som senast valdes. Workerns konsol ska visa tre `[popup]`-rader per släpp
följt av `släpp efter N preview(ar): 1 flik(ar), 1 element återställda`.

Går det igenom är `d92e2b8` bekräftad och den här filen ska bort.

## Ställning som ska plockas bort när det är klart

Ren felsökningsställning, tillagd `13db942` och `d7179ed`. Den har inget värde efter att
frågan är avgjord, och en logg per släpp är brus i normal drift.

- `extension/src/ui/popup.js` — `mark()` och dess tre anrop i `change`-hanteraren
- `extension/src/background/index.js` — `case 'log'`, `previewsSinceRelease` och
  loggraden i `previewEnd`

Behåll däremot `flowPreview` / `flowPreviewEnd` (`b2c9efd`) och statusfälten
`duckedByTurn` / `previewPending` (`8aedc73`). Det var de som gjorde det möjligt att
halvera problemet, och de kostar ingenting.

## Två saker att inte upprepa

**Stubba inte bort lagret felet kan bo i.** Två prov skrevs för att fånga tröskelfelet
och båda missade det: det ena körde tappen utan worker, det andra popupen utan worker.
`verify-slider-end-to-end.mjs` finns för att täcka skarven.

**Mät före rättelse.** Fem av sex rättelser gick att resonera fram och var riktiga fel,
men de svarade inte på rapporten. Först loggraden i `previewEnd` gav ett entydigt
besked, och den kostade tio minuter att skriva.

## Miljö

- Tillägget laddas okompakterat från `C:\Users\ELMA0022\Downloads\extension`, **inte**
  från repot. Kopian är synkad med `a4ac4b9`. Överväg att peka om `chrome://extensions`
  på repots `extension/` — den här klyftan har redan kostat en felsökningsrunda.
- Spotify körs som Chrome-app i **`Profile 1`**, inte i `Default`.
- Ingen .NET SDK på maskinen. Appen byggs i CI (`desktop.yml`, `workflow_dispatch`,
  artefakt `flow-probe`). `dist/flow-probe.exe` är byggd från `ffd12d3`.
- Kedjan tillägg → app är avstängd via `desktop.available: false` i registret. Appen
  körs för hand med `tools/flow-say.mjs`, handen i mixern med `tools/vol.ps1`.
