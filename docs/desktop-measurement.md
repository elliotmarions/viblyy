# Claude Desktop — a measurement on the machine

**Run 2026-09-19.** The result is in
[`architecture.md`](architecture.md#claude-desktops-chat-read-from-outside--measured-2026-09-19).
It was done with a PowerShell poller over UIA rather than Accessibility Insights. Questions
1b, 1c and 3 are still open, and the steps below still apply to them.

The question is whether Viblyy Desktop can get a trigger at all. The audio half exists and
is verified (see [`desktop.md`](desktop.md)); what is missing is the word that an answer has
begun and has ended. This file is the run that decides whether that word can be read from
the outside.

Four questions, about an hour, mostly waiting for Claude to answer.

The floor — the extension in the browser — has been measured already and is not affected by
the outcome here. If the ceiling falls, the floor carries the product anyway, exactly as on
macOS.

**No code is built in this run.** Everything below is done with a finished tool and your own
eyes. Only if questions 1 and 2 pass is a probe worth writing, and then it knows what to
look for.

The background — why the construction looks the way it does — is in
[`architecture.md`](architecture.md#ai-detection--signalstack). This file is only the run.

---

## Before you start

**Tool:** Accessibility Insights for Windows (free from Microsoft, a standalone download).
The alternative is `Inspect.exe` from the Windows SDK; it will do, but its event log is
poorer.

**Precondition:** Claude Desktop installed and signed in, with a conversation open. No music
is needed — this measures detection, not sound.

**Chromium builds its accessibility tree only once someone asks for it.** The tool is that
question. If you see an empty or flat tree right after start: wait a few seconds and refresh
before drawing a conclusion. That Electron may also require
`app.setAccessibilitySupportEnabled` internally is unsettled — if the tree never fills,
*that* is the answer to question 1, and it is a finding.

**Privacy, during a measurement too.** Never write down answer text. `Name` on a text
element *is* the answer. Note length, presence and time — the same principle
`inspect-ai-provider.js` follows: growth, never content.

## The order is not arbitrary

Question 0 can make half the sales argument unnecessary. Question 1 can sink the whole
approach. Question 2 can sink the default mode. Run them in order and stop when something
falls — measuring the rest is pointless then.

---

### 0. Does Claude Desktop already send a notification when the answer is done?

Two minutes, no tools.

Minimise Claude Desktop, send a prompt that takes a while, and look in the Action Center
(Åtgärdscenter on a Swedish machine) when the answer is done. Do it again with the window
visible but without focus, and a third time with focus.

**This is a competitor test, not only a candidate.** If a notification arrives once you have
walked away, Windows already solves "walk away — when the music drops, the answer's ready"
without Viblyy. The desktop app then stands on volume control alone, and the selling point
your tester found holds only for someone who has turned notifications off.

Write down: did a notification arrive, in which of the three modes, and what it said.

### 1. Are the handles in the tree while the window has focus?

Open the event listener in Accessibility Insights against `claude.exe` and run **one turn
with tool use** — ask for something that needs a search, so that the working phase and the
answer are separated in time.

Three things are to be answered, and they answer for different modes:

**a) The stop button.** Is there an element with `ControlType` Button and a `Name` reading
"Stop response"? Does an event arrive when it appears, and one when it goes away?
→ Without it there is no end signal, and `on-response-end` — the default mode — is dead.

**Note the language exactly.** The registry already has "Stoppa svar" captured at another
service. Run Desktop in Swedish and the button is called something else, and a label
measured in English only is a label that dies quietly on a Swedish machine.

**b) The answer container.** Is there an element whose `ClassName` contains
`standard-markdown`? Does it grow while the answer is written, and does it give events?
→ This is the entry's `dom.answerText`, the same handle the extension uses on claude.ai
today. If it is there, desktop has the same fast path as the web. If it is not,
`on-response-start` cannot be delivered over UIA and the fast duck is gone.

`data-testid` is not exposed in UIA. `ClassName` is the only way to this handle, and if
Chromium does not put the HTML class there, there is no replacement.

**c) The working signal.** Is there an element with the role `status` (a live region), and
does `LiveRegionChanged` fire when the tools speak?
→ That is `workingText`. Roles exist in UIA even where `data-testid` does not, so this one
can survive b) falling.

Write down for each: was the element there, did the event arrive, and how long after you saw
the change on the screen.

**If none of the three were there, the matter is settled here.** There is then no trigger
for the chat, and what remains is the notification (the end only) and the tier 3 silence
heuristic with its ~15-second threshold — which is the same thing as no product.

### 2. Do the events come out when the window is not visible?

**This is the deciding measurement.** `on-response-end` exists for the person who walked
away, which is exactly when the window is minimised or covered. Chromium throttles hidden
windows. If the accessibility tree stops updating then, the trigger works only while the
user is watching — and is worthless in its own main case.

Leave the event listener running. Three turns per mode:

- minimised
- visible but behind another window
- with focus, as a control

The same prompt every time, preferably one that takes over a minute, so that you have time
to change mode while it runs.

Write down which of the events from question 1 kept ticking in which mode. A mode where the
events go quiet and then arrive in a clump when the window is shown again is an outcome of
its own — it means the signal is there but arrives too late, which is worse than it missing,
because the music is then turned down when you come back instead of when the answer was
done.

### 3. What does a switched-on accessibility tree cost?

Open Task Manager, find the `claude.exe` renderer, and read CPU during a long answer — first
without Accessibility Insights running, then with it.

It is not an exact measurement and does not need to be. What you are looking for is a
difference big enough to notice: an app that turns noticeably slower when Viblyy runs does
not sell itself, however good the duck is.

---

## What this run does not answer

**Latency against the truth.** How long after the answer's actual end the events arrive
cannot be settled without a reference in the same process. That reference is CDP
(`--remote-debugging-port`) on a test machine, and it is an instrument — never the product,
for the same reason the WebSocket server was torn out.

**Whether Desktop's claude.ai is the same build as the browser's.** The handles in the
registry are measured against the web. That they are called the same in Desktop is a hope
until question 1 says otherwise.

**How the handles die.** `workingText` was dead for a week after a rebuild and the suite was
green the whole time, because the fixture was a memory of an old build. The same will happen
here, with less instrumentation around it. That is a maintenance problem and a measurement
does not solve it.

## Afterwards

**The answers belong in [`architecture.md`](architecture.md#ai-detection--signalstack), not
in a handover.** The handover is overwritten at the next session; this is measurement data
that has to survive. Write it in the same form as the tables in there: what was measured, on
which machine and which Claude Desktop version, and what it does not answer.

If no answer came — the turn went too fast, the tool did not find the window, the event log
was empty — write **that** down too. Knowing that a measurement failed and why is cheaper
for the next session than finding the same wall again.

---

## D6b — a minimised window, the candidates after the notification

The notification fell (see [`architecture.md`](architecture.md#claude-desktops-chat-read-from-outside--measured-2026-09-19)):
Claude announces a finished answer on the phone, not on Windows. What is left to look at
from outside is the taskbar and the window itself. This run has a probe:
[`tools/measure-minimised.ps1`](../tools/measure-minimised.ps1).

It logs, with a timestamp each:
- **flash**: `HSHELL_FLASH` through a shell hook, meaning the taskbar button asks for
  attention
- **shell**: any other shell message about Claude's window
- **title**: the window title changed. Only its length and a hash are logged, because the
  title can carry the conversation's name
- **state**: minimised and restored
- **cpu**: Claude Desktop's own processes, not Claude Code's. It is a rough clock for when
  an answer streams, not a candidate

The probe was checked on 2026-09-19 against a `FlashWindowEx` sent from outside. All three
flashes were logged within a second, each followed by a redraw.

**The run.** Four turns, the same as D6b's notification run:

1. `powershell -ExecutionPolicy Bypass -File tools/measure-minimised.ps1`
2. In Claude Desktop, send a prompt that takes a while to answer. Type `s` + Enter in the
   probe at once.
3. Minimise Claude Desktop straight away.
4. Wait for the phone, or a generous minute. Restore the window, and type `d` + Enter when
   the answer is visibly done.
5. Repeat: minimised with Do not disturb on, minimised with it off, then once with Claude's
   Windows notifications on.
6. `q` + Enter. The log's path is printed.

**What decides it.** A `flash` or a `title` change between `sent` and `restored` that comes
every time, and does not come while the answer is still streaming (the cpu column shows
when it streams). One turn with nothing proves little. Three turns with nothing closes
these two candidates.
