# Provider: Claude (claude.ai)

Verifierat 2026-07-29 med `tools/inspect-ai-provider.js`, Chrome 150, 4 meddelanden
(två korta, ett avbrutet, ett långt med extended thinking).

Alla ID:n nedan är utbytta mot platshållare. Fångsten innehöll organisations-UUID,
konversations-UUID och kontoinnehåll — inget av det hör hemma i ett repo.

## Primärsignal — nätverk

```
POST https://claude.ai/api/organizations/{orgId}/chat_conversations/{convId}/completion
content-type: text/event-stream
```

Match-mönster:

```
*://claude.ai/api/organizations/*/chat_conversations/*/completion*
```

Mönstret måste sluta på `/completion`. Under samma prefix ligger flera requests som
INTE är completions, varav en är POST och därmed lätt att förväxla:

| Request | Metod | Varför den inte är en completion |
|---|---|---|
| `.../chat_conversations/{id}/title` | POST | titelgenerering, fyrar ~1,4 s efter send |
| `.../chat_conversations/{id}/stop_response` | POST | avbrottskommando |
| `.../chat_conversations/{id}?tree=True&...` | GET | omhämtning av tråden efter svar |
| `/api/organizations/{id}` · `/memory` · `/memory/settings` | GET | bootstrap |
| `/api/organizations/{id}/notification/preferences` | GET | bootstrap |
| `/api/organizations/{id}/artifacts/{id}/versions` | GET | artifacts |
| `/api/organizations/{id}/skills/list-skills` | GET | bootstrap |
| `/api/event_logging/v2/batch` | POST | telemetri |
| `browser-intake-*.datadoghq.com` · `a-api.anthropic.com/v1/{m,b}` | POST | telemetri, annan origin |

Ett löst mönster som `.../chat_conversations/*` skulle träffa `title` och
`stop_response` och ducka på fel signal.

## Mätvärden

| Meddelande | Enter→request | `stream:end` efter send | Stopp-knapp borta efter send | Nätverk snabbare |
|---|---|---|---|---|
| kort | 84 ms | 5678 ms | 6746 ms | 1068 ms |
| kort | 80 ms | 2048 ms | 2720 ms | 672 ms |
| avbruten | 71 ms | 6952 ms | 7424 ms | 472 ms |
| lång + thinking | **4081 ms** | 93537 ms | 102428 ms | **8891 ms** |

TTFB till headers: 979–1308 ms. Gap mellan sista chunk och stängd ström: 52–92 ms.

Två saker att läsa ut ur tabellen:

1. **DOM är alltid långsammare, och kollapsar på långa svar.** Nio sekunders
   eftersläpning gör stopp-knappen oanvändbar som primärsignal.
2. **Enter→request är inte pålitligt snabb.** 71–84 ms i tre fall, 4081 ms i det
   fjärde. Därför återupptas musiken på DOM-send och inte på request-start.
   Se [`../architecture.md`](../architecture.md) om asymmetrin.

## Sentinel — för MAIN-world-tappen

Kompletta strömmar avslutas med:

```
event: message_stop
data: {"type":"message_stop"}
```

Den avbrutna strömmen saknar den och slutar mitt i ett `thinking_summary_delta`,
följt av `AbortError: BodyStreamBuffer was aborted`. Tappen kan alltså skilja
*färdigt* från *avbrutet*; `webRequest` kan inte. Båda ska ducka — skillnaden är
enbart diagnostik.

## Extended thinking — varför heuristik-tiern är avstängd här

Det avbrutna meddelandet gav **2 nätverks-chunks på 6881 ms**, mitt i
`thinking_summary_delta`. Det finns alltså flerasekunders nätverkstystnad mitt i ett
pågående svar. En "inga uppdateringar på 800 ms → klart"-heuristik hade dämpat
musiken mitt i resonemanget.

Heuristik-tiern används inte för Claude. För providers som saknar nätverkssignal
måste tröskeln ligga kring 15 s, inte under en sekund.

## Sekundärsignal — DOM

```
stopButton: button[aria-label="Stop response"]
input:      div[data-testid="chat-input"]
```

Stopp-knappen dyker upp 412–486 ms efter send (4441 ms i det långa fallet) och är
ett äkta ARIA-attribut, inte en genererad klass. Inmatningsfältet har `data-testid`,
vilket är det stabilaste vi kan hoppas på.

Svagheten: `aria-label` är på engelska. Byter du UI-språk i Claude ändras strängen
och selektorn slutar matcha. Eftersom detta bara är fallback accepterar vi det, men
det är en av de poster som ska kunna fixas med en registeruppdatering utan ny
installation.

## Registerpost

```json
{
  "id": "claude",
  "label": "Claude",
  "match": ["*://claude.ai/*"],
  "network": ["*://claude.ai/api/organizations/*/chat_conversations/*/completion*"],
  "tap": { "enabled": false, "sentinel": "message_stop" },
  "send": { "source": "dom", "confirmWithinMs": 10000 },
  "dom": {
    "stopButton": "button[aria-label=\"Stop response\"]",
    "input": "div[data-testid=\"chat-input\"]"
  },
  "heuristic": { "enabled": false }
}
```

`tap` är avstängd eftersom `webRequest` räcker för Claude. Den slås på för
WebSocket-baserade providers, eller om Claude någon gång slutar stänga strömmen
prompt.
