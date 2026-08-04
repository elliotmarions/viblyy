# Överlämning — 2026-08-03

Skriven för att läsas kallt på en annan maskin, utan chattfönstret bredvid.
Skrivs över vid nästa överlämning; det som ska överleva hör hemma i
[`architecture.md`](architecture.md) eller [`protocol.md`](protocol.md).

## Det som gjordes

En commit: **`61f0c91` — portsvepet sveper nu bara var femte återförsök.**

Var desktop-kopplingen påslagen men appen avstängd svepte sensorn hela
portintervallet vid varje återförsök, för alltid, och Chrome loggar varje
misslyckad WebSocket som ett rött fel oavsett att vi hanterar den. Fem röda rader
i minuten i ett läge koden själv kallar ett normaltillstånd. Ingen funktion var
trasig — det som gick förlorat var felpanelen, där riktiga fel drunknade.

Nu provas bara den ihågkomna porten mellan svepen. Uppmätt med appen stoppad och
8393 ihågkommen: nio rader över 104 sekunder där gamla koden hade gett tjugofem,
och 1,8 rader i minuten mot 5,0 i vila. Kadensen står i
[`protocol.md`](protocol.md#svepet-och-varför-det-inte-sker-varje-gång).

**Stängd 2026-08-04.** Kadensen var uträknad men aldrig sedd. Nu prövad med
`tools/verify-sweep-cadence.mjs`, som kör den riktiga `portOrder` och `retryDelayMs`:
svep vid runda 1, 6, 11, 16 — jämnt var femte — och exakt fem minuter mellan svepen
när backoffen ligger på taket. Verktyget reproducerar dessutom handmätningens 9 rader
över 104 sekunder och 1,8 rader/min i vila. Det som överlever ligger i
[`protocol.md`](protocol.md#svepet-och-varför-det-inte-sker-varje-gång).

## Vad du behöver göra på den andra maskinen

Tilläggets inställningar bor i `chrome.storage.local` per Chrome-profil och
följer inte med i git. Desktop-kopplingen är alltså avstängd där, och tokenen
måste hämtas om med `flow-probe pair`.

Det har en konsekvens för commiten ovan. Utan ihågkommen port är `remembered`
null, och då blir `order = PORTS` — **fullt svep varje runda, precis som förut.**
Brusminskningen syns först efter första lyckade anslutningen, när en port
sparats. Ser det ut som att ändringen inte gör något är det förmodligen det, inte
en bugg.

`dist/` är ignorerad, så det finns ingen `flow-probe.exe` att köra. Att bygga
kräver .NET 8 SDK — maskinen den här överlämningen skrevs på hade bara en
x86-runtime för .NET 6, så bygget gick inte att göra där.

Det som *inte* är ett problem: `key`-fältet ligger i det spårade manifestet, så
extension-ID:t är `fkfinomohnahlbcnpfaehlhpmelkhdgo` på båda maskinerna och
origin-kontrollen i `LinkServer.cs` går igenom utan justering.

## Kvar att avgöra

`docs/providers/` har egna filer för Claude, ChatGPT och Spotify Web, men inte
för YouTube och YT Music trots att båda är uppmätta. Antingen är per-provider-filer
inte regeln, eller så saknas två. Värt att bestämma innan fler tjänster mäts.

## Nästa steg

Mac-mätningen före steg 6 — klarar macOS dämpning per program via nyare
CoreAudio process tap, eller blir det webbläsare plus paus? Golvet är känt och
säljbart, taket är omätt. Det är den enda öppna frågan som kan ändra
byggordningen, och den kräver hårdvara.

Därefter Chrome Web Store, som väger tyngre än byggordningen anger: tillägget är
den enda delen som fungerar på båda plattformarna.
