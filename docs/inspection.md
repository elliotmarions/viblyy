# Step 0 — inspecting AI providers

The purpose is to fill the provider registry with **verified** endpoints and selectors.
Nothing in the registry may come from guesses.

## How to run it

1. Open the AI service in Chrome (start with `claude.ai`).
2. Open devtools (`F12`) → the **Console** tab.
3. Chrome blocks pasted code the first time. Type `allow pasting` + Enter if it asks.
4. Paste the whole contents of
   [`tools/inspect-ai-provider.js`](../tools/inspect-ai-provider.js).
5. Send **three messages**, and vary them — it is the variation that reveals where the
   signal is weak:
   - a short one ("hi") → a short stream
   - a long one ("write 500 words about X") → a long stream
   - one where you **press stop** halfway → shows what an abort looks like
   - if the service has extended thinking: one that triggers it → shows what long silent
     pauses mid-answer look like. That is the most dangerous case for us.
6. Run `VIBLY.summary()` for a quick check that the capture made sense.
7. Run `copy(VIBLY.report())` — the report lands on the clipboard. Paste it back to me.
8. `VIBLY.stop()` when you are done.

`summary()` is not the report. It writes an overview to the console so you can see the
capture made sense, but it contains neither URLs nor a timeline — so none of what the
registry entry is built from. A screenshot of `summary()` cannot be turned into a
provider.

If you run `stop()` without having run `report()`, the report is put aside in
`VIBLY_REPORT`, so `copy(VIBLY_REPORT)` works afterwards. That was not the case before
2026-08-04: back then `stop()` took the only reference to the measurement with it, and a
session of eight messages was lost in one call.

What *cannot* be rescued is a reloaded page. The script only lives in the loaded page.

Don't reload the page between messages; the script only lives in the loaded page.

## What the script does

It wraps `fetch`, `XMLHttpRequest` and `WebSocket` and timestamps when a stream
**closes** — that is the signal we build on. In parallel a MutationObserver looks for
stop button candidates and logs when they appear and disappear.

It only observes. Requests, responses and the DOM are left untouched; response streams
are read through a clone so the page gets its original intact. Everything can be rolled
back with `VIBLY.stop()`.

## What I read out of the report

| From the report | What it becomes in the registry |
|---|---|
| `stream:end` with the most `chunks` after each SEND | the `network` pattern (primary signal) |
| Other requests in the same window | exclusion patterns, so title/telemetry requests don't count |
| `tail` — the last bytes of the stream | a sentinel for the MAIN world tap (`message_stop`, `[DONE]`) |
| `stopbutton:appear` / `:disappear` against the SEND time | `dom.stopButton` (secondary signal) |
| `composerCandidates` | `dom.input` |
| `ws:*` if they appear | decides whether the provider needs tier 1.5 instead of webRequest |

## Privacy

The report contains URLs, selectors and the **last ~400 characters** of every
**streaming** response (that is where the terminator sits). The prompt text is not
captured, but the response tail may contain parts of the AI's answer. So don't send a
report from a conversation with sensitive content — test with harmless prompts.

Tails used to be saved for *all* responses, including ordinary JSON calls. A real report
from 2026-07-31 therefore contained the user's notes, conversation text and account
details — taken from `/memory`, `/chat_conversations/…` and `/current_user_access`, none
of them a stream. The tail is now kept only when the response actually streamed, which is
exactly the responses the marker can sit in.

URLs are shortened but not scrubbed. An org or conversation UUID comes along, and that is
deliberate: the patterns in the registry are built from those very URLs. Read the report
through before you pass it on.
