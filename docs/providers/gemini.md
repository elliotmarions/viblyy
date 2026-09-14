# Provider: Gemini (gemini.google.com)

Verified 2026-08-04 with `tools/inspect-ai-provider.js`, logged-in account, **Swedish
interface**. Two sessions: first 4 messages (short, long, long, reasoning), then an abort
session — see [Abort](#abort).

That the interface was in Swedish is not a detail — it is what revealed that Gemini has no
language-independent DOM handles. See [DOM](#secondary-signal--dom).

Conversation IDs below are replaced with `{convId}`.

## Primary signal — network

```
POST https://gemini.google.com/_/BardChatUi/data/assistant.lamda.BardFrontendService/StreamGenerate
```

Match pattern:

```
network: *://gemini.google.com/_/BardChatUi/data/assistant.lamda.BardFrontendService/StreamGenerate*
```

**No `networkExclude` is needed**, unlike both Claude and ChatGPT. The noise does sit under
the same prefix `/_/BardChatUi/data/`, but on `batchexecute` — and the full RPC path to
`StreamGenerate` separates them without help.

Requests in the same window that are NOT completions:

| Request | Method | Why it isn't a completion |
|---|---|---|
| `/_/BardChatUi/data/batchexecute?rpcids=ESY5D` | POST | fires during and after the stream |
| `/_/BardChatUi/data/batchexecute?rpcids=VxUbXb` | POST | several times per turn |
| `/_/BardChatUi/data/batchexecute?rpcids=aPya6c` | POST | several times per turn |
| `/_/BardChatUi/data/batchexecute?rpcids=NkpXw` | POST | **not noise** — it is the abort, see [Abort](#abort) |
| `gemini.gstatic.com/_/boq-bard-web/_/r/*.json` | GET | different host, bundle |
| `play.google.com/log` | POST | telemetry, ~40 calls per session |
| `region1.google-analytics.com/g/collect` | POST | telemetry |

**The pattern must not pin `hl=`.** The URL carries the interface language as a query
parameter — `hl=sv` in the measurement — and an entry that locks it works for one language
only.

The stream goes over **XHR**, not `fetch`. That makes no difference to `chrome.webRequest`,
but it means the inspection tool does no gap analysis on it; see [Untested](#untested).

## Measurements

| Message | Enter→request | Stream closed after send | Chunks | Network before DOM |
|---|---|---|---|---|
| short | 30 ms | 3474 ms | 5 | 532 ms |
| long | 22 ms | 7941 ms | 42 | 778 ms |
| long | 18 ms | 8793 ms | 37 | 231 ms |
| reasoning | 15 ms | 3572 ms | 8 | 797 ms |

1. **The network leads DOM by 231–797 ms** — the same order as Claude, the opposite of
   ChatGPT where DOM is faster. The network is the primary signal here for both reasons: it
   is both the truth about when the stream closed and the faster of the two.

2. **Enter→request is 15–30 ms**, so even steadier than ChatGPT's 5–25 ms and far from
   Claude's range up to 4081 ms. The undo in `noteUserSent` is never needed in practice, but
   `confirmWithinMs: 10000` stays as a safeguard.

3. **The stop button appeared after 2500 ms on the first turn and 290–299 ms on the three
   following ones.** The same pattern as Claude Code, where the first measurement was taken
   before the page was warm. It is unused here, but the value is noted should anyone later
   consider `completion: "dom"`.

## Secondary signal — DOM

```
input: div.ql-editor
```

**No `stopButton`, and that is deliberate.**

Gemini marks the stop button with a localised `aria-label` only — `"Stoppa svar"` in the
measurement. There is no `data-testid`. And the classes cannot be used, because they are
**identical** to the send button's:

```
stop: mdc-icon-button mat-mdc-icon-button mat-mdc-button-base mat-badge mat-unthemed …
send: mdc-icon-button mat-mdc-icon-button mat-mdc-button-base mat-badge mat-unthemed …
```

So there is no language-independent selector to write. The field is only read when
`completion === "dom"` ([`ai-sensor.js`](../../extension/src/content/ai-sensor.js)), and
Gemini has a network signal — so writing in the Swedish string would be dead weight *and* a
trap: the day someone switches `completion` here, detection would quietly stop working for
everyone but Swedish users.

`input` uses Quill's own class for the same reason. The field's `aria-label` is
`"Ange en prompt för Gemini"`, so also localised. The element carries the classes
`ql-editor ql-blank textarea new-input-ui`, and the sibling node `div.ql-clipboard` lacks
`ql-editor` — so `.ql-editor` hits only the real field.

## Abort

Gemini **sends** an abort command. It sits on `batchexecute` with `rpcids=NkpXw` — an RPC
that appeared exactly once in the whole capture.

```
abort: *://gemini.google.com/_/BardChatUi/data/batchexecute*rpcids=NkpXw*
```

The timeline around the click:

| t (ms) | Event |
|---|---|
| 9311 | `StreamGenerate` starts |
| 12263 | `stopbutton:click` |
| **12266** | **`batchexecute?rpcids=NkpXw`** — 3 ms after the click |
| 12791 | the abort answers 200 |
| 14006 | `StreamGenerate` closes, 16 chunks |

**The signal is worth an entry of its own.** The stream lived 1740 ms after the click.
Without `abort`, Viblyy goes to IDLE only once the stream has closed plus the 1200 ms of
headroom — so 2940 ms after the user pressed. With `abort` the headroom is skipped entirely
([`noteAborted`](../../extension/src/background/ai-detector.js)), and the music comes back
the moment the button is pressed.

The pattern doesn't pin the parameter order, so it holds even if `rpcids` moves in the query
string or is batched together with other calls. The RPC id, on the other hand, is Google's:
it can change with a server rollout. If it stops matching, the consequence is merely the old
1200 ms of headroom — not broken detection.

### Only one data point — and why

The session was meant to give two aborts. It gave one.

After the first stop **Gemini's interface stopped sending `StreamGenerate`**. The two
following sends were recorded as `SEND` (Enter in the field was captured) but produced zero
requests over 20 seconds. Nor did the stop button ever disappear from the DOM — there is not
a single `stopbutton:disappear` in the whole capture. The second stop click therefore hit a
button with no stream behind it, and fired only `ESY5D`.

Two consequences, and they pull in different directions:

1. **`abortRpcId` rests on n=1** and deserves confirming the next time someone measures
   Gemini. Published anyway: the RPC id is distinct, never appeared otherwise in the
   capture, and the distance to the click is 3 ms.

2. **It strengthens the decision not to write any `stopButton`.** A button that stays in the
   DOM after the turn has ended would, with `completion: "dom"`, be read as Gemini
   generating forever — and the music would be ducked until the tab was closed. The reason
   before was that the selector is language-dependent; now there is a second, independent
   one.

Viblyy takes no harm from the stuck state: `noteAborted` returns without action when no
requests are in flight, so an abort with no stream is a no-op.

Whether the state is a Gemini bug or deliberate is not established, and it doesn't need to
be — Viblyy reacts to streams, not to the interface being well.

## Registry entry

```json
{
  "id": "gemini",
  "label": "Gemini",
  "match": ["*://gemini.google.com/*"],
  "network": ["*://gemini.google.com/_/BardChatUi/data/assistant.lamda.BardFrontendService/StreamGenerate*"],
  "abort": ["*://gemini.google.com/_/BardChatUi/data/batchexecute*rpcids=NkpXw*"],
  "send": { "source": "dom", "confirmWithinMs": 10000 },
  "dom": { "input": "div.ql-editor" },
  "heuristic": { "enabled": false }
}
```

Published in the registry as **version 9**, 2026-08-04. (Version 8 was the same entry
without `abort`.)

Both patterns are exercised by
[`tools/verify-provider-patterns.mjs`](../../tools/verify-provider-patterns.mjs) against the
registry's own `patternToRegex` — extracted from
[`registry.js`](../../extension/src/background/registry.js) in the test, so the
interpretation cannot drift apart from the code — with the exact URLs from the report:

- the stream hits `network`, even with `hl=en-US`
- the abort hits `abort`, even with the parameter order reversed and in a batch with several `rpcids`
- all the noise (`ESY5D`, `aPya6c`, `VxUbXb`, bundle, telemetry) falls outside both
- `abort` and `network` do not overlap
- a Gemini tab lands on the right provider

## Untested

**Silent pauses mid-answer.** A reasoning prompt was run, but Gemini streams over XHR and
the inspection tool only does gap analysis on `fetch` streams — `xhr:end` carries neither
`maxGapMs`, `longGaps` nor `tail`. We therefore don't know whether Gemini goes silent for
several seconds mid-answer the way Claude's extended thinking does.

That doesn't matter for as long as `heuristic` is off and the network signal is the stream's
actual close. But the heuristic must never be switched on here until it has been measured,
and measuring it first requires the tool to get gap analysis on XHR.

**Sentinel for the MAIN-world tap.** For the same reason no `tail` is captured, so the entry
has no `tap.sentinel`. The tap is switched off for every AI provider today.

**`bard.google.com`** is not part of the pattern. It redirects to `gemini.google.com` today,
but it is not verified that it always does.

## The answer container — the last one measured

```
answerText: .markdown-main-panel .pending
```

Added 2026-09-01. Gemini has the longest silent stretch of any surface here that is not
agentic: a **thinking phase runs before every answer**.

| Turn | Stop button | First answer character |
|---|---|---|
| short | 322 ms | 7996 ms |
| 500 words | 295 ms | 13360 ms |
| web search | 285 ms | 14607 ms |
| stopped during thinking | 306 ms | — |

The request goes out 12–41 ms after Enter, so the headers Viblyy ducks on land within a few
hundred milliseconds. That is between **eight and fifteen seconds** of quiet before there
is anything to read.

**No `answerMinChars`.** The thinking text grows in
`div.thinking-container > div[data-testid="thinking-overlay-content"] > span`, and
`thinking-overlay` is a *sibling* of `structured-content-container` rather than an ancestor
of the markdown panel. Nothing measured writes into the container before the answer — the
same reading as ChatGPT and Perplexity.

### Why not `.markdown-main-panel` on its own

The fourth surface to need this care, and the fourth shape the fault takes.

When a new turn starts, the previous answer is re-rendered into the persistent conversation
container. `div.markdown.markdown-main-panel > p` gained **6368 characters 64 ms after the
third send**, and 2230 characters 121 ms after the fourth. A bare panel selector ducks
there — before the turn it belongs to has thought a single thought.

**Gemini tags text as it arrives.** `p.pending`, `span.pending`, `b.pending`, `ul.pending`,
`li.pending`, `p.animating`, `p.first-token.animating` — and it **drops those classes when
the turn finishes**. Every re-render above landed in a plain `p` with no marker at all.

So `.markdown-main-panel .pending` reaches the answer being written and cannot reach one
already written. It is the same shape as ChatGPT's `.streaming-animation`, arrived at from
the opposite direction. Neither class is hashed.

`tools/verify-stop-selectors.mjs` holds the re-render as `lateGrowth` and fails against the
bare panel.

## Reconfirmed 2026-09-01

**The missing stop button, and the entry was right about why.** The button is
`button[aria-label="Stoppa svar"]` — Swedish, no `data-testid` — and its class string is
byte-identical to the send button's for the whole 160 characters the instrument records.
Both read `mdc-icon-button mat-mdc-icon-button mat-mdc-button-base mat-badge mat-unthemed
mat-badge-overlap mat-badge-above mat-badge-after mat-badge-small mat-badge-hidde[n]`.
There is still no language-independent selector to write.

**The composer.** Its first candidate was `div[aria-label="Ange en prompt för Gemini"]`,
which is localised. `.ql-editor` stands, and `ql-clipboard` was again a sibling without it.

**The abort, with the numbers moved.** The stop click at 3671 ms was followed by
`rpcids=NkpXw` 18 ms later — against 3 ms on 2026-08-04 — and the `StreamGenerate` XHR
closed 522 ms after the click rather than 1740. The signal is still worth its own pattern;
the margin it buys is smaller than it was.

**The send fires twice** in the instrument on Gemini and only here: Enter is seen, and the
send-button click Angular raises from it is seen 4–6 ms later. That is the tool, not the
provider — Viblyy debounces the send — but it is worth writing down before someone reads two
SENDs as two turns.
