# Provider: ChatGPT (chatgpt.com)

Verified 2026-08-03 with an inline instrument equivalent to
`tools/inspect-ai-provider.js`, logged-in account, 3 messages (one short, one long,
one aborted).

Conversation IDs below are replaced with `{convId}`.

## Primary signal — network

```
POST https://chatgpt.com/backend-api/f/conversation
content-type: text/event-stream
```

Match pattern and exclusion:

```
network:        *://chatgpt.com/backend-api/f/conversation*
networkExclude: *://chatgpt.com/backend-api/f/conversation/*
```

The exclusion is written as "anything with one more slash", not as a list of known
paths. The completion stream sits directly on `/f/conversation`, so the exclusion can
never hit it by accident — and it covers whatever OpenAI puts under the prefix in the
future without the entry having to be touched.

Requests in the same window that are NOT completions:

| Request | Method | Why it isn't a completion |
|---|---|---|
| `/backend-api/f/conversation/prepare` | POST | fires within a second of the stream closing — **the dangerous one** |
| `/backend-api/stop_conversation` | POST | abort command, see below |
| `/backend-api/conversation/{convId}/stream_status` | GET | different path, doesn't match the pattern |
| `/backend-api/conversation/{convId}/textdocs` | GET | different path |
| `/backend-api/sentinel/ping` · `chat-requirements/{prepare,finalize}` | POST | bot check, fires several times per turn |
| `/backend-api/apps/sources_dropdown` · `/settings/is_adult` · `/lat/r` | GET/POST | bootstrap |
| `/ces/v1/{t,p,m}` · `/ces/statsc/flush` · `/ces/v1/rgstr` | POST | telemetry, own prefix |

`prepare` is the one that matters. It sits under the same prefix as the completion, is
a POST, and fired 19 ms *before* the stream closed in the long case and ~150 ms *after*
in the short one. Without the exclusion it reads as a new generation having started, and
the music comes back at the very moment it should be ducked.

## Measurements

| Message | Enter→request | Stream closed after send | Stop button gone after send | Chunks |
|---|---|---|---|---|
| short | 25 ms | 5166 ms | 4166 ms | 14 |
| long | 5 ms | 12307 ms | 11995 ms | 56 |
| aborted | 16 ms | 4455 ms (error) | 4507 ms | 18 |

Three things to read out of the table:

1. **DOM is faster here — the opposite of Claude.** The stop button disappeared 1000 ms
   before the stream closed on the short answer and 312 ms before on the long one. The
   lead *shrinks* with length instead of growing. With Claude the network leads by
   1068–8891 ms the other way.

2. **The network is still the primary signal.** It is the truth about when the stream
   actually closed, and the extra half second disappears into the 1200 ms of headroom
   that is there anyway. Switching to `completion: "dom"` would be winning half a second
   against losing ground truth.

3. **Enter→request is reliably fast.** 5–25 ms in all three cases, against Claude's
   71–4081 ms. The undo in `noteUserSent` is therefore never needed here in practice,
   but `confirmWithinMs: 10000` stays as a safeguard.

## Sentinel — for the MAIN-world tap

Complete streams end with:

```
data: [DONE]
```

The aborted stream lacked it and died early after 18 chunks — the reader got an error
instead of a clean end. That is what `chrome.webRequest.onErrorOccurred` catches, and
the detector already treats that path as an end.

## Abort

```
abort: *://chatgpt.com/backend-api/stop_conversation*
```

Fired 31 ms after the click on the stop button. Unlike Claude, where `stop_response`
sits under the same prefix as the completion and therefore has to be excluded,
`stop_conversation` sits on a path of its own — so it needs no exclusion, only its own
pattern.

## Secondary signal — DOM

```
stopButton: button[data-testid="stop-button"]
input:      #prompt-textarea
```

**Both are language-independent**, unlike Claude's `aria-label="Stop response"`. The
measurement was made on a Swedish interface where the button's `aria-label` was
"Sluta svara" — had the entry been built on that it would have stopped working for every
other language. `data-testid` and `id` are stable whatever language is chosen.

`#prompt-textarea` is a `contenteditable` element. There is also a
`textarea[name="prompt-textarea"]` as a backup in the DOM; the sensor's fallback for
editable fields covers it should the id ever disappear.

The capture of 2026-09-01 did **not** re-read the composer. Its only candidate was
`div[aria-label="Chatta med ChatGPT"]` — Swedish, and useless as a selector for exactly
the reason above. The id is neither confirmed nor refuted by that run; sends worked
throughout it, which is weaker evidence than a reading and is recorded as such.

## Answer container — where the answer is written

```
answerText: .streaming-animation
```

Added 2026-09-01. Under `duckAt: on-response-start` the duck used to fire on the response
headers, and headers say the turn began rather than that the answer did. Measured over
three turns with `tools/inspect-ai-provider.js`, Chrome 151:

| Turn | Headers after send | First answer character | Early by |
|---|---|---|---|
| one line | 889 ms | 1521 ms | 632 ms |
| 3243 characters | 693 ms | 970 ms | 277 ms |
| web search + chart | 767 ms | 3227 ms | 2460 ms |
| reasoning, no tools | 920 ms | 2368 ms | 1448 ms |
| reasoning + search | 794 ms | 11117 ms | **10323 ms** |

The last two are from a second capture the same day; see **Reasoning turns** below.

The fault scales with how much work the turn does — the same shape Claude had, at a
tenth of the scale, because this search took two seconds where Claude's took six.

**`.streaming-animation` and not `.markdown`.** The answer streams into
`div.streaming-animation.markdown` and is swapped for `div.markdown.prose` when the turn
ends, measured at 9483 ms on turn 2 and 5547 ms on turn 3. Only the in-flight answer
carries `streaming-animation`. That matters for the reason it mattered on Cowork:
`.markdown.prose` holds every previous answer in the transcript, so `.markdown` alone
would match answers this turn never wrote. Neither class is hashed —
`wcDTda_prosemirror-parent` and `YlkxtG_TransitionItem` in the same capture are, and are
avoided as everywhere else.

**No `answerMinChars`, and that is a reading rather than an omission.** On Cowork and
Claude the field exists because narration and answer share the markup. Here they do not:
the working narration is a 33-character `span.loading-shimmer-tertiary` in a sibling
subtree at 1383 ms, and the search result is a `recharts` widget under
`div.puik-root.not-prose`, which the class name says outright. Nothing measured writes
into the answer container before the answer, so the threshold falls to 1 in
`ai-sensor.js` — announce the first character. The shortest real answer in the capture
ran to about 17 characters, which a threshold carried over from Claude would have
silenced entirely.

**No `workingText`, now on n=2.** `span.loading-shimmer-tertiary.text-token-text-tertiary`
grew once per tool turn and never after the answer: 33 characters at 1383 ms in the first
capture, 61 at 2989 ms in the second — 1844 ms and 8128 ms ahead of the answer. Good
candidate, wrong measurement: neither turn interleaved prose, tools and more prose, so
nothing shows what it does *after* an answer has begun. That is the direction the field
fails in, and it is how `session-status-line` broke Cowork twice. With the threshold at 1
there is no counter for it to reset either.

## Reasoning turns

Measured 2026-09-01, second capture, and it is what the missing `answerMinChars` rests on.
The turn rendered ChatGPT's chain-of-thought interface — `data-testid="cot-v5-tool-icon-pile"`,
`cot-v5-favicon`, and `button[aria-label="Söker på 2 webbplatser"]` — and the reasoning
quota fell from 2 to 1 across the preceding turn.

**Not one character of the thinking phase landed inside `.streaming-animation`.** For 10.3
seconds it went to sibling subtrees instead:

| Grew at | Path | Chars |
|---|---|---|
| 2086 ms | `div.fKQ0lq_Layout > div.fKQ0lq_TransitionItem` | 107 |
| 2903 ms | `span[data-testid="cot-v5-tool-icon-pile"]` | 15 |
| 2989 ms | `span.loading-shimmer-tertiary` | 61 |
| 3275 ms | `button[aria-label="Söker på 2 webbplatser"]` | 66 |

So the container is clean for narration, tools **and** thinking. That is the strongest case
any provider in this registry has for shipping without a threshold.

The chain-of-thought containers are CSS module hashes — `fKQ0lq_Layout`,
`fKQ0lq_TransitionItem`, `YlkxtG_TransitionItem`, `WlXitW_TransitionGroupChild` — so none of
them is a handle. The `cot-v5` testids beside them are the unhashed names, and they are the
place to start if `workingText` is ever measured properly.

Maths and tables are answer content and land inside the container as they should:
`span[role="math"]` with its `span.katex-display` at 3045 ms, and
`div.group.TyagGW_tableContainer` at 14886 ms. The hashed table class sits *inside* the
answer rather than being a handle for it, so it costs nothing.

`tools/verify-stop-selectors.mjs` holds the measured DOM paths as a fixture, split by
which phase of the turn they grew in, and asserts the selector against both halves.

## Registry entry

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
    "input": "#prompt-textarea",
    "answerText": ".streaming-animation"
  },
  "tap": { "enabled": false, "sentinel": "[DONE]" },
  "heuristic": { "enabled": false }
}
```

`heuristic` is off, as for every provider with a usable network signal. No measurement
of silent pauses mid-answer was made here — ChatGPT's reasoning modes may well produce
the same multi-second silence as Claude's extended thinking, and the heuristic must not
be switched on without that being measured.

## Untested

The domain `chat.openai.com` is not part of the pattern. It redirects to `chatgpt.com`
today, but it is not verified that it always does.

**An interleaved turn** — prose, then tools, then more prose, the way Claude Code writes.
Both tool turns captured so far put the work before the answer and nothing after. It is
the case `workingText` would be set on, and the one that would show whether the answer
container stays clean when the model goes back to work mid-answer.

**An abort.** The 2026-09-01 capture has no stopped turn; the `abort` pattern rests on
the measurement of 2026-08-03.
