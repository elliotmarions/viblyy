# Provider: Copilot (copilot.microsoft.com)

Verified 2026-08-09 with `tools/inspect-ai-provider.js`, logged-in Microsoft account,
Chrome 151, Swedish interface. Two sessions: first three turns (short, long, aborted),
then two long turns to answer what the first run couldn't — the socket's sentinel and the
pauses mid-stream. Until then the tool only sampled every 25th frame.

Conversation IDs below are replaced with `{threadId}`.

## There is no network signal

The answer streams over WebSocket:

```
wss://copilot.microsoft.com/c/api/chat?api-version=2&clientSessionId=…&accessToken=…
```

`chrome.webRequest` does not see WebSocket traffic. Copilot is therefore the second
provider after Claude Code that lacks tier 1 entirely, and the stop button *is* the signal:

```
completion: "dom"
send:       { source: "dom", confirmWithinMs: 0 }
```

`confirmWithinMs: 0` follows from the same thing. There is no completion request that can
confirm a send happened, and the undo in `noteUserSent` would have waited ten seconds for
something that never comes — exactly the bug measured on Claude Code 2026-07-31.

The whole answer arrives as `appendText` events on the socket:

```json
{"event":"appendText","messageId":"…","partId":"…","text":" massivt övertag","id":"68"}
```

## The pattern must NEVER be put on the origin

The temptation is to compensate for the missing network signal with a wide pattern. Two
things on the same origin make that devastating:

| Path | What it is | When it fires |
|---|---|---|
| `/cl/eus-b/collect` | telemetry | eleven times over three turns, during **and** after the stream |
| `/c/api/conversations/{threadId}/autosuggest` | typing suggestions | while you type, **before** Enter |

A pattern on `*://copilot.microsoft.com/*` or on `/c/api/*` catches both and reads them as
ongoing generation. `autosuggest` is the worse of the two: it fires before the message is
even sent.

The cases are in `tools/verify-provider-patterns.mjs`, and the Copilot suite is written as
a guard — every case must fall outside both patterns. If anyone adds a `network` field the
suite goes red.

Other noise in the same window:

| Request | Method | Why it isn't a completion |
|---|---|---|
| `browser.events.data.microsoft.com/OneCollector/1.0/` | POST | telemetry, different host, ~20 times |

## Selectors

```
stopButton: button[data-testid="stop-button"]
input:      textarea[data-testid="composer-input"]
```

Both are `data-testid`, so language-independent. That is not obvious here: the button's
`aria-label` and `title` were **"Avbrottsmeddelande"** on a Swedish machine, so a
label-based selector would have worked only in Swedish. The classes are Tailwind utility
classes that cannot be told apart from other buttons'.

The same `data-testid` ChatGPT uses for its stop button. Coincidence, not kinship — the
providers are matched on different hosts.

## The stop button can flicker at the start of a turn

The turn's most important finding. A send is **sometimes** met with a proof-of-work
challenge — it happened on the first run's first turn and not at all in the second run,
which also started in a new conversation:

```
ws:send     {"event":"send","conversationId":"{threadId}","content":[…]}
ws:message  {"event":"challenge","method":"hashcash","parameter":"2f9608…:1"}
ws:send     {"event":"challengeResponse","token":"1","method":"hashcash"}
ws:send     {"event":"send","conversationId":"{threadId}","content":[…]}   ← the same message again
```

The interface resets the stop button between the two sends:

| Event | After Enter |
|---|---|
| the button appears | 466 ms |
| the button **gone** | 743 ms |
| the button back | 1100 ms |
| the button gone (for real) | 5003 ms |

The gap is **357 ms**. `STOP_SETTLE_MS` in `ai-sensor.js` is 800 ms and absorbs it.

That window was written on a guess — the comment says it was based on Claude Code, where
the button stayed for the whole turn and therefore never exercised it. This is the first
measurement that actually subjects it to a flicker, and the margin is 443 ms.

**Shrink `STOP_SETTLE_MS` and Copilot breaks first**, and the fault doesn't look like a
time window: the music is ducked one second after you press Enter, in a turn that takes
fourteen seconds.

The other four turns had no challenge and a single straight rise — 665–982 ms to the
button, no flicker. **That it strikes intermittently is the reason to take it seriously**,
not to dismiss it: a fault that happens sometimes is harder to understand than one that
always does, just as with YouTube Music's rewrite.

Across five turns the button landed at 466–982 ms after Enter. No warm-up effect — unlike
Claude Code, Gemini and Perplexity, where the first turn was the slow one, the spread here
does not follow the turn order.

## Pauses mid-stream — measured

| | ms |
|---|---|
| Longest pause mid-answer | **2423** (after `partCompleted`) |
| During the web search | 1521 (after `modeSelected`) |
| Longest silence *between* turns | 27250 (ended by `pong`) |

The first two are what matters: pauses well over a second exist in the middle of an ongoing
answer. The heuristic must be off here, and that now rests on measurement rather than on
caution. The 27250 is silence between turns and does not belong in the same comparison.

## The abort isn't on the network

The stop goes over the same socket:

```json
{"event":"stop","conversationId":"{threadId}"}
```

So it is not a request, and there is no URL to match. `abort` is missing from the entry on
purpose.

The click produced the `stop` event after **2 ms** and the button was gone after **66 ms**.
Faster than every other provider — but the number measures DOM against DOM, not against a
stream closing, and is therefore not comparable with Perplexity's 688 ms.

The consequence is the same as for Gemini before its abort measurement: a user abort gets
the usual 1200 ms of headroom instead of silence straight away. Detection holds, only the
sharpness is missing.

## If anyone builds a tier 1.5 tap

The socket is **one** and lives through the whole session, across every turn, held open
with `{"event":"ping"}` every thirty seconds. Opening and closing are therefore **not**
turn boundaries — the same kind of trap as Perplexity's `recent_thread_updates`, but on
WebSocket.

It opens at the **first send**, not at page load: 278 and 347 ms after Enter in the two
measurements.

## The sentinel is `done`

Measured 2026-08-09 in the second run. The shape of a turn:

```
startMessage → [toolExecuting → citation] → appendText × n → partCompleted → done
```

```json
{"event":"done","messageId":"rALGAVnARCtLVhwyX2hcm","id":"537"}
```

Frame 487, followed by 10901 ms of silence. It came **234 ms before** the stop button
disappeared — that is what a tap would win. Modest; the real reason to build a tap here
would be to stop depending on a button that flickers.

**Two traps around the sentinel.**

The first: *the sentinel is not the same as the last frame before silence.* On a
conversation's **first** turn, `titleUpdate` follows `done`, and then `pong` keeps the
socket alive. The report's `ws:idle` for that turn therefore pointed at `titleUpdate`, and
the longest silence in the whole session — 27250 ms — was preceded by a `pong`. A tap that
looks for *silence* instead of for `done` finds the wrong boundary.

The second: the string `done` is short and appears in running text. The sentinel is
`"event":"done"` and nothing shorter.

## One turn is one stream

The web search happens **inside** the same stream:

```json
{"event":"toolExecuting","messageId":"…","tool":{"type":"webSearch","query":""}}
{"event":"citation","messageId":"…","title":"Bästa golfbanor i Sverige 2026…","url":"…"}
```

No separate search requests, so no risk of the music bouncing between the search and answer
steps. The same answer Perplexity gave to the same question.

## What was not measured

**Modes other than `smart`.** All five turns ran in `"mode":"smart"`. Whether a reasoning
mode changes the shape of the stream is unknown.

**About the challenge.** What decides whether a send is met with hashcash or not is not
established — two new conversations the same day gave different outcomes.
