# Överlämning — 2026-08-04

Skriven för att läsas kallt på en annan maskin, utan chattfönstret bredvid.
Skrivs över vid nästa överlämning; det som ska överleva hör hemma i
[`architecture.md`](architecture.md), [`protocol.md`](protocol.md) eller
[`providers/`](providers/).

**Allt som behövs finns i git.** Klona, läs vidare här, kör.

## Gemini är klar — men inte publicerad

Avbrottet är mätt. Det ligger på `batchexecute` med `rpcids=NkpXw`, 3 ms efter
stoppklicket, och är inskrivet i registret som **version 9**. Detaljerna och tidslinjen
står i [`providers/gemini.md`](providers/gemini.md#avbrott).

**Det som återstår är publiceringen**, enligt
[`../README.md`](../README.md#hur-registret-uppdateras): kopiera
`extension/src/registry/providers.json` till
[`flow-registry`](https://github.com/elliotmarions/flow-registry), pusha. Versionen är
redan höjd till 9 här — höj den inte igen, men kontrollera att fjärrfilen verkligen
säger 9. En fjärrfil med samma version som den bundlade räknas som redan känd och
ignoreras tyst.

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

## Kvar att avgöra

**Per-provider-filer är nu regeln, i praktiken.** `providers/` har filer för Claude,
ChatGPT, Spotify Web och sedan idag Gemini — men fortfarande inte för YouTube och YT
Music, trots att båda är uppmätta. Frågan från förra överlämningen är alltså besvarad
åt ena hållet utan att någon sagt det högt. Antingen skrivs de två som saknas, eller
så sägs det uttryckligen att musikproviders inte behöver egna filer.

**Web Store kontra distribution i appen.** `architecture.md` säger att distributionen
ligger i appen, inte i Chrome Web Store. Förra överlämningen drog åt andra hållet.
Ikonerna är på plats, så den rena kodblockeraren är borta — men motsättningen behöver
avgöras innan något lämnas in.

## Nästa steg

**Publicera version 9** enligt ovan — Gemini-avbrottet når ingen användare förrän
filen ligger i `flow-registry`.

Sedan **Perplexity och Copilot** med samma metod. Båda ligger redan i katalogen i
`options.js` och i manifestets host permissions, och märks "inte stödd än" tills
registret känner igen dem. Det enda som fattas är registerposten — ingen kodändring.

Ny AI-tjänst är den enda sortens förbättring som når användarna **utan** en
butikslansering: höj registerversionen, pusha, klart inom tolv timmar.

**macOS-mätningen på hårdvara** är fortfarande den enda öppna frågan som kan ändra
byggordningen, och den kräver en Mac. Mät ljudflödet och TCC först — faller den finns
ingen desktop-tier på macOS att bygga, och då är svaret webbläsare plus paus.
