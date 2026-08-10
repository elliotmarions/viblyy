# Provider: Copilot (copilot.microsoft.com)

Verifierat 2026-08-09 med `tools/inspect-ai-provider.js`, inloggat Microsoft-konto,
Chrome 151, svenskt gränssnitt. Två sessioner: först tre turer (kort, långt,
avbrutet), sedan två långa turer för att svara på det den första körningen inte kunde
— socketens sentinel och pauserna mitt i strömmen. Verktyget mätte bara var 25:e frame
fram till dess.

Konversations-ID nedan är utbytt mot `{threadId}`.

## Det finns ingen nätverkssignal

Svaret strömmar över WebSocket:

```
wss://copilot.microsoft.com/c/api/chat?api-version=2&clientSessionId=…&accessToken=…
```

`chrome.webRequest` ser inte WebSocket-trafik. Copilot är därför den andra providern
efter Claude Code som saknar tier 1 helt, och stopp-knappen *är* signalen:

```
completion: "dom"
send:       { source: "dom", confirmWithinMs: 0 }
```

`confirmWithinMs: 0` följer av samma sak. Det finns ingen completion-request som kan
bekräfta att ett skick blev av, och ångerknappen i `noteUserSent` hade väntat tio
sekunder på något som aldrig kommer — precis buggen som mättes upp på Claude Code
2026-07-31.

Hela svaret kommer som `appendText`-event på socketen:

```json
{"event":"appendText","messageId":"…","partId":"…","text":" massivt övertag","id":"68"}
```

## Mönstret får ALDRIG läggas på origin

Frestelsen är att kompensera för den saknade nätverkssignalen med ett brett mönster.
Två saker på samma origin gör det förödande:

| Sökväg | Vad den är | När den fyrar |
|---|---|---|
| `/cl/eus-b/collect` | telemetri | elva gånger under tre turer, under **och** efter strömmen |
| `/c/api/conversations/{threadId}/autosuggest` | skrivförslag | medan du skriver, **före** Enter |

Ett mönster på `*://copilot.microsoft.com/*` eller på `/c/api/*` fångar båda och läser
dem som pågående generering. `autosuggest` är den värre av de två: den fyrar innan
meddelandet ens är skickat.

Fallen står i `tools/verify-provider-patterns.mjs`, och Copilot-sviten är skriven som
en spärr — varje fall ska falla utanför båda mönstren. Lägger någon till ett
`network`-fält går sviten röd.

Övrigt brus i samma fönster:

| Request | Metod | Varför den inte är en completion |
|---|---|---|
| `browser.events.data.microsoft.com/OneCollector/1.0/` | POST | telemetri, annan värd, ~20 gånger |

## Selektorer

```
stopButton: button[data-testid="stop-button"]
input:      textarea[data-testid="composer-input"]
```

Båda är `data-testid`, alltså språkoberoende. Det är inte självklart här: knappens
`aria-label` och `title` var **"Avbrottsmeddelande"** på svensk maskin, så en
label-baserad selektor hade fungerat bara på svenska. Klasserna är
Tailwind-verktygsklasser som inte går att skilja från andra knappars.

Samma `data-testid` som ChatGPT använder för sin stopp-knapp. Sammanträffande, inte
släktskap — providrarna matchas på olika värdar.

## Stopp-knappen kan flimra i turens början

Turens viktigaste fynd. En sändning möts **ibland** av en proof-of-work-utmaning —
det hände i första körningens första tur och inte alls i andra körningen, som också
började i en ny konversation:

```
ws:send     {"event":"send","conversationId":"{threadId}","content":[…]}
ws:message  {"event":"challenge","method":"hashcash","parameter":"2f9608…:1"}
ws:send     {"event":"challengeResponse","token":"1","method":"hashcash"}
ws:send     {"event":"send","conversationId":"{threadId}","content":[…]}   ← samma meddelande igen
```

Gränssnittet nollställer stopp-knappen mellan de två sändningarna:

| Händelse | Efter Enter |
|---|---|
| knappen syns | 466 ms |
| knappen **borta** | 743 ms |
| knappen tillbaka | 1100 ms |
| knappen borta (på riktigt) | 5003 ms |

Luckan är **357 ms**. `STOP_SETTLE_MS` i `ai-sensor.js` är 800 ms och absorberar den.

Det fönstret var skrivet på en gissning — kommentaren säger att det byggde på Claude
Code, där knappen låg kvar hela turen och alltså aldrig prövade det. Det här är den
första mätningen som faktiskt utsätter det för ett flimmer, och marginalen är 443 ms.

**Krymps `STOP_SETTLE_MS` går Copilot sönder först**, och felet ser inte ut som ett
tidsfönster: musiken dämpas en sekund efter att du tryckt Enter, i en tur som tar
fjorton sekunder.

Övriga fyra turer hade ingen utmaning och en enda rak uppgång — 665–982 ms till
knappen, inget flimmer. **Att det slår intermittent är skälet att ta det på allvar**,
inte att avfärda det: ett fel som inträffar ibland är svårare att förstå än ett som
alltid gör det, precis som med YouTube Musics återskrivning.

Över fem turer låg knappen på 466–982 ms efter Enter. Ingen uppvärmningseffekt — till
skillnad från Claude Code, Gemini och Perplexity, där just den första turen var den
tröga, följer spridningen här inte turordningen.

## Pauser mitt i strömmen — mätta

| | ms |
|---|---|
| Längsta paus mitt i ett svar | **2423** (efter `partCompleted`) |
| Under webbsökningen | 1521 (efter `modeSelected`) |
| Längsta tystnad *mellan* turer | 27250 (avslutas av `pong`) |

De två första är det som betyder något: pauser långt över en sekund finns mitt i ett
pågående svar. Heuristiken ska vara av här, och det står nu på mätning i stället för
på försiktighet. De 27250 är tystnad mellan turer och hör inte hemma i samma jämförelse.

## Avbrottet ligger inte på nätverket

Stoppet går över samma socket:

```json
{"event":"stop","conversationId":"{threadId}"}
```

Det är alltså ingen request, och det finns ingen URL att matcha. `abort` saknas i
posten med flit.

Klicket gav `stop`-eventet efter **2 ms** och knappen var borta efter **66 ms**.
Snabbare än alla andra providers — men talet mäter DOM mot DOM, inte mot en ström som
stänger, och är därför inte jämförbart med Perplexitys 688 ms.

Följden är densamma som för Gemini före sin abort-mätning: ett användaravbrott får det
vanliga andrummet på 1200 ms i stället för tystnad direkt. Detektionen håller, bara
skärpan saknas.

## Om någon bygger en tier 1.5-tap

Socketen är **en** och lever genom hela sessionen, över alla turer, med
`{"event":"ping"}` som hållning var trettionde sekund. Öppning och stängning är
alltså **inte** turgränser — samma sorts fälla som Perplexitys
`recent_thread_updates`, fast på WebSocket.

Den öppnas vid **första sändningen**, inte vid sidladdning: 278 och 347 ms efter
Enter i de två mätningarna.

## Sentineln är `done`

Mätt 2026-08-09 i andra körningen. Turens form:

```
startMessage → [toolExecuting → citation] → appendText × n → partCompleted → done
```

```json
{"event":"done","messageId":"rALGAVnARCtLVhwyX2hcm","id":"537"}
```

Frame 487, följd av 10901 ms tystnad. Den kom **234 ms före** att stopp-knappen
försvann — det är vad en tap skulle vinna. Blygsamt; det verkliga skälet att bygga en
tap här vore att slippa vara beroende av en knapp som flimrar.

**Två fällor kring sentineln.**

Den första: *sentineln är inte detsamma som sista ramen före tystnad.* På en
konversations **första** tur följer `titleUpdate` efter `done`, och sedan ligger
`pong` och håller socketen vid liv. Rapportens `ws:idle` för den turen pekade därför
på `titleUpdate`, och den längsta tystnaden i hela sessionen — 27250 ms — föregicks av
en `pong`. Ett tap som letar efter *tystnad* i stället för efter `done` hittar fel
gräns.

Den andra: strängen `done` är kort och förekommer i löptext. Sentineln är
`"event":"done"` och inget kortare.

## En tur är en ström

Webbsökningen sker **inuti** samma ström:

```json
{"event":"toolExecuting","messageId":"…","tool":{"type":"webSearch","query":""}}
{"event":"citation","messageId":"…","title":"Bästa golfbanor i Sverige 2026…","url":"…"}
```

Inga separata sök-requests, alltså ingen risk att musiken studsar mellan sök- och
svarssteg. Samma svar som Perplexity gav på samma fråga.

## Vad som inte mättes

**Andra lägen än `smart`.** Alla fem turerna gick i `"mode":"smart"`. Om ett
resonemangsläge ändrar strömmens form är okänt.

**Om utmaningen.** Vad som avgör om en sändning möts av hashcash eller inte är inte
utrett — två nya konversationer samma dag gav olika utfall.
