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

## Selectors — and the one that moved, and moved back

```
stopButton: button[aria-label="Stop response"]
input:      div[data-testid="chat-input"]
```

**The stop button carries no `data-testid`.** Read off a live turn 2026-08-27, while an answer
was being written, the element is:

```html
<button type="button" data-cds="Button" data-cds-icon-only data-cds-ghost
        class="cds-reset …" aria-label="Stop response" id="_r_p2_" data-trigger-disabled>
```

No testid on the button. The `id` is generated per render. Seven anonymous `div`s sit between
it and the composer and not one of them carries a testid either. The label is the only handle
the element offers, and it was looked for — this is not a preference.

### The window where Cowork heard nothing

Between 2026-08-26 and 2026-08-27 the entry asked for `button[data-testid="chat-input-stop"]`,
which matches nothing on this page, and Cowork did not duck at all.

The failure is total rather than partial, and that is the shape to recognise. Under tier 2 there
is no network signal to fall back on, and `confirmWithinMs: 0` means there is no undo either. The
send is still detected, so the music still comes *up* and the console still prints
`[Vibly/sensor] sent: enter` — everything looks alive. Then nothing ever brings it down again, for
the life of the tab. The tell is in the console: the tier 2 line appears at load, and
`stop button visible — generating` never does.

### What the earlier draft got wrong

It claimed the testid and the label were two handles on the same element, both confirmed in the
same capture, so the move "costs nothing". Only the judgement half was ever a judgement. The
other half was a reading, and the reading was wrong — what the capture of 2026-08-26 actually
matched was never established.

An earlier draft also claimed Copilot was in the same boat as `claude-code`. It never was, and
that claim was written without reading its entry.

So Cowork is back on an English `aria-label`, alongside `claude-code`
(`button[aria-label="Stop"]`). That is a real cost: if this interface is ever localised,
detection here does not lose precision, it stops. **Copilot stays the one tier 2 provider with a
language-independent handle** — `button[data-testid="stop-button"]`, confirmed 2026-08-26 against
a Swedish interface whose `aria-label` read `Avbrottsmeddelande`.

### Why the suite was green through all of it

[`../../tools/verify-stop-selectors.mjs`](../../tools/verify-stop-selectors.mjs) now holds the
measured markup as a fixture and asserts this field against it.
[`verify-stop-settle.mjs`](../../tools/verify-stop-settle.mjs) could not: it stubs
`querySelector` by comparing the selector to itself, so a selector matching nothing on the real
page passes it every time. The test covered the watcher and stubbed away the layer the fault
lived in.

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
next thing to measure here, and it is a change to the script rather than to Viblyy.

What it means for the entry is unchanged, but it now rests on a reading rather than on an
inference from the undo firing: there is no network signal to be had, so `completion` is
`"dom"` and `confirmWithinMs` is `0`.

## What is still not measured

**Pauses mid-stream.** The gap analysis needs a stream to analyse, and no stream was visible.
Immaterial while the heuristic is off and completion is DOM, but it stays unknown.

**A sentinel for a tier 1.5 tap.** `tap` is absent from the entry. Nothing can be said about
what Cowork sends until the transport is identified.

**The abort path.** No stop was pressed in either turn.

## Next measurement: `workingText`, so an ordinary answer can duck at once

**The open question, and why it is worth a capture.** `answerMinChars` is 320 here, and it
is that high for one reason: on an agentic turn the model writes narration before the
answer, measured at 149 characters written and 225 as the counter sees them, and 320 is the
geometric mean of 225 and 462. It is the smallest number that clears the narration.

On a turn that runs no tools there is no narration. Reported 2026-09-09 with the answer
quoted: 263 characters of a plain answer — a complete paragraph, on screen and read —
before the count reached 320 and the music moved. In `as it arrives` that is the mode
arriving late on the commonest kind of turn there is.

A smaller number is not the fix. Anything under ~260 spends the headroom that stops
agentic turns ducking on their narration, and buys one line.

**What would be.** The sensor already resets `answerChars` to 0 and re-arms when it sees
the working phase, and it already tracks `workingSeen` per turn. Both are dead on Cowork
because `dom.workingText` is unset. With it set, the rule can be: no tools seen this turn,
so the first prose IS the answer and there is nothing to confuse it with; tools seen, so
hold the 320 floor exactly as today. Nothing new is built — a field is filled.

**The candidates, and what is already known about them.** From the registry entry, measured
2026-08-28: `[data-testid="tool-row-caret"]` and `p.pl-1.text-muted` grew *only* in the
working phase and stopped 10.7 s before the answer. `p.pl-1.text-muted` is in production
for `claude` already. What was NOT measured is the interleaved turn — narration, then
tools, then answer — and that is exactly where a wrong handle does damage: a selector that
also grows *during* the answer resets the counter mid-answer and takes the music back up
while it is being read.

### How to take it

1. Open a Cowork tab and let it settle. Do not reload after this point — the script lives
   only in the loaded page.
2. `F12` → Console. If Chrome refuses the paste, type `allow pasting` and Enter.
3. Paste the whole of [`tools/inspect-ai-provider.js`](../../tools/inspect-ai-provider.js).
4. Send **two turns, and they have to be different kinds**:
   - **an agentic one** — a question that makes it read files, search or use a connector,
     long enough that tools clearly run before any prose. This is the turn the capture is
     for.
   - **a plain one** — a question it answers straight from itself, no tools. This is the
     control: it should show no working-phase growth at all.
5. `VIBLY.summary()` — the table headed *Where the page grew, and when* is the one that
   answers this.
6. `copy(VIBLY.report())`, then paste it back.
7. `VIBLY.stop()`. If you stop before reporting, the report is still on `VIBLY_REPORT`.

### What the report has to show before the field is set

| Reading | What it decides |
|---|---|
| A path whose `firstAt` is early and whose `lastAt` stops **before** the answer's first growth | the candidate for `workingText` |
| The same path growing again **during** the answer | disqualifies it — this is the failure that would raise the music mid-answer |
| Nothing growing in the working phase on the plain turn | confirms the control, and that the no-tools rule is safe |
| `grew:first` on `.standard-markdown`, with `sinceSend` | where the answer actually begins, to hold the new rule against |

**Privacy.** This section of the script records paths, character counts and timings only —
never text, by construction: the counts come from subtracting two string lengths and
neither string is kept. The rest of the report is a different matter and the rules in
[inspection.md](../inspection.md) still apply: it carries URLs with session ids, and the
tail of any streaming response. Cowork streams over something the hooks cannot see, so no
answer text has appeared in a Cowork report so far — but read it through before passing it
on, as always.

## First character, no exceptions — changed 2026-09-10

Everything above that sets a number is retired. The requirement, restated after the floors
here had been retuned three times in two weeks: under *as it arrives* the music goes down
the moment the first word of the answer is on screen, however long the answer and however
hard the question, and it stays down until the next send.

Reported the same day: an agentic turn ducked several lines into the answer. That was
`answerMinChars: 320` — the floor that applies once the tools have spoken — doing exactly
what it was built to do. The fault was the floor itself, not its value.

So the entry now carries `answerText` and nothing else that decides when:

| Field | Was | Now |
|---|---|---|
| `answerMinChars` | 320 | absent — the first character announces |
| `answerBlockChars` | 445 | absent — a card is announced by its first character like prose |
| `answerMinCharsWithoutTools` | 1 | absent — there is no floor to lower |
| `workingText` | tool-row caret, `p.pl-1.text-muted` | absent — nothing raises the music mid-turn |

**The cost, stated rather than discovered.** A turn that writes a sentence before its
tools ducks on that sentence and stays down through the tool work. A turn that ends in an
option card ducks on the prose before it. Both follow from the rule and were accepted
with it.

**What still guards the signal** is structural rather than a threshold. Only the newest
`.standard-markdown` on the page counts, which keeps a re-mounted older turn out
(`tools/verify-answer-mount.mjs`). `turnActive` and `answerArmed` keep a conversation
scrolling into view from announcing anything. `tools/verify-answer-block.mjs` holds the
entry *as shipped* to the first character: putting any floor or a `workingText` back
fails it.

The section above on measuring `workingText` is therefore moot. Its readings stay true,
but nothing in the entry depends on them any more.
