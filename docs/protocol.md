# Protokollet mellan sensorn och appen

Byggt i steg 4. Sensorn (Chrome-tillägget) är klient, desktop-appen är server.
Transporten och skälen till valet står i [`architecture.md`](architecture.md#transport--localhost-websocket).

```
ws://127.0.0.1:<port>/flow
```

## Porten

Servern binder första lediga porten i **8393–8397** och skriver ned vilken det blev.
Sensorn sparar den port som fungerade senast och provar den först.

Att komma ihåg porten är inte prestanda, det är läsbarhet: Chrome loggar varje
misslyckad WebSocket som ett rött fel i konsolen oavsett att vi hanterar det, så en
blind svep genom hela intervallet ger fem röda rader varje gång appen är nere.

En fast port hade varit enklare att dokumentera och sämre att leva med: en upptagen
port är ett normaltillstånd på en utvecklingsmaskin, och felet den ger — "appen svarar
inte" — pekar åt fel håll.

### Svepet, och varför det inte sker varje gång

Sedan 2026-08-03 sveper sensorn resten av intervallet bara vid **var femte**
återförsök. Däremellan provas enbart den ihågkomna porten.

Minnet av porten hjälper nämligen bara när appen svarar. Är den nere sveptes hela
intervallet ändå, varje återförsök, för alltid — med backoffen på sitt tak blev det
fem röda rader i minuten i ett läge koden själv beskriver som normalt. Riktiga fel
drunknar i den mängden, vilket är hela kostnaden; ingen funktion var trasig.

Utfallet i vila: **1,8 rader i minuten i stället för 5** — fyra enkelförsök och ett
svep per femminutersperiod.

Priset ligger i ett enda fall. Har appen flyttat till en annan port hittas den inte
förrän nästa svep, alltså upp till ungefär fem minuter. Startar den på sin vanliga
port ansluter sensorn inom en minut precis som förut, och porten flyttar bara om
något annat hunnit ta den.

Hela intervallet sveps alltid vid workerstart och när kopplingen slås på, så en
nyparad app märker ingenting av detta.

**Verifierat 2026-08-04.** Att kadensen återvänder till svep var femte runda var
uträknat men aldrig sett — och stämde det inte hade en flyttad port aldrig hittats
igen förrän tillägget laddades om, ett fel som ser ut som att kopplingen bara slutat
fungera. `tools/verify-sweep-cadence.mjs` importerar `portOrder` och `retryDelayMs`
ur `desktop-link.js` och kör dem, alltså koden som faktiskt körs och inte en kopia av
resonemanget:

| | Utfall |
|---|---|
| Svep vid runda | 1, 6, 11, 16 — jämnt var femte |
| Väggklocka mellan svep, insvängt | 300 s, alltså **exakt** fem minuter |
| Första fönstret | 9 röda rader över 104 s |
| I vila | 1,8 rader/min mot 5,0 för gamla koden |

De två sista raderna är samma tal som mättes för hand med appen stoppad när
ändringen gjordes. Att modellen träffar handmätningen på pricken är det som gör de
uträknade talen ovan trovärdiga.

## Handskakningen

Två kontroller. Ingen av dem räcker ensam, och det är hela poängen:

| Kontroll | Stoppar | Stoppar inte |
|---|---|---|
| `Origin` = `chrome-extension://<vårt ID>` | vilken webbsida som helst — headern sätts av webbläsaren och kan inte förfalskas av en sida | ett annat **program** på maskinen, som skriver vilken header det vill |
| Token i första meddelandet | program utan läsrätt till tokenfilen | en sida — om Origin inte kontrollerades och token läckt |

Origin prövas **före** uppgraderingen: en avvisad anslutning ska aldrig ha varit en
WebSocket ens ett ögonblick. Fel origin ger `403`, fel sökväg `404`.

Token jämförs i fast tid. En jämförelse som avbryter vid första felaktiga tecknet
läcker hur långt en gissning kom.

Kommer inget `hello` inom **3 sekunder** stängs anslutningen med `1008`.

Klienten öppnar:

```json
{ "type": "hello", "token": "…", "client": "chrome-extension", "version": "0.1.0" }
```

Servern svarar `welcome`, eller `{ "type": "error", "code": "bad-token" }` följt av
stängning.

`welcome.sources` är det appens vakt hunnit mäta, aldrig en mätning gjord på plats:
en enumerering kostar sekunder på en maskin med många utenheter, och handskakningen
har fem att röra sig på. Listan är därför tom de första sekunderna efter att appen
startat. Tom betyder "vet inte än", inte "inget spelar" — `status` ger hela listan
när den behövs.

## Token

Genereras vid appens första start — 32 byte ur en kryptografisk källa, base64url — och
ligger kvar mellan omstarter. En token som roterade vid varje start hade tvingat fram
ny parkoppling varje gång appen startar om.

```
%LOCALAPPDATA%\Flow\link.json
```

Arvet från profilen bryts när filen skrivs, så varken `Administrators` eller `SYSTEM`
står kvar i ACL:en. Token är det enda som skiljer sensorn från vilket annat program
som helst på maskinen.

Sensorn kan inte läsa filer. Användaren kör `flow-probe pair`, kopierar värdet och
klistrar in det under **Flow Desktop** i tilläggets inställningar. Det är ett
medvetet handgrepp — alternativet, att appen skriver token någonstans tillägget kan
läsa, gör den läsbar för allt annat också.

## Meddelanden

Alla är JSON-objekt med `type`. Kommandon från sensorn bär ett `id`; svaret bär samma
`id` tillbaka. Uteblir svaret inom 5 sekunder ger sensorn upp på just det kommandot —
en desktop-app som tiger får aldrig hindra att musiken i webbläsaren dämpas.

**`id` är ett tal.** Appen läser fältet bara när `ValueKind` är `Number` och svarar
annars `id: null` — svaret kommer, men går inte att para ihop med sin fråga, och den som
frågade väntar ut sina fem sekunder i onödan. Tillägget skickar `nextId++`. Uppmätt
2026-08-15 med en klient som skickade en sträng.

### Sensorn → appen

| `type` | Fält | Betyder |
|---|---|---|
| `hello` | `token`, `client`, `version` | handskakning, alltid först |
| `duck` | `volume` (0–1, en *andel*), `fadeMs` | dämpa allt som spelar utanför webbläsaren |
| `restore` | `fadeMs` | ta tillbaka det vi själva dämpat |
| `pause` | — | pausa via SMTC i stället för att dämpa — tilläggets pausläge |
| `resume` | — | spela igen, men bara det vi själva pausade |
| `status` | — | ögonblicksbild av ljudkällorna |
| `ping` | — | håller anslutningen och MV3-workern vid liv |

**`volume` är en andel av det som spelar, inte en nivå att sänka till.** 0.15 betyder
"dämpa till 15 % av källans nuvarande volym", och räknas per källa: två spelare på
olika volym dämpas till olika tal ur samma faktor. Sensorn skickar användarens
inställning rakt av, och båda lagren läser den likadant — webblagret sedan 2026-08-12,
appen sedan 2026-08-14. Skälen står i
[`architecture.md`](architecture.md#dämpningsnivån-är-en-andel-inte-ett-golv).

Fram till dess läste appen talet som ett absolut golv och returnerade utan åtgärd när
processen redan låg under det, alltså precis det tysta nollanrop webblagret hade före
sitt byte: en nedskruvad skrivbordsspelare dämpades inte, och det rapporterades som en
lyckad dämpning. Samma tal betydde två olika saker beroende på om musiken spelade i en
flik eller i en app.

### Appen → sensorn

| `type` | Fält |
|---|---|
| `welcome` | `app`, `protocol`, `sources` |
| `ack` | `of`, och `affected`, `restored` respektive `resumed`. `duck` bär dessutom `pausedInstead`, `restore` bär `resumed` för det fallbacken pausat |
| `status` | `port`, `clients`, `sources` |
| `pong` | — |
| `error` | `code` (`bad-token`, `unknown-command`) |

En källa i `sources`:

```json
{ "pid": 12345, "name": "Spotify", "device": "Högtalare", "volume": 0.8,
  "playing": true, "browser": false }
```

`browser: true` betyder att appen ser källan men aldrig rör den — webbläsare mixar
allt fliksljud i en gemensam session, så en dämpning där hade träffat videomöten
också. De styrs inifrån sidan i stället. Sensorn listar dem inte i gränssnittet, men
behöver dem för att kunna skilja "ingen musik" från "musiken ligger i en flik".

## Vad som *inte* ligger här

Ingen state-maskin. Kommandon utförs som de kommer, och appen har inget minne av
varför. Regel 1 — användaren vinner alltid — bevakas ännu bara i webblagret. Att
flytta beslutet till appen är steg 6.

Ingen förhandlad fallback. Att en dämpning inte bet är inget sensorn får veta i tid att
göra något åt — se nedan, appen tar det steget själv.

## Fallbacken när dämpningen inte biter

En spelare som skriver tillbaka sin egen volym går inte att sänka. Efter `duck`
kontrollerar appen därför om värdet står kvar, tar tillbaka det upp till tre gånger,
och pausar sedan källan via SMTC i stället. Den pausen bokförs som appens egen, så
`restore` tar tillbaka den — annars hade fallbacken lämnat musiken avstängd.

Beslutet ligger i appen, inte hos sensorn, och det är inte den state-maskin som är
steg 6. Appen får inget minne av *varför* den dämpade, bara av vad den själv gjorde —
samma sorts bokföring som volymen-innan-dämpning redan är. Att i stället rapportera
tillbaka och vänta på ett `pause` hade kostat en rundresa mitt i en fade, och sensorn
hade ändå inte kunnat svara något annat.

Bara spelarens eget gamla värde räknas som att den bråkar. Ligger volymen någon
annanstans var det användarens hand, och då släpper vi källan helt — regel 1 utan egen
logik för den.

Det gäller **appen**. Webblagret gjorde likadant fram till 2026-08-03, då YouTube visade
att antagandet inte håller: den spelaren lägger tillbaka sitt eget sparade värde, inte
det som gällde före dämpningen, och föll därför igenom som användarens hand varje gång.
Tappen har sedan dess en värdeagnostisk gren för providers markerade
`reassertWhileDucked` — se
[`architecture.md`](architecture.md#när-spelaren-lägger-tillbaka-sitt-eget-värde).

`ReassertAsync` är oförändrad och har samma blinda fläck kvar. Ingen mätning säger att
någon skrivbordsspelare beter sig så, men `flow-probe fight` kan heller inte visa det:
motparten håller processen på just dess gamla volym, alltså precis det den värdebaserade
regeln förutsätter. Otillräckligt i ett lager, oprövat i det andra.

Kopplingen mellan lagren är svårare än den ser ut. WASAPI ger processnamn, SMTC ger
`AppId`, och de delar ingen identitet. För en skrivbordsinstallation räcker namnet:
`Spotify.exe` utan ändelse är precis WASAPI:s `Spotify`. För samma app installerad från
Microsoft Store finns ingen likhet alls — `Spotify` mot
`SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify`.

Bryggan är paketfamiljen, och den ligger redan i data vi har: WASAPI-sessionens
identifierare bär sökvägen till exe:n, och mappen under `WindowsApps\` heter
`Namn_Version_Arkitektur__UtgivarId`. Paketfamiljen är `Namn_UtgivarId`, vilket är
exakt det SMTC skriver före utropstecknet. Träffar varken namn eller familj får källan
ingen fallback, och det syns i loggen som "gick varken att dämpa eller pausa".

Webblagret gör samma sak för sin del: `ducking-unsupported` från tappen pausar fliken,
och `restore` startar den igen. Två lager, samma steg, inget gemensamt beslut.

Undantaget är en provider med `reassertWhileDucked`. Där rättar tappen spelaren i
stället för att ge upp, så `ducking-unsupported` uteblir och fliken pausas aldrig.
Fallbacken finns kvar men är onåbar för just de tjänsterna.

Att prova den kräver en spelare som bråkar, och ingen av dem vi haft gör det spontant.
`flow-probe fight <pid>` är motparten: den håller en process på sin volym i trettio
sekunder. Låt ett svar bli klart under tiden, så syns hela kedjan i serverloggen —
tre försök, sedan paus.

Verifierat 2026-08-01 mot Spotify från Microsoft Store, två turer i följd: dämpning,
tre försök, uppgivande, paus via SMTC — och `återupptog 1 pausad(e)` vid nästa skick.
Motparten rapporterade 75 återskrivningar, alltså en spelare som verkligen höll emot.

## Flera klienter

Servern tar emot flera anslutningar samtidigt — två webbläsare, eller en flik som just
laddats om innan den gamla anslutningen hunnit dö. Fades serialiseras bakom en semafor:
två samtidiga ramper mot samma process ger hackigt ljud och en förlorad ursprungsvolym.

Volymen-innan-dämpning bokförs per process i appen, inte per anslutning. Två sensorer
som dämpar samma Spotify ska inte kunna få två olika uppfattningar om vad "tillbaka"
betyder.
