# Provider: Claude (claude.ai)

Verified 2026-07-29 with `tools/inspect-ai-provider.js`, Chrome 150, 4 messages (two
short, one aborted, one long with extended thinking).

All IDs below are replaced with placeholders. The capture contained an organisation
UUID, a conversation UUID and account content — none of which belongs in a repo.

## Primary signal — network

```
POST https://claude.ai/api/organizations/{orgId}/chat_conversations/{convId}/completion
content-type: text/event-stream
```

Match pattern:

```
*://claude.ai/api/organizations/*/chat_conversations/*/completion*
```

The pattern has to end in `/completion`. Under the same prefix sit several requests that
are NOT completions, one of them a POST and therefore easy to confuse:

| Request | Method | Why it isn't a completion |
|---|---|---|
| `.../chat_conversations/{id}/title` | POST | title generation, fires ~1.4 s after send |
| `.../chat_conversations/{id}/stop_response` | POST | the abort command |
| `.../chat_conversations/{id}?tree=True&...` | GET | refetching the thread after an answer |
| `/api/organizations/{id}` · `/memory` · `/memory/settings` | GET | bootstrap |
| `/api/organizations/{id}/notification/preferences` | GET | bootstrap |
| `/api/organizations/{id}/artifacts/{id}/versions` | GET | artifacts |
| `/api/organizations/{id}/skills/list-skills` | GET | bootstrap |
| `/api/event_logging/v2/batch` | POST | telemetry |
| `browser-intake-*.datadoghq.com` · `a-api.anthropic.com/v1/{m,b}` | POST | telemetry, another origin |

A loose pattern like `.../chat_conversations/*` would hit `title` and `stop_response` and
duck on the wrong signal.

## Measurements

| Message | Enter→request | `stream:end` after send | Stop button gone after send | Network faster |
|---|---|---|---|---|
| short | 84 ms | 5678 ms | 6746 ms | 1068 ms |
| short | 80 ms | 2048 ms | 2720 ms | 672 ms |
| aborted | 71 ms | 6952 ms | 7424 ms | 472 ms |
| long + thinking | **4081 ms** | 93537 ms | 102428 ms | **8891 ms** |

TTFB to headers: 979–1308 ms. Gap between the last chunk and the stream closing: 52–92 ms.

Two things to read out of the table:

1. **The DOM is always slower, and collapses on long answers.** Nine seconds of lag makes
   the stop button unusable as a primary signal.
2. **Enter→request is not reliably fast.** 71–84 ms in three cases, 4081 ms in the fourth.
   That is why the music resumes on the DOM send and not on the request start. See
   [`../architecture.md`](../architecture.md) on the asymmetry.

## Sentinel — for the MAIN world tap

Complete streams end with:

```
event: message_stop
data: {"type":"message_stop"}
```

The aborted stream lacks it and ends mid `thinking_summary_delta`, followed by
`AbortError: BodyStreamBuffer was aborted`. The tap can therefore tell *finished* from
*aborted*; `webRequest` cannot. Both should duck — the difference is diagnostics only.

## Extended thinking — why the heuristic tier is off here

The aborted message gave **2 network chunks over 6881 ms**, mid
`thinking_summary_delta`. So there is multi-second network silence in the middle of a
running answer. A "no updates for 800 ms → done" heuristic would have ducked the music
mid reasoning.

The heuristic tier is not used for Claude. For providers without a network signal the
threshold has to sit around 15 s, not below one second.

## Secondary signal — DOM

```
stopButton: button[aria-label="Stop response"]
input:      div[data-testid="chat-input"]
```

The stop button appears 412–486 ms after send (4441 ms in the long case) and is a genuine
ARIA attribute, not a generated class. The input field has a `data-testid`, which is the
most stable thing we can hope for.

The weakness: `aria-label` is in English. Change the UI language in Claude and the string
changes and the selector stops matching. Since this is only a fallback we accept it, but
it is one of the entries that must be fixable with a registry update without a reinstall.

## Registry entry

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

`tap` is off because `webRequest` suffices for Claude. It is turned on for WebSocket-based
providers, or if Claude ever stops closing the stream promptly.
