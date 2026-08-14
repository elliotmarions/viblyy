# Överlämning — endast för commit `fd88f37`

**Radera den här filen när testerna nedan är körda.** Den beskriver ett läge, inte
kunskap. Står `git log -1` på något annat än `fd88f37`, eller är kryssrutorna nedan
ifyllda, är filen falsk och ska bort — inte uppdateras.

Det är därför den förra överlämningen togs bort i `281a2e3`: den skrevs över varje
session, stod kvar på ett nio dagar gammalt läge och pekade ut fel nästa steg. Allt som
ska överleva testerna hör hemma i [`architecture.md`](architecture.md) och ligger redan
där — den här filen upprepar det inte, den pekar bara.

## Läget

Gren `claude/latest-update-1bd4d8`, två commits ovanpå `main` (`cdd908b`):

| Commit | Vad |
|---|---|
| `cd4fe65` | Handen mitt i en dämpning flyttar grunden i stället för att nolla den — webblagret |
| `fd88f37` | Appen läste dämpningsnivån som ett golv i stället för en andel — desktop-lagret |

Skälen står i architecture.md under
[Handen flyttar grunden](architecture.md#handen-flyttar-grunden-inte-dämpningen) och
[Dämpningsnivån är en andel](architecture.md#dämpningsnivån-är-en-andel-inte-ett-golv).
Läs dem först — resten av den här filen förutsätter dem.

**Mätt:** webblagret, via `node tools/verify-duck-rebase.mjs` (7 fall, faller på 5 mot
gammal kod). Hela sviten `tools/verify-*.mjs` är grön.

**Kompilerat:** appen, i CI —
[run 31816948590](https://github.com/elliotmarions/flow/actions/runs/31816948590), grön.
Projektet har `TreatWarningsAsErrors`, så grönt betyder också noll varningar.

**Oprövat:** allt som kräver öron och en Windows-mixer. Det är det som står nedan.

## Det som ska testas

### Webblagret

- [ ] **Grunden flyttar med handen.** Höj musiken mitt i en dämpning och läs av direkt:
      `duckedByUs: true` och `volumeBeforeDuck ≈ volume / 0.15`. Är den `false` och
      `volumeBeforeDuck: null` släppte Flow taget, alltså gammalt beteende.
- [ ] **Andelen står still över turer.** Efter höjningen ska nästa dämpning landa på
      15 % av den *nya* grunden. Det var det som kröp nedåt för varje meddelande förut.

Läs av med, i service workerns konsol:

```js
const els = async () => (await flowStatus()).agents.flatMap(a => a.elements ?? []);
await els()
```

Läs `volume` därifrån och inte Spotifys reglage — spelaren lägger en perceptuell kurva
mellan reglaget och elementet, uppmätt 40 % på skärmen ≈ 0.086 i elementet.

Delvis rapporterat 2026-08-14: nivån man drar till blir den som gäller under turen,
vilket är rätt beteende. Men samma mening beskriver också det gamla felet, så det är
siffrorna ovan som avgör — inte upplevelsen.

### Appen

Kör utan tillägget. Appen bokför per process **i minnet**, så duck och restore måste
ske i samma körning; `flow-probe duck` följt av `flow-probe restore` är två processer
och andra kommandot gör därför ingenting.

- [ ] **Golvet är borta.** Ställ spelaren under 15 % i Windows mixer, kör
      `flow-probe list` för pid och sedan `flow-probe duck <pid> 0.15`. Utskriften
      `Volym nu:` ska vara ~15 % av där den stod, inte oförändrad. Oförändrad = golvet
      kvar, alltså det tysta nollanropet.
- [ ] **Höjning mitt i en tur.** `flow-probe demo` dämpar, väntar 5 s och tar tillbaka.
      Dra upp spelaren i mixern under de fem sekunderna. Uppgången ska gå till din nya
      nivå; loggen säger `nivån flyttad under turen — tillbaka till N % i stället`.
- [ ] **Fällan.** `flow-probe demo` igen, utan att röra någonting. Loggen ska **inte**
      säga `grunden flyttas till N %`.

Sista raden är den enda som kan kräva kodändring, och den är hela skälet till att den
står här: se
[När spelaren lägger tillbaka sitt eget värde](architecture.md#när-spelaren-lägger-tillbaka-sitt-eget-värde).
Kort: ombaseringen kan inte skilja en hand från en spelare som skriver tillbaka sitt
eget värde, för appen har avläsningar var 400:e ms och inga händelser. Gissar den fel
tar den musiken tillbaka **högre** än den började. Ingen mätning säger att någon
skrivbordsspelare gör det — den loggraden utan att någon rört ett reglage är fyndet.

## Innan du börjar, på en ny maskin

- **Tillägget laddas okompakterat.** Ingen nedladdning finns; `git checkout` grenen och
  peka `chrome://extensions` → Läs in okompakterat på mappen `extension`.
  `manifest.json` står kvar på `0.1.0` och bumpas inte, så versionsnumret säger
  ingenting om vilken kod som ligger bakom — saknas nyckeln `volumeBeforeDuck` i
  `await els()` är det gammal kod.
- **Content scripts återinjiceras inte.** Efter omladdning av tillägget måste musik-
  och AI-fliken laddas om, annars kör de kvar gamla tappen.
- **Appen kan inte nås från tillägget.** Registret bär `desktop.available: false`
  (version 13), vilket både döljer parkopplingen och stoppar anslutningsförsöken. En
  kedja tillägg → app kräver att registeradressen längst ned på inställningssidan
  pekar på en fil där fältet är sant. Testprotokollet ovan går därför runt tillägget.
- **Ingen .NET lokalt.** Utvecklingsmiljön har ingen kedja och når inte
  `builds.dotnet.microsoft.com`. Appen kompileras i CI: workflowen `desktop.yml` har
  `workflow_dispatch` och kan köras på vilken gren som helst, artefakten heter
  `flow-probe`.

## Om testerna går igenom

Radera den här filen, och för in resultaten som mätningar i architecture.md — särskilt
raden **Oprövat i appen** under
[Appen ser bara en bråkdel av rörelserna](architecture.md#appen-ser-bara-en-bråkdel-av-rörelserna),
som räknar upp exakt de tre punkterna ovan.
