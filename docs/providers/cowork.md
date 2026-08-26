# Provider: Cowork (claude.ai/cowork)

Verified 2026-08-22, re-measured 2026-08-26. Chrome 151, English interface.

This file carries site facts. The mechanism behind the entry is in
[`../architecture.md`](../architecture.md#when-tier-1-doesnt-exist-at-all) — Cowork is the
third provider with no tier 1 at all, and it inherited that whole shape from Claude Code
without being the same surface.

Two faults have been found here, and only one of them was Cowork's:

- [Cowork inherited claude's network signal and ducked mid-answer](../architecture.md#cowork-inherited-claudes-network-signal-and-ducked-mid-answer) — a missing entry, fixed 2026-08-22 with no code.
- [The settle window was pushed forward by the answer it was waiting for](../architecture.md#the-settle-window-was-pushed-forward-by-the-answer-it-was-waiting-for) — a fault in the shared watcher that Cowork merely exposed, fixed 2026-08-26.

## The order in the registry is not cosmetic

```json
"match": ["*://claude.ai/cowork", "*://claude.ai/cowork?*", "*://claude.ai/cowork/*"]
```

The entry sits **before** `claude`, for exactly the reason
[`claude-code.md`](claude-code.md#the-order-in-the-registry-is-not-cosmetic) gives: the first
hit wins and claude's `*://claude.ai/*` matches `/cowork/` too. All three patterns are needed
— `/cowork/*` does not match `/cowork`.

`claude.ai` now has three entries on one origin, and the general lesson is written down in
architecture: a test over the registry's entries says nothing about a surface missing from the
registry. Any future claude.ai surface that is not `/chat` inherits claude's ten-second undo
and gets a phantom duck. That was seen for real on 2026-08-26 — in a second tab, while
hunting something else.

## Selectors — and the one that moved

```
stopButton: button[data-testid="chat-input-stop"]
input:      div[data-testid="chat-input"]
```

Until 2026-08-26 the stop button was claude's `button[aria-label="Stop response"]`. That
selector was **not wrong** — it is the same element, and the label is still there. It is
simply the worse of two available handles, and here the stop button *is* the completion
signal: if the interface language changes, detection doesn't lose precision, it stops.

That leaves **`claude-code` as the only tier 2 provider still hanging on an English string**
(`button[aria-label="Stop"]`). Copilot does not: it has used `button[data-testid="stop-button"]`
since it was measured, and a capture on 2026-08-26 confirmed why that was the right call — on
a Swedish interface the same element's `aria-label` reads `Avbrottsmeddelande`. Two providers,
two languages, one selector each that survives both.

An earlier draft of this file claimed Copilot was in the same boat. It never was, and the
claim was written without reading its entry.

**Both handles were confirmed in the same capture**, so the move costs nothing and can be
rolled back by editing one registry field.

## Measurements

Two turns, one short and one long, captured with
[`../../tools/inspect-ai-provider.js`](../../tools/inspect-ai-provider.js).

| | turn 1 | turn 2 |
|---|---|---|
| Stop button visible after send | 380 ms | 268 ms |
| Stop button gone after send | 4990 ms | 56390 ms |

**No flicker in either turn** — the button rose once and fell once. That is the same stability
Claude Code has, and the opposite of Copilot, which flickers at the start of a turn when a
hashcash challenge strikes. The difference matters because the settle window is sized for
exactly that case.

No abort was measured. `abort` is absent from the entry for the same reason as in Claude Code:
there is no request to match.

## The transport is invisible to all three hooks

The entry used to say the transport was "not identified" and that WebSocket was **not**
settled. It can now be closed one notch further, and the direction is the surprising one:

**It is not WebSocket.** The capture hooked `fetch`, `XMLHttpRequest` and `WebSocket` and
caught zero sockets and zero streamed responses across 115 s covering two complete answers.
The only session request at the send is:

```
POST /v1/code/sessions/<id>/events        221 bytes, not streamed
```

Everything else in the capture is presence pings, `event_logging`, `safety_flags` and Datadog
RUM. None of them tracks the answer.

So the answer arrives over something none of those three hooks see. **`EventSource` is the
obvious candidate and is NOT tested** — the inspection script does not wrap it. That is the
next thing to measure here, and it is a change to the script rather than to Flow.

What it means for the entry is unchanged, but it now rests on a reading rather than on an
inference from the undo firing: there is no network signal to be had, so `completion` is
`"dom"` and `confirmWithinMs` is `0`.

## What is still not measured

**Pauses mid-stream.** The gap analysis needs a stream to analyse, and no stream was visible.
Immaterial while the heuristic is off and completion is DOM, but it stays unknown.

**A sentinel for a tier 1.5 tap.** `tap` is absent from the entry. Nothing can be said about
what Cowork sends until the transport is identified.

**The abort path.** No stop was pressed in either turn.
