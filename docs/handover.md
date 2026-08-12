# Överlämning — 2026-08-04

Skriven för att läsas kallt på en annan maskin, utan chattfönstret bredvid.
Skrivs över vid nästa överlämning; det som ska överleva hör hemma i
[`architecture.md`](architecture.md), [`protocol.md`](protocol.md) eller
[`providers/`](providers/).

**Allt som behövs finns i git.** Klona, läs vidare här, kör.

## Perplexity är klar

Uppmätt, inskriven och **publicerad som version 10** i
[`flow-registry`](https://github.com/elliotmarions/flow-registry). Strömmen är
`/rest/sse/perplexity_ask`, avbrottet `/rest/sse/perplexity_terminate` (18 ms efter
klicket), composern `#ask-input`. Detaljerna står i
[`providers/perplexity.md`](providers/perplexity.md).

**Det viktiga att inte glömma:** mönstret får aldrig breddas till `/rest/sse/*`. Under
samma prefix ligger `recent_thread_updates`, en avisering som låg öppen i 47 sekunder
över tre turer. Matchar den network hålls musiken dämpad kontinuerligt.

Pro saknades, så resonemangsläget är omätt — det är det enda som kan ändra posten.

## Gemini är klar och publicerad

Avbrottet är mätt. Det ligger på `batchexecute` med `rpcids=NkpXw`, 3 ms efter
stoppklicket, och är inskrivet i registret som **version 9**. Detaljerna och tidslinjen
står i [`providers/gemini.md`](providers/gemini.md#avbrott).

Version 9 är publicerad i
[`flow-registry`](https://github.com/elliotmarions/flow-registry) och byte-för-byte
identisk med den bundlade filen här. Användarna får den inom tolv timmar; den som inte
vill vänta hämtar direkt med knappen längst ned på inställningssidan.

Två saker ur mätningen som är värda att bära vidare:

**Avbrottet vilar på n=1.** Sessionen skulle ge två mätpunkter men gav en: efter det
första stoppet slutade Geminis gränssnitt skicka `StreamGenerate` helt, och de två
följande sändningarna gav noll requests. Bekräfta RPC-id:t nästa gång någon ändå mäter
Gemini. Faller det är följden bara det gamla andrummet på 1200 ms, inte trasig
detektion.

**Stopp-knappen försvann aldrig ur DOM:en** under hela fångsten. Det är ett andra,
oberoende skäl att aldrig skriva in en `stopButton` för Gemini — med
`completion: "dom"` hade en kvarliggande knapp lästs som att Gemini genererar för
alltid.

**Mät på det språk maskinen har.** Byt inte till engelska för mätningens skull. Att
gränssnittet var svenskt är precis det som avslöjade att Gemini saknar
språkoberoende DOM-handtag; ett engelskt `aria-label` hade sett stabilt ut och inte
varit det.

## Det som gjordes 2026-08-04

**macOS-frågan är avgränsad.** Process taps (14.4+) räcker i princip till dämpning per
program, men en tap fångar ljud — den reglerar det inte. Konstruktionen blir tap med
mute → aggregerad enhet → egen gain i en IO-callback, och den är nu bevisad att gå att
bygga: `tools/macos-probe/` kör i CI och rapporterar två ingångskanaler ur tappen.
Resonemanget och de tre riskerna står i
[`architecture.md`](architecture.md#plattform).

**Portsvepets kadens är stängd.** Var uträknad men aldrig sedd; nu prövad med
`tools/verify-sweep-cadence.mjs`, som kör den riktiga koden. Svep vid runda 1, 6, 11,
16 och exakt fem minuter mellan svepen i insvängt läge.

**Tillägget har ikoner.** Källan är `extension/icons/flow.svg`; PNG:erna genereras med
`python3 tools/build-icons.py`. Redigera aldrig en PNG för hand.

**`FLOW.stop()` slutade förstöra mätningen.** Den gjorde `delete window.FLOW` och tog
med sig enda referensen till data. Rapporten läggs nu undan i `FLOW_REPORT` först.

## Vad du behöver göra på den andra maskinen

Tilläggets inställningar bor i `chrome.storage.local` per Chrome-profil och följer
inte med i git. Desktop-kopplingen är alltså avstängd där, och tokenen måste hämtas
om med `flow-probe pair`.

Utan ihågkommen port blir `remembered` null, och då sveps hela portintervallet varje
runda. Brusminskningen från `61f0c91` syns först efter första lyckade anslutningen.
Ser det ut som att ändringen inte gör något är det förmodligen det.

Ladda om tillägget på `chrome://extensions` för att få den bundlade version 9. Vill du
inte vänta på tolvtimmarshämtningen finns en knapp längst ned på inställningssidan som
hämtar registret direkt.

`dist/` är ignorerad, så det finns ingen `flow-probe.exe` att köra. Att bygga kräver
.NET 8 SDK — maskinen den här överlämningen skrevs på hade ingen alls, och Windows-
delen byggs därför bara i GitHub Actions.

Det som *inte* är ett problem: `key`-fältet ligger i det spårade manifestet, så
extension-ID:t är `fkfinomohnahlbcnpfaehlhpmelkhdgo` på båda maskinerna och
origin-kontrollen i `LinkServer.cs` går igenom utan justering.

## Avgjort sedan förra överlämningen

Båda frågorna som stod öppna här är stängda, och svaren bor i `architecture.md`. Det
här är bara pekare — läs dem inte härifrån.

**Per-provider-filer — avgjord 2026-08-09.** Regeln gäller alla uppmätta providers,
också musikprovidrarna, och `providers/` blev komplett när YouTube och YT Music fick
sina filer. En provider utan mätning behöver ingen fil. Se
[`architecture.md`](architecture.md#varje-uppmätt-provider-har-en-egen-fil).

**Web Store kontra distribution i appen — avgjord 2026-08-12.** Tillägget är produkten
och lämnas in till Chrome Web Store; Flow Desktop blir ett tillval som hämtas från
produktsidan. Skälen står i
[`architecture.md`](architecture.md#distributionen-ligger-i-tillägget) och ska läsas
därifrån, inte härifrån. Det som återstår är utförandet: parkopplingen ska inte
erbjudas i en butiksbyggd version förrän appen går att ladda ner.

## Nästa steg

**Copilot** med samma metod som Gemini och Perplexity. Den ligger redan i katalogen i
`options.js` och i manifestets host permissions, och märks "inte stödd än" tills
registret känner igen den. Det enda som fattas är registerposten — ingen kodändring.

Ta med lärdomen från de två mätningarna: **lägg stoppet sist**. På Gemini låste sig
gränssnittet efter avbrottet och tog med sig halva sessionen; på Perplexity låg stoppet
sist och allt kom med.

Ny AI-tjänst är den enda sortens förbättring som når användarna **utan** en
butikslansering: höj registerversionen, pusha, klart inom tolv timmar.

**macOS-mätningen på hårdvara** är fortfarande den enda öppna frågan som kan ändra
byggordningen, och den kräver en Mac. Mät ljudflödet och TCC först — faller den finns
ingen desktop-tier på macOS att bygga, och då är svaret webbläsare plus paus.
