# Provider: Perplexity (www.perplexity.ai)

Verified 2026-08-04 with `tools/inspect-ai-provider.js`, logged-in account, 3 messages
(short, long, aborted). The interface was in English despite a Swedish machine.

Conversation IDs below are replaced with `{threadId}`.

## Primary signal — network

```
POST https://www.perplexity.ai/rest/sse/perplexity_ask
```

Match patterns:

```
network: *://www.perplexity.ai/rest/sse/perplexity_ask*
abort:   *://www.perplexity.ai/rest/sse/perplexity_terminate*
```

### The pattern must NEVER be widened to `/rest/sse/*`

This is the provider's most important line. The prefix `/rest/sse/` is not the answer's
alone — under it also sit:

| Path | What it is |
|---|---|
| `perplexity_ask` | **the answer** — the primary signal |
| `perplexity_terminate` | **the abort** — fires when the user hits stop |
| `recent_thread_updates` | long-lived notification, no generation |

`recent_thread_updates` is the trap. In the measurement a single such stream stayed open
for **47 seconds**, spanned three turns and was kept alive with `: ping` every fifteen
seconds — gaps of 14712, 15008 and 15011 ms. A pattern on `/rest/sse/*` would have read
it as ongoing generation and held the music ducked continuously, long after the answers
were done.

Where ChatGPT needed `networkExclude` to tell sibling paths apart, the full path suffices
here. No exclusion is needed — but only for as long as the pattern names `perplexity_ask`
in plain text.

Other noise in the same window, all outside both patterns:

| Request | Method | Why it isn't a completion |
|---|---|---|
| `/rest/visitor/ask-complete` | POST | fires right after the stream, different path |
| `/rest/rate-limit/status` | GET | fires before every send |
| `/rest/thread/list_recent`, `/rest/thread/mark_viewed` | GET/POST | the thread list |
| `/rest/homepage-widgets/upsell`, `/rest/ping`, `/api/auth/session` | GET | background |
| `browser-intake-datadoghq.com`, `sdk-api-v1.singular.net` | POST | telemetry |
| `wss://suggest.perplexity.ai/suggest/ws` | WS | typing suggestions, different host |

## One turn is one stream

Perplexity searches in several steps, but **that happens inside the same SSE stream** —
the tail shows `"search_implementation_mode": "multi_step"`. So there are no separate
search and answer requests, and therefore no risk of the music bouncing mid-turn.

That was the open question going into the measurement, and it is answered on the simple
side.

## Measurements

| Message | Enter→request | Stream closed after send | Chunks | Longest gap | Network before DOM |
|---|---|---|---|---|---|
| short | 10 ms | 2299 ms | 3 | 362 ms | 109 ms |
| long | 6 ms | 16428 ms | 77 | **2405 ms** | 274 ms |
| aborted | 6 ms | 6971 ms | 19 | 1561 ms | 298 ms |

1. **The mid-answer pauses are actually measured.** Unlike Gemini the stream goes over
   `fetch`, so the inspection tool's gap analysis works. The longest gap was 2405 ms —
   below Claude's 3864 ms, but well over a second. `heuristic` is therefore off on
   measurement rather than on caution.

2. **Enter→request is 6–10 ms**, the steadiest of all providers so far.
   `confirmWithinMs: 10000` stays as a safeguard, but is never needed in practice.

3. **The network leads DOM by 109–298 ms**, measured as `stream:end` to
   `stopbutton:disappear`. The same order as Claude and Gemini, the opposite of ChatGPT.

4. **The stop button appeared after 2059 ms on the first turn and 1105–1161 ms on the
   following ones** — the same warm-up pattern as Claude Code and Gemini.

## Secondary signal — DOM

```
input: #ask-input
```

An **id**, so language-independent. A better handle than both Claude (English
`aria-label`) and Gemini (Quill class). The composer had no competing candidate in the
capture.

**No `stopButton`**, for the same reason as Gemini. The button carries the `aria-label`
`"Stop response (Esc)"` and no `data-testid`; the classes are Tailwind utility classes
(`reset interactable select-none …`) that identify nothing.

The label was **in English despite a Swedish machine**, which suggests Perplexity does
not localise its interface — but that is not verified, and the field is only read when
`completion === "dom"` anyway. Writing in an English string that may turn out to be
localised would be the same trap the Gemini entry avoids.

## Abort

Perplexity has an **explicit abort command** on a path of its own:

| t (ms) | Event |
|---|---|
| 62280 | `perplexity_ask` starts |
| 68539 | `stopbutton:click` |
| **68557** | **`POST /rest/sse/perplexity_terminate`** — 18 ms after the click |
| 68819 | the abort answers 200 |
| 69245 | `perplexity_ask` closes |

The stream lived 688 ms after `terminate` fired. Without `abort`, Viblyy goes to IDLE only
once the stream has closed plus the 1200 ms of headroom — so 1888 ms later than
necessary.

**The tail of an aborted stream is indistinguishable from a finished one.** Both end with
`"status": "COMPLETED"`, `"final_sse_message": true` and `event: end_of_stream`. A
sentinel-based tap could therefore not have told them apart. Of no consequence today —
the tap is off for every AI provider — but it is the reason the abort is read on the
network and not on the tail.

Measured once. Unlike Gemini there is no reason to distrust the number: the path is
called `perplexity_terminate` in plain text, it appeared only at the stop click, and it
is not an opaque RPC id that can change in a rollout.

## Registry entry

```json
{
  "id": "perplexity",
  "label": "Perplexity",
  "match": ["*://www.perplexity.ai/*"],
  "network": ["*://www.perplexity.ai/rest/sse/perplexity_ask*"],
  "abort": ["*://www.perplexity.ai/rest/sse/perplexity_terminate*"],
  "send": { "source": "dom", "confirmWithinMs": 10000 },
  "dom": { "input": "#ask-input" },
  "tap": { "enabled": false, "sentinel": "end_of_stream" },
  "heuristic": { "enabled": false }
}
```

Published in the registry as **version 10**, 2026-08-04.

The patterns are exercised by
[`tools/verify-provider-patterns.mjs`](../../tools/verify-provider-patterns.mjs) against
the registry's own `patternToRegex`, with the URLs unchanged from the report: the stream
hits `network`, the abort hits `abort`, `recent_thread_updates` falls outside both, all
the noise falls outside, and the patterns do not overlap.

## Untested

**Pro / Research.** The account had no Pro, so the reasoning mode is unmeasured. What was
measured was `pro_search_mode: "auto"` with `subscription_tier: null`. A Pro answer may
have longer silent pauses than the 2405 ms measured here, and could in the worst case
split the turn into several streams — which would be the only thing that changes the
entry. Measure it before `heuristic` is ever switched on.

**`perplexity.ai` without `www`.** The measurement was on `www.perplexity.ai`, and both
the manifest and the entry pin that host. The site redirects there today, but it is not
verified that it always does.

**Sentinel for the MAIN-world tap.** `end_of_stream` is noted, but is shared with
`recent_thread_updates` and does not tell an abort from a finished answer. The tap is
switched off for every AI provider today.

## The answer container — the widest gap measured here

```
answerText: .prose p
```

Added 2026-09-01. Perplexity searches before **every** answer, so unlike the other
surfaces there is no turn without a working phase and the fault never hides. Measured
over three turns with `tools/inspect-ai-provider.js`, Chrome 151:

| Turn | SSE headers | First answer character | Early by |
|---|---|---|---|
| plain question | 2366 ms | 6148 ms | 3782 ms |
| multi-step search | 2131 ms | 30366 ms | **28235 ms** |
| stopped halfway | 6444 ms | — | — |

Twenty-eight seconds on the second, where the search was 93 % of the turn.

### Why not `.prose`

The obvious container is `div.prose.dark:prose-invert`, and it would be a **regression**
rather than a fix.

KaTeX hydrates lazily and long after its own turn has closed. `span.katex-display` inside
an **earlier** turn's `.prose` gained 96 characters at a time on seventeen occasions
spread over 39 seconds — and one of those landed **101 ms after the next send**. Under
`.prose` that is a duck 101 ms into a turn whose answer was half a minute away: earlier
than the 2131 ms headers it was meant to replace.

The re-mount guard in `ai-sensor.js` does not catch it. That rule covers a container
*arriving whole* and asks whether it is the newest on the page. This is growth **inside**
a container that was already there — a different branch — and the older turn is the newest
`.prose` on the page anyway while the new turn has written nothing.

`.prose p` works because the maths is not in a paragraph: it sits in
`.prose > div.overflow-x-auto > div > span.katex-display`. Every character of both
measured answers arrived in a `p` — directly, or inside `strong`, `span.citation.inline`
and the `p` within `li`.

**The cost** is a turn answered entirely in a table or a formula. It would never announce
and would fall back to the end of the turn. Perplexity can afford that because it has a
network completion signal, unlike the tier 2 surfaces. Not measured — no captured turn was
shaped that way.

**No `answerMinChars`.** Nothing grew inside `.prose p` before the answer on any of the
three turns; the search steps write to `span.min-w-0.truncate` inside a hashed
`_sharedDuration_orhia_1` wrapper, well outside the prose. Measured floor zero, the same
reading as ChatGPT.

`tools/verify-stop-selectors.mjs` holds the KaTeX path as `lateGrowth` and fails against
`.prose`. It is the first fixture to need that third category: a path that is neither the
answer nor the working phase, but an old answer re-rendering.

## Perplexity does localise — correcting 2026-08-04

The entry used to say the opposite. It read an English `"Stop response (Esc)"` on a Swedish
machine and inferred that Perplexity does not localise.

Measured 2026-09-01 on the same kind of machine, the button is
`button[aria-label="Stoppa svar (Esc)"]` — **Swedish**. The inference was drawn from a
single reading and it did not hold.

`stopButton` therefore stays unset, but for a better reason than before: the only handle
the element offers is a localised label, and the classes around it are shared Tailwind
utilities. It costs nothing here — the field is read only when `completion` is `"dom"`,
and Perplexity is tier 1.

The abort is reconfirmed: the stop click at 14936 ms, `perplexity_terminate` out 15 ms
later, the stream closing 390 ms after that. `#ask-input` is reconfirmed as the composer,
and it is still an id.
