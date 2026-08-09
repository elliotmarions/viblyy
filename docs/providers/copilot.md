# Provider: Copilot (copilot.microsoft.com)

Verifierat 2026-08-09 med `tools/inspect-ai-provider.js`, inloggat Microsoft-konto,
Chrome 151, 3 meddelanden (kort, långt, avbrutet). Gränssnittet var svenskt.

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

## Stopp-knappen flimrar i turens början

Turens viktigaste fynd. Första sändningen i en ny konversation möts av en
proof-of-work-utmaning:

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

Turerna två och tre hade ingen utmaning och en enda rak uppgång — 721 respektive
727 ms till knappen, inget flimmer. Uppvärmningsmönstret är alltså omvänt mot Claude
Code, Gemini och Perplexity, där just den första turen var den tröga.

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
`{"event":"ping"}` som hållning (mätt vid 39, 69 och 99 sekunder). Öppning och
stängning är alltså **inte** turgränser — samma sorts fälla som Perplexitys
`recent_thread_updates`, fast på WebSocket.

Turen börjar med `startMessage` och byggs av `appendText`. **Vilket event som avslutar
den är omätt**: vid mätningen loggade inspektionsscriptet var 25:e meddelande, och
slutet föll mellan proverna. Mät det innan någon skriver en sentinel.

Verktyget kan svara nu. `inspect-ai-provider.js` räknar sedan 2026-08-09 gapen på
varje frame och loggar ett `ws:idle` med ramen som låg **före** varje tystnad över
1000 ms — alltså turens sista event, oavsett om det råkar vara ett stickprov. Kör om
körningen nedan och läs `sockets[0]` och `ws:idle` i rapporten.

## Vad som inte mättes

**Pauser mitt i strömmen.** De gap som syns i rapporten (28–268 ms) är stickprov var
25:e meddelande, inte maxvärden. Utan betydelse i dag eftersom heuristiken är av, men
det betyder att vi inte vet om Copilot går tyst i flera sekunder mitt i ett svar.
Samma lucka som Gemini har, och den måste stängas innan heuristiken någonsin slås på
här.

Också det går att svara på nu: `sockets[].maxGapMs` i rapporten är räknat på varje
frame, inte på stickproven.

**Andra lägen än `smart`.** Alla tre turerna gick i `"mode":"smart"`. Om ett
resonemangsläge ändrar strömmens form är okänt.
