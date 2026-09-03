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

The recorded worst gap has been revised **upward**: `maxMidStreamGapMs` stood at 3864 ms
from 2026-07-31 and is now **6690 ms**, measured on the agentic turn of 2026-09-01. The
quieter turn of the same capture reached 5774 ms. The field is the argument for the
heuristic tier being off here, so it is corrected upward rather than left at the
friendlier number.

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

## The answer container — why the network is not enough

Measured 2026-08-29 over three turns, the first of them a web search, and confirmed with
a second probe that mirrors `grewInside` in the sensor branch for branch.

The network says when the **turn** started. On a turn that only writes prose those are
the same moment; on a turn that searches the web first they are not:

| From Enter | |
|---|---|
| 25 ms | `POST .../completion` goes out |
| 329 ms | the stop button appears |
| **1293 ms** | **response headers — where Vibly ducked** |
| 2844 ms | the tool row grows: the search |
| **7297 ms** | the first character of the answer |

Six seconds of ducked music for a search nobody was reading. The two other turns in the
same capture lagged by 1939 ms and 228 ms, so the fault scales with how much work the
turn does and vanishes on a turn that does none — which is exactly how it was reported:
"as soon as chat does something".

The answer streams into `span._animating_fp3b6_10` inside `p.font-claude-response-body`
inside `div._blocks_fp3b6_47.standard-markdown`. Two of those three are CSS module
hashes and die on the next rebuild. `.standard-markdown` is the unhashed name, and it is
the same handle Cowork uses — **claude.ai and Cowork share a design system, and
claude-code shares nothing with either.** Three surfaces, three measurements; two of
them happening to agree is not a reason to skip the third.

`workingText` is what makes the threshold safe on the turn that matters: the tools speak
at 1850 ms, after all 82 characters of render warmup and 4.4 seconds before the answer,
so the counter resets and the answer is measured from zero.

### The interleaved turn — measured 2026-09-01

The paragraph above used to end by saying this case was *not* measured: a turn that runs
prose, tools and more prose the way Claude Code does. It is measured now, and it is the
worst reading this provider has produced.

| From Enter | |
|---|---|
| 863 ms | response headers — where Vibly would have ducked |
| 7002 ms | the tool row starts writing |
| 9892, 17021, 20026 ms | three further stretches of tool work |
| **37712 ms** | the first character of the answer |

**Thirty-seven seconds**, six times the previous worst entry in `answerLagsNetworkMs`.
The first turn of the same capture lagged 6575 ms.

The entry behaved throughout, which is why the turn is worth recording even though
nothing had to be fixed:

- `workingText` grew four times during the work and **never after the answer began** —
  the last of them 17.7 seconds ahead of it.
- Nothing grew inside `.standard-markdown` during the whole working phase, so the counter
  met the answer at zero and `answerMinChars: 160` was reached 632 ms after the first
  character.
- `span.timeline-status-layer` — the trap this entry already warns about — grew four
  times, all of them before the answer. It stays unused.

**The `button` in `button[class~="group/row"]` is load-bearing**, and this capture is the
first evidence of it. `a.group/row.flex` grew 65 characters at 13583 ms: a chat-history
link in the sidebar, carrying the same Tailwind group name as the tool row. The selector
names the tag, so it does not match. Worth stating plainly, because a later tidy-up to a
bare `.group/row` would look harmless and would not be — sidebar links grow when the
conversation list updates, which is not bound to the working phase, and `workingText`
raises the music. Whether such a link ever grows mid-answer is not measured; the tag makes
it moot.

**claude is the first provider to carry an answer container alongside a network
pattern**, and the code had no rule for that combination — `onResponseBegan` fired
regardless of the field, so the selector alone would have changed nothing. The rule now
sits in `ai-detector.js`: where a measured `dom.answerText` exists, the headers stand
down and leave `responded` alone so the text can claim the turn. Held by
[`../../tools/verify-answer-outranks-network.mjs`](../../tools/verify-answer-outranks-network.mjs).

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
    "input": "div[data-testid=\"chat-input\"]",
    "answerText": ".standard-markdown",
    "workingText": "button[class~=\"group/row\"], p.pl-1.text-muted",
    "answerMinChars": 160
  },
  "heuristic": { "enabled": false }
}
```

`answerMinChars` is the geometric mean of 120 and 215. The ceiling is measured — the
short answer on the search turn ran to about 215 characters. The floor is not: 82
characters of render warmup were measured, but the number used is Code's ~120-character
narration sentence, carried over as a prior because no captured turn here narrated
before searching. That is the weakest number in the entry and the first one to re-measure
if the music dips while Claude is still talking about what it is going to do.

`tap` is off because `webRequest` suffices for Claude. It is turned on for WebSocket-based
providers, or if Claude ever stops closing the stream promptly.
