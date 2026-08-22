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
    "input": "#prompt-textarea"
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
