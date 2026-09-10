# Provider: Claude Code (claude.ai/code)

Verified 2026-07-31, supplemented 2026-08-03. Chrome 150.

This file carries site facts. **The mechanism behind the entry is in
[`../architecture.md`](../architecture.md#when-tier-1-doesnt-exist-at-all)** and belongs
there, because it is about SignalStack and not about claude.ai: why tier 2 exists when
`webRequest` doesn't see the transport, why `confirmWithinMs: 0` follows from that, and
why the idempotence sits on the turn rather than on the clock. Copilot inherited that
whole shape on 2026-08-09 without being the same site.

## The order in the registry is not cosmetic

```json
"match": ["*://claude.ai/code", "*://claude.ai/code?*", "*://claude.ai/code/*"]
```

The entry sits **before** `claude` deliberately. `providerForTabUrl` takes the first hit,
and claude's `*://claude.ai/*` matches `/code/` too. Swap the order and Claude Code is
silently treated as ordinary Claude — with a network signal that doesn't exist for it.

All three patterns are needed:

| Pattern | Why |
|---|---|
| `/code` | the entrance without a session, where you land before choosing one |
| `/code?*` | the same entrance with a query |
| `/code/*` | a chosen session — and it does **not** match `/code` |

## The transport

```
wss://claude.ai/v1/sessions/ws/…/subscribe
```

The whole answer goes over WebSocket. `chrome.webRequest` doesn't see it, so there is no
completion endpoint to listen to and no `network` line in the entry. Claude Code was the
**first** provider in that situation; Copilot became the second.

Consistently, `abort` is missing too: there is no request to match.

## Selectors — and their weakness

```
stopButton: button[aria-label="Stop"]
input:      div[aria-label="Prompt"]
```

**Both** are `aria-label`, i.e. English strings. That is worse off than ordinary Claude,
which at least has a `data-testid` on the input field — see [`claude.md`](claude.md). If
Claude Code changes UI language both stop matching at once, and since the stop button *is*
the completion signal here, detection stops working entirely rather than merely losing
precision.

That it can be repaired with a registry update without a reinstall is the whole reason
site-specific knowledge lives in the registry.

## Measurements

| | ms |
|---|---|
| Stop button visible after send | 3639, 261, 262 |
| Stop button gone after send | 14986, 28741 |
| Button gone after an abort click | 208 |

**The first value is not representative.** 3639 ms was measured while the environment was
starting — provisioning and clone. The two that follow, 261 and 262 ms, are what a warm
session gives. The same warm-up pattern shows in Gemini (2500 → 290–299) and Perplexity
(2059 → 1105–1161).

That value is not harmless, though, and it is the reason the double-restore bug became
serious rather than cosmetic. See the architecture section.

## The button stays up through tool calls

Through the whole turn, including tool calls. **No flicker risk between tools** — a Code
turn can contain many, and if the button had disappeared between them every tool call
would have been read as a finished answer.

That is worth setting against Copilot, which has the same tier and the same kind of signal
but **flickers** at the start of a turn when a hashcash challenge strikes — see
[`copilot.md`](copilot.md). Two providers with identical architecture and opposite
stability in exactly the detail the signal rests on. It is also why the `STOP_SETTLE_MS`
comment in `ai-sensor.js` references Claude Code: the window was set with Code as the
model, and Copilot is the first case that tests it.

## What was not measured

**Pauses mid-stream.** The transport is WebSocket, and the inspection script only got its
gap analysis for sockets on 2026-08-09. The measurement here is older than that, so
`maxGapMs` does not exist for Claude Code. Immaterial today — the heuristic is off and
completion is DOM — but the gap is the same one Copilot had before its re-run, and it can
be closed with a new run of `tools/inspect-ai-provider.js`.

**A sentinel for a tier 1.5 tap.** `tap` is absent from the entry. Ordinary Claude has
`message_stop` measured; what Code sends on its socket has not been inspected.

## First character, no exceptions — changed 2026-09-10

Same day and same requirement as Claude and Cowork: under *as it arrives* the music goes
down the moment the first word of the answer is on screen, however long the answer, and it
stays down until the next send.

`answerMinChars: 400` and `workingText` (`button[class~="group/tool"]`) are removed. The
sensor now announces on the first character written into `.prose > .contents`, and nothing
brings the music back mid-turn.

**The cost, stated rather than discovered.** Code writes a sentence, runs commands, and
then writes the real answer. Now the opening sentence ducks, and the music stays down
through the commands. The 400 floor and the tool handle were built to avoid exactly that.
The requirement overrides them, but the measurements behind them stay in the registry note
because they are true.

**What still guards the signal** is structural. Only a `.contents` sitting directly under
`.prose` counts, which keeps out the working-phase `.contents`. Only the newest container
counts. `tools/verify-answer-block.mjs` fails if either field comes back.
