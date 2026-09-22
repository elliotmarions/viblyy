# Prompt: Vibly Desktop — fas 1 (utredning av triggern)

*Körs i Claude Code, i `C:\Users\ellio\Documents\vibly`.*

---

## Innan du kör den

**Installera .NET 8 SDK.** Din maskin har runtime men inget SDK (`C:\Program Files\dotnet`
har `host`, `shared`, `swidtag` — ingen `sdk`). Utan det kan Claude Code varken kompilera
eller köra `Vibly.Probe`, och varje varv blir en PR plus en CI-körning. Det är den enskilt
dyraste flaskhalsen i allt som följer.

`winget install Microsoft.DotNet.SDK.8` — verifiera sedan med `dotnet --version` och
`dotnet build desktop/Vibly.Probe`.

Uppdatera `docs/desktop.md` ("There is no local .NET toolchain on the development machine")
när det är gjort.

---

## Prompten

```
Du ska utreda — inte bygga — den enda öppna frågan i Vibly Desktop.

## Läs först

- docs/architecture.md, särskilt avsnitten "AI detection — SignalStack",
  "Two products, one boundary", "Build order" och "Platform"
- docs/desktop.md i sin helhet
- docs/providers/claude.md — hur turen faktiskt detekteras i webbläsaren idag
- desktop/Vibly.Probe/*.cs och .csproj

Läs dem innan du skriver en rad. De innehåller mätdata och beslut som redan är
fattade, och flera av dem motsäger vad en rimlig gissning skulle säga.

## Läget, kort

Ljudhalvan av desktop-appen är löst och verifierad: WASAPI per process, dB-ramper,
försvar mot spelare som skriver tillbaka sin volym, SMTC-paus som fallback,
identitetsbryggan WASAPI↔SMTC. Rör den inte.

Det som saknas är triggern. docs/desktop.md: "Nothing tells this app that an AI answer
has landed. Detection is a browser problem and the extension is where it is solved; an
app that reaches everything needs an answer to this question that does not exist yet."

Det är den frågan du ska utreda.

## Uppdraget

Mål: **Claude Desktop på Windows.** Hur vet en fristående Windows-process att ett svar
i Claude Desktop har börjat strömma, och att det har tagit slut?

Kartlägg vilka mekanismer som finns, rangordna dem, och föreslå vad som ska mätas
först. Inget mer.

## Ramar som inte är förhandlingsbara

- **Ingen koppling till extensionen.** WebSocket-seamen revs medvetet 2026-09-03
  (se "Two products, one boundary"). Föreslå den inte tillbaka, i någon form.
- **Windows först.** macOS är en separat fråga med egen mätfil.
- **Reglerna är redan skrivna.** Rule 1 (användaren vinner alltid), rule 2 (starta
  inget som inte spelade), grace-fönstret på 1200 ms, duckAt och de två ändarna av en
  tur — allt finns i architecture.md. Din utredning ska visa hur varje kandidat
  levererar de signaler de reglerna kräver, inte uppfinna nya regler.
- **Gissa inte.** Om du inte kan avgöra något utan att köra kod eller inspektera en
  installerad app: skriv att du inte kan avgöra det, och vad som skulle avgöra det.
  Ett "troligen fungerar detta" i den här utredningen kostar veckor senare.

## Vad utredningen ska innehålla

En rangordnad lista över kandidatmekanismer. För varje kandidat:

1. **Vad den läser.** Konkret API, fil, port eller process — inte en kategori.
2. **Vilken tier den motsvarar** i SignalStack-tabellen (1, 1.5, 2 eller 3). Det gör
   den jämförbar med det som redan är mätt i webbläsaren.
3. **Latens mot svarets faktiska slut.** Webbmätningen på claude.ai visade att
   nätverkssignalen låg 0,5–8,9 s före DOM-signalen. Vad motsvarar det här?
4. **Vad som bryter den.** Claude Desktop uppdaterar sig själv. En mekanism som
   bygger på en UI-struktur eller ett internt format går sönder utan förvarning och
   utan felmeddelande — den som bryts tyst är farligare än den som bryts högt.
5. **Vad den kräver av användaren.** Behörighetsdialog, UAC, antivirusvarning,
   manuell inställning. Varje sådant steg är en punkt där installationen avbryts.
6. **Vad som skulle bevisa den.** En körning, ett kommando, ett observerbart utfall.

Avsluta med:

- **Vad du inte kunde avgöra**, och varför.
- **Vilken enda mätning som är mest avgörande** — den som, om den faller, sänker hela
  ansatsen. Ordningen i docs/macos-measurement.md är förebilden: fråga 1 kan sänka
  hela tiern, och då är resten meningslös att mäta.

## Form

Skriv utredningen som ett förslag i chatten, inte som en fil i repot. Den ska läsas
och ifrågasättas innan något av den hamnar i architecture.md.

## Stopp

Skriv ingen produktionskod och ändra ingen befintlig fil i det här varvet. Om du
kommer fram till att en liten mätprob behövs för att svara på något — beskriv den,
bygg den inte. Jag godkänner den separat.
```

---

## Varför prompten ser ut så här

**Den bygger inte.** Du valde "låt prompten utreda först", och underlaget stöder det:
ingen av de tänkbara detekteringsmetoderna på desktop är mätt. En byggprompt hade
producerat trovärdig kod för en metod ingen vet fungerar.

**Den ärver ditt eget arbetssätt.** SignalStack-tabellen, tier-vokabulären och
mätordningen i `macos-measurement.md` är redan din metod. Prompten tvingar in
desktop-utredningen i samma form så att resultaten går att jämföra med det du redan mätt,
istället för att bli en parallell begreppsvärld.

**Den förbjuder tre saker som annars händer.** Att seamen mot extensionen föreslås
tillbaka (den är riven med avsikt och skälen står i arkitekturen). Att ljudlagret byggs om
(det är klart och verifierat). Att osäkerhet formuleras som förslag.

---

## Två saker prompten inte löser

**Steg 6 är fortfarande oavgjort.** `architecture.md` säger uttryckligen att "full state
machine in the app" är skriven under den gamla produktformen, och att det "needs deciding
afresh before it is started — it is no longer obvious that it should exist". Den frågan
hör hemma efter utredningen, inte i den.

**Prenumerationsfrågan står kvar.** Projektdokumentationen har "vad gör desktop-appen värd
en löpande avgift?" som öppen fråga med noteringen att den måste besvaras *innan* appen
byggs. Triggerutredningen besvarar den inte — men den kan ändra svaret. Om detektering på
desktop visar sig kräva löpande underhåll mot en app som uppdaterar sig själv, är just det
underhållet ett rimligt skäl till att produkten kostar per månad.
