# Provider: ChatGPT (chatgpt.com)

Verifierat 2026-08-03 med ett inline-instrument likvärdigt med
`tools/inspect-ai-provider.js`, inloggat konto, 3 meddelanden (ett kort, ett långt,
ett avbrutet).

Konversations-ID nedan är utbytt mot `{convId}`.

## Primärsignal — nätverk

```
POST https://chatgpt.com/backend-api/f/conversation
content-type: text/event-stream
```

Match-mönster och uteslutning:

```
network:        *://chatgpt.com/backend-api/f/conversation*
networkExclude: *://chatgpt.com/backend-api/f/conversation/*
```

Uteslutningen är formulerad som "allt med ytterligare ett snedstreck", inte som en
lista över kända sökvägar. Completion-strömmen ligger direkt på `/f/conversation`,
så uteslutningen kan aldrig råka träffa den — och den täcker det OpenAI lägger under
prefixet i framtiden utan att posten behöver röras.

Requests i samma fönster som INTE är completions:

| Request | Metod | Varför den inte är en completion |
|---|---|---|
| `/backend-api/f/conversation/prepare` | POST | fyrar inom en sekund från att strömmen stänger — **den farliga** |
| `/backend-api/stop_conversation` | POST | avbrottskommando, se nedan |
| `/backend-api/conversation/{convId}/stream_status` | GET | annan sökväg, matchar inte mönstret |
| `/backend-api/conversation/{convId}/textdocs` | GET | annan sökväg |
| `/backend-api/sentinel/ping` · `chat-requirements/{prepare,finalize}` | POST | bot-kontroll, fyrar flera gånger per tur |
| `/backend-api/apps/sources_dropdown` · `/settings/is_adult` · `/lat/r` | GET/POST | bootstrap |
| `/ces/v1/{t,p,m}` · `/ces/statsc/flush` · `/ces/v1/rgstr` | POST | telemetri, egen prefix |

`prepare` är den som spelar roll. Den ligger under samma prefix som completion, är
POST, och fyrade 19 ms *före* strömmens stängning i det långa fallet och ~150 ms
*efter* i det korta. Utan uteslutningen läses den som att en ny generering börjat, och
musiken kommer tillbaka i samma ögonblick som den skulle dämpas.

## Mätvärden

| Meddelande | Enter→request | Ström stängd efter send | Stopp-knapp borta efter send | Chunks |
|---|---|---|---|---|
| kort | 25 ms | 5166 ms | 4166 ms | 14 |
| långt | 5 ms | 12307 ms | 11995 ms | 56 |
| avbrutet | 16 ms | 4455 ms (fel) | 4507 ms | 18 |

Tre saker att läsa ut ur tabellen:

1. **DOM är snabbare här — tvärtemot Claude.** Stopp-knappen försvann 1000 ms före
   strömmens stängning på det korta svaret och 312 ms före på det långa. Försprånget
   *krymper* med längden i stället för att växa. Hos Claude leder nätverket med
   1068–8891 ms åt andra hållet.

2. **Nätverket är ändå primärsignal.** Det är sanningen om när strömmen faktiskt
   stängde, och halvsekunden extra försvinner i andrummet på 1200 ms som ändå ligger
   där. Att byta till `completion: "dom"` vore att vinna en halv sekund mot att förlora
   ground truth.

3. **Enter→request är pålitligt snabb.** 5–25 ms i alla tre fallen, mot Claudes
   71–4081 ms. Ångerknappen i `noteUserSent` behövs därför i praktiken aldrig här,
   men `confirmWithinMs: 10000` står kvar som skydd.

## Sentinel — för MAIN-world-tappen

Kompletta strömmar avslutas med:

```
data: [DONE]
```

Den avbrutna strömmen saknade den och dog i förtid efter 18 chunks — läsaren fick ett
fel i stället för ett rent slut. Det är vad `chrome.webRequest.onErrorOccurred` fångar,
och detektorn behandlar redan den vägen som ett slut.

## Avbrott

```
abort: *://chatgpt.com/backend-api/stop_conversation*
```

Fyrade 31 ms efter klicket på stopp-knappen. Till skillnad från Claude, där
`stop_response` ligger under samma prefix som completion och därför måste uteslutas,
ligger `stop_conversation` på en egen sökväg — den behöver alltså ingen uteslutning,
bara sitt eget mönster.

## Sekundärsignal — DOM

```
stopButton: button[data-testid="stop-button"]
input:      #prompt-textarea
```

**Båda är språkoberoende**, till skillnad från Claudes `aria-label="Stop response"`.
Mätningen gjordes på ett svenskt gränssnitt där knappens `aria-label` var
"Sluta svara" — hade posten byggts på den hade den slutat fungera för alla andra språk.
`data-testid` och `id` är stabila oavsett språkval.

`#prompt-textarea` är ett `contenteditable`-element. Det finns dessutom en
`textarea[name="prompt-textarea"]` som reserv i DOM:en; sensorns fallback för
redigerbara fält täcker den om id:t någon gång försvinner.

## Registerpost

```json
{
  "id": "chatgpt",
  "label": "ChatGPT",
  "match": ["*://chatgpt.com/*"],
  "network": ["*://chatgpt.com/backend-api/f/conversation*"],
  "networkExclude": ["*://chatgpt.com/backend-api/f/conversation/*"],
  "abort": ["*://chatgpt.com/backend-api/stop_conversation*"],
  "send": { "source": "dom", "confirmWithinMs": 10000 },
  "dom": {
    "stopButton": "button[data-testid=\"stop-button\"]",
    "input": "#prompt-textarea"
  },
  "tap": { "enabled": false, "sentinel": "[DONE]" },
  "heuristic": { "enabled": false }
}
```

`heuristic` är av, som för alla providers med användbar nätverkssignal. Ingen mätning
av tysta pauser mitt i svar gjordes här — ChatGPTs resonemangslägen kan mycket väl ge
samma flerasekunderstystnad som Claudes extended thinking, och heuristiken ska inte
slås på utan att det är uppmätt.

## Otestat

Domänen `chat.openai.com` ingår inte i mönstret. Den omdirigerar till `chatgpt.com`
i dag, men det är inte verifierat att den alltid gör det.
