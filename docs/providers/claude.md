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
| **1293 ms** | **response headers — where Viblyy ducked** |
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
| 863 ms | response headers — where Viblyy would have ducked |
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
    "workingText": "div[data-testid=\"TurnStatus\"], button[class~=\"group/row\"], p.pl-1.text-muted"
  },
  "heuristic": { "enabled": false }
}
```

**`answerMinChars` was removed on 2026-09-09** — see [The floor is gone](#the-floor-is-gone-and-it-was-the-whole-complaint)
at the end. The paragraph below is kept as the record of what the number was, because it
is the reasoning that had to be answered rather than dropped.

`answerMinChars` was the geometric mean of 120 and 215. The ceiling is measured — the
short answer on the search turn ran to about 215 characters. The floor is not: 82
characters of render warmup were measured, but the number used is Code's ~120-character
narration sentence, carried over as a prior because no captured turn here narrated
before searching. That is the weakest number in the entry and the first one to re-measure
if the music dips while Claude is still talking about what it is going to do.

**Both halves of that paragraph were overtaken on 2026-09-09.** The warmup does not
reproduce on the current build, and `workingText` as written above had stopped matching
anything at all. See [The working handle was dead](#the-working-handle-was-dead--measured-2026-09-09)
below; the paragraph is kept because it is what the number still standing rests on.

`tap` is off because `webRequest` suffices for Claude. It is turned on for WebSocket-based
providers, or if Claude ever stops closing the stream promptly.

## The working handle was dead — measured 2026-09-09

Asked to give claude what Cowork got the same day: a turn that runs no tools ducks on the
first character of the answer instead of paying a floor that exists for narration it never
wrote. The first thing measured was whether the handle the rule gates on still matched.

It did not.

```
querySelectorAll('button[class~="group/row"], p.pl-1.text-muted')  →  0
querySelectorAll('[class~="group/row"]')                           →  0   in every tag
```

The Tailwind group name is **gone from the page**, not moved onto another element. So
`workingText` had been matching nothing since some rebuild after 2026-09-01:
`toolsSeenThisTurn` never became true, and the counter reset that `answerMinChars` leans on
was not happening. Nothing reported it and nothing could — a selector that matches nothing
looks exactly like a turn that ran no tools.

The suite stayed green throughout, and the reason is worth stating: `verify-stop-selectors`
checks the selector against a **fixture from the older capture**, where it did match. A
fixture is a record of a build, not a description of today, and it cannot notice the page
moving out from under it.

### The new handle

```
workingText: div[data-testid="TurnStatus"], button[class~="group/row"], p.pl-1.text-muted
```

`div[data-testid="TurnStatus"]` — a testid rather than a class, for the first time on this
surface, and the most stable thing this page offers. The status text grows in
`span.col-start-1.row-start-1` inside `span.group/morph.inline-grid`, four levels under it;
the caret button and `span[role="status"]` are siblings within it. The tag is named for the
same reason it was named on `group/row`.

The two old selectors are kept beside it. They match nothing today, they cost nothing, and
an installation on an older rollout is the case they cover.

### It carries thinking too

Which the old tool-row handle did not, and it is why this is one selector rather than a
list of candidates. Chrome 152, English interface, one fresh conversation, four turns, no
reload.

| Turn | Status grew | First character of the answer | Last status growth is |
|---|---|---|---|
| 1 · web search | 9× from +3985 to +73202 ms | +73392 ms | 190 ms ahead |
| 2 · short, plain | never | +1703 ms | — |
| 3 | 3× from +3321 to +17366 ms | +17557 ms | 191 ms ahead |
| 4 · extended thinking | 5× from +3417 to +39664 ms | +39850 ms | 186 ms ahead |

It never grew during an answer in any of them. The reset landing **186–191 ms ahead** is
far tighter than the 17.7 s the old handle gave on 2026-09-01, and tight in the useful
direction: the window in which narration could reach `.standard-markdown` after the working
phase stops is now a fifth of a second wide.

### The answer container is clean, n=4

**Nothing grew inside `.standard-markdown` before the answer on any of the four turns** —
and turn 1 was the first turn after a page load, the exact condition the 82-character
`render-path-warmup` recorded above was measured under. That warmup does not reproduce on
this build.

The thinking summary does not land there either: on turn 4 the status grew five times while
the answer container stayed empty until +39850 ms. It is outside the container, which is
what the entry needed to know and had never been asked.

That first bought `answerMinCharsWithoutTools: 1`, on the same grounds Cowork has it, and
within hours it bought the removal of the floor altogether — see below. Turn 2 is the
control: no status growth at all, answer at +1703 ms.

### Two readings that make the entry worse, honestly

`answerLagsNetworkMs` gains **72524 ms** from turn 1 — headers at +868, answer at +73392.
Twice the previous worst of 36849, and the clearest case yet against the headers.
`maxMidStreamGapMs` goes from 6690 to **14071**, measured on the same turn; turns 3 and 4
reached 12466 and 8064. The field is the argument for the heuristic tier being off, so it
is corrected upward rather than left at the friendlier number.

## The floor is gone, and it was the whole complaint

Reported from the surface within hours of the build above: in **as it arrives** the music
did not come down until the message was finished, while **when it's done** was clean.

That is not a new fault — it is this entry's own documented behaviour. An answer shorter
than `answerMinChars` never announces at all, and `index.js` then ducks it at the end of
the turn through the `missedTheAnswer` fallback. "Not until it was done" is exactly what
that sounds like. On longer answers the same floor cost:

| Turn | Answer begins | 160 reached | Music stayed up |
|---|---|---|---|
| 1 · search | +73392 ms | +75773 ms | 2381 ms |
| 3 | +17557 ms | +20019 ms | 2462 ms |
| 4 · thinking | +39850 ms | +41479 ms | 1629 ms |

### What the floor was for, and why it is not needed here

It separates narration from the answer inside `.standard-markdown`. **Two captures say
claude does not put narration there at all:** 2026-09-01, the interleaved turn — *nothing
grew inside `.standard-markdown` during the whole working phase* — and 2026-09-09, four
turns including a search, an extended-thinking turn and a first-turn-after-load, none of
which wrote a character into the container before the answer. Seven turns, two builds,
zero.

The 120-character narration sentence the number was half-built from was never a reading on
this surface. It was carried over from Code as a prior, and it is retired rather than left
standing as though it had been measured.

What replaces it is the reset, which is why fixing `workingText` had to come first:
`TurnStatus` runs to within 186–191 ms of the answer on every turn that works at all, so
the counter meets the answer at zero and the window in which anything could get there
first is a fifth of a second wide. On an interleaved turn the pair now behaves the way Code
does — duck on the first prose, raise when the tools speak again through `noteDomWorking`,
duck again when the answer resumes. That second half needs `workingText` live and could not
have worked at all while it matched nothing.

### An absent field, not a 1

The suite refused `answerMinChars: 1` and was right to: `verify-stop-selectors` rejects any
value under 150, which is the guard holding the ~120-character narration reading. Writing 1
states a threshold and then argues with the number.

Omitting the field is how this registry already says *the answer is the only prose in the
turn* — it is what chatgpt and gemini do, for the same reason — and the sensor reads the two
identically, `minChars` falling back to 1. The absence says everything the value would, and
the absence is what the suite checks.

`answerMinCharsWithoutTools` is removed with it, having lasted one registry version: with
the length route firing on the first character the no-tools route can never be reached, and
a field that cannot fire reads like a measurement.

### The cost, stated rather than discovered

A turn that does write narration into `.standard-markdown` after the status stops will now
duck on it. Nothing in seven turns did, and the shape most likely to — prose, tools, more
prose — is the one 2026-09-01 measured and cleared. If the music starts dipping while Claude
is still saying what it is about to do, the field comes back, and the honest replacement is
a measurement of that turn rather than a return to 160.

### The hashes moved again

`_blocks_fp3b6_47` and `_animating_fp3b6_10` are now `_blocks_4za3l_47` and
`_animating_4za3l_10`. `.standard-markdown` is unchanged, which is the whole argument for
it. Both spellings are kept in the fixture: the old one is a real reading of a real build.

**Privacy.** The growth section of the report records paths, character counts and timings
only — never text, by construction. The rest of an `inspect-ai-provider.js` report is a
different matter and the rules in [inspection.md](../inspection.md) still apply: on claude
it carries URLs with an organisation and conversation id, and the tail of the streaming
response, which here *is* answer text.

## No mid-turn restore — changed 2026-09-10

The floor went on 2026-09-09. `workingText` goes now, under the requirement stated for
Cowork the same day: the first word of the answer brings the music down, and nothing
brings it back before the next send.

With the floor gone, the working handle had one job left: raising the music mid-turn
through `onWorking`. `div[data-testid="TurnStatus"]` carries the extended-thinking
summary as well as the tool work. So a turn that thinks or searches between two stretches
of prose would have lifted the volume over an answer being read. That is a regression
waiting for the first turn that does it.

The handle and the paths it was measured on stay documented above and in the fixture of
`tools/verify-stop-selectors.mjs`, for whoever needs it again.
`tools/verify-answer-block.mjs` now fails if either a floor or a `workingText` returns to
this entry.

## The network is gone, and a question never ducked — measured 2026-09-19

Reported the same day: when Claude asks a question with options, the music does not go
down, on the chat, on Code and on Cowork, and in both modes. Measured in a real session
with a poller that read presence and timings only, never text.

**The chat left the completion endpoint.** It now runs on the interface Cowork had
(`chat-input`, `chat-input-stop`), and `claude.ai/cowork` redirects to a page saying
Cowork is now just Claude. A turn is a POST to
`claudeai-rpc/anthropic.bard.api.v1alpha.ConversationService/PerformAction`, and the answer
arrives on `…/StreamTimeline`, a stream that stays open for the conversation. Nothing
under `chat_conversations/` was requested at all, so the network pattern matched nothing.

That had been hidden. `confirmWithinMs: 10000` gave every send an undo, and with no
request to confirm it the undo fired ten seconds after every send and ducked — which on a
short answer sounds almost like working. The entry is now what cowork's has been since
2026-08-26: `completion: "dom"` and `confirmWithinMs: 0`. On a plain turn the stop button
stood from the send until the answer's text was on screen.

**A question writes no answer.** The card is `[data-testid="hub-ask-user-question-card"]`.
No `.standard-markdown` appears in the turn, so *as it arrives* had nothing to act on. The
stop button went about 600 ms after the card. Minimising the card keeps it mounted, so a
minimised question is still a question. Answering it removes the card in the same frame
the stop button comes back.

**On Code the stop button stands through the question.** The card is
`.epitaxy-approval-card` inside the approval dock, and the "Stop" button stayed up for as
long as it waited. So *when it's done* never heard the turn end either. The dock is where
permission prompts go too, and one of those is also a turn waiting for you.

**The fix is a field and a signal.** `dom.waitingForYou` holds the card per provider. The
sensor announces a card that appears as `vibly/ai-waiting`, and the worker ducks on it in
both modes and ends the turn there, so the stop button going a moment later cannot duck a
second time. A card that goes away is you answering it, and counts as a send. A card that
was already on the page when the sensor started, or left with its conversation, is neither.
`tools/verify-question-card.mjs` holds both halves, and fails against the code before it.
