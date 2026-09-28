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

---

## The Code tab with a cloud session

**Run 2026-09-27.** The result is in
[`architecture.md`](architecture.md#claude-desktops-code-tab-with-a-cloud-session--measured-2026-09-27).
Question 4, what tells cloud from local, is still open, and so is question 3 for a minimised
turn. The steps below still apply to both.

A Claude Code session that runs in the cloud has no hook on this machine. Whether it is opened
in Claude Desktop, in the browser or on a phone, Viblyy Desktop hears nothing of it, and Now
says "No session yet". In Chrome the extension follows `claude.ai/code` and passes it on
through Native Messaging, so the browser is covered. Claude Desktop is not. There the
Code tab's stop button, "Stop", was left to the hooks on purpose (`ClaudeDesktopWatcher.StopLabels`):
a local session is followed through its hooks, and two sources for one turn say the same
thing at different times.

This run decides whether the chat's way can follow a cloud session in the Code tab too. It
reads only the button, not the answer. The first Code tab reader that read the answer was
removed on 2026-09-23 (see [`desktop.md`](desktop.md)). The probe is
[`tools/measure-code-tab.ps1`](../tools/measure-code-tab.ps1). Every 0.4 s it logs whether
"Stop", "Stop response", "Send" and "Send message" are there and enabled, and where the window
is: in front, behind another one, or minimised. On request it snapshots the controls on
screen.

**The questions:**

1. **Does "Stop" come and go with a cloud session's turn?** It did in the Code tab on
   2026-09-19, but for a local session.
2. **Behind another window and minimised.** The chat's button holds behind another window and
   stands still while minimised (see [`architecture.md`](architecture.md#claude-desktops-chat-read-from-outside--measured-2026-09-19)).
   The Code tab's first reader found a covered window as still as a minimised one. That was
   for the answer's text, and the button may differ. Which is it here?
3. **Does a Windows notification come when a cloud turn ends?** Claude Desktop sent toasts
   for Code sessions, and none for the chat (architecture.md, D6b). If one comes at the end,
   even minimised, it is the end signal for a minimised window, through
   `UserNotificationListener`.
4. **What tells a cloud session from a local one?** The product must take "Stop" only for
   sessions the hooks do not follow. Alternatively, it must take it only while no hook session
   is working, which needs nothing from the tree.

**The run.** About twenty minutes.

1. `powershell -ExecutionPolicy Bypass -File tools/measure-code-tab.ps1`
2. **The snapshots.**
   - In Claude Desktop's Code tab, open a local session. Type `l` + Enter in the probe.
   - Open the cloud session. Type `c` + Enter.
   - The probe prints what is in one snapshot and not the other.
3. **Three turns in the cloud session**, each a prompt that takes a minute, such as
   "read the repo and summarise it". For each turn:
   - Type `s` + Enter as you send.
   - Type `d` + Enter when the answer is visibly done.
   - Type `t` + Enter if a Windows notification comes.

   The three turns:
   - **In front.** Leave the window where it is.
   - **Behind another window.** Right after sending, click another window so that it covers
     Claude Desktop, and keep it covered until the notification or a generous minute.
     Then bring Claude Desktop forward and mark `d`.
   - **Minimised.** The same, but minimise Claude Desktop right after sending.
4. `q` + Enter. The log's path is printed, and the snapshot files lie beside it.

**Privacy.** The log holds times, window states and four button names, never text.
Each snapshot file holds the names of the buttons, tabs and links on screen, cut at 60
characters. These are labels, not the answer. But a session's title or a file's name can be
one of them, so read the files before sharing them.

**What decides it.**

| If | Then |
|---|---|
| "Stop" appears within a second of `sent` and goes within a second or two of `d`, in front and behind | Covered and focused windows are followed, as in the chat. |
| "Stop" stands still while minimised | A minimised window needs another end, like the chat's cache: the notification if `t` came each time, otherwise the CPU. |
| The snapshots differ in a label that names the cloud, such as an environment's or a branch's name | The product can tell the two apart. Otherwise it takes "Stop" only while no hook session is working. |
| "Stop" never appears | The button idea falls for cloud sessions. What is left is a relay through viblyy.com. |

The results go into [`architecture.md`](architecture.md), in the same form as the chat's
table.

---

## The ChatGPT app for Windows

**Run 2026-09-28; the results are in
[`architecture.md`](architecture.md#the-chatgpt-app-for-windows--measured-2026-09-28).** In
short, the app is Codex, "Stoppa" is its stop button and falls when minimised, and its
session files in `%USERPROFILE%\.codex\sessions` mark each turn's start and end in every
window state. The probe watches the package's folder, and the app writes elsewhere, so it
logged no files. Viblyy Desktop follows Claude Desktop only: the watcher
looks at `claude.exe`'s window, for Claude's own button names, and ends a minimised answer
through Claude's cache and CPU. None of that carries over by itself. Whether the same idea
holds for the ChatGPT app (a stop button that shows while the answer is written) is what
this run decides, before anything is built. Copilot follows the same way afterwards.

Nothing is known in advance, so the probe,
[`tools/measure-chatgpt-app.ps1`](../tools/measure-chatgpt-app.ps1), looks for no names. It
finds the app by its process (`-Process`, `ChatGPT` by default) or a window titled ChatGPT,
and logs what it is built with. Every 0.3 s it logs every button that comes, goes or turns on
or off, and where the window is. Once a second it logs the app's CPU. It also logs the names
of files the app writes in its data folders. Two snapshots, one idle and one while an
answer is written, print what differs between them.

Dry-run against Claude Desktop on 2026-09-28 (`-Process claude`): it found the window
(`Chrome_WidgetWin_1`), followed its buttons and data folder, and took and compared both
snapshots.

**The questions:**

1. **What is the app?** Process name, and whether its window is Chromium
   (`Chrome_WidgetWin_1`, like Claude Desktop) or native (WinUI or XAML). A native app has
   an accessibility tree without asking for one, and Chromium builds it only when asked.
2. **Is there a button that shows only while an answer is written?** The idle and working
   snapshots show it. Then the log shows when it comes and goes, and how close that is to
   `s` and `d`.
3. **Behind another window and minimised.** Claude's button holds behind another window and
   stands still while minimised. Which is it here?
4. **An end for a minimised window.** A notification (`t`), a file written at the end (the
   `file` lines around `d`), or the CPU falling.

**The run.** About twenty minutes.

1. Install the ChatGPT app from the Microsoft Store, sign in, and leave it open.
2. From your own PowerShell window, **not from inside Claude**:
   `powershell -ExecutionPolicy Bypass -File tools/measure-chatgpt-app.ps1`
   If it says the app is not open, look up its process name in Task Manager and pass it
   with `-Process`.
3. **The snapshots.** With nothing being written, type `i` + Enter. Then send a prompt that
   takes a while, such as "write a 600-word story", and type `w` + Enter while the answer is
   still coming. The probe prints what is only there while writing.
4. **Three turns**, each a prompt that takes half a minute or more. For each: `s` + Enter as
   you send, `d` + Enter when the answer is visibly done, and `t` + Enter if a Windows
   notification comes.
   - **In front.** Leave the window where it is.
   - **Behind another window.** Right after sending, click another window that covers the
     app, and keep it covered for a generous minute. Then bring the app forward and mark `d`.
   - **Minimised.** The same, but minimise the app right after sending.
5. `q` + Enter. The log's path is printed, and the snapshot files lie beside it.

**Privacy.** The log holds times, window states, button labels and file names, never the
text of a conversation. But the sidebar's conversations can be buttons or links, so a label
can be a conversation's title, and the snapshot files hold every label on screen. Read the
log and the files before sharing them, and cut what you would rather keep.

**What decides it.**

| If | Then |
|---|---|
| A button shows only while writing, and comes within a second of `s` and goes within a second or two of `d`, in front and behind | The chat's idea holds. The watcher gets a second app: its process, its labels. |
| The button stands still while minimised | A minimised window needs another end: the notification if `t` came each time, a file written at the end, otherwise the CPU. |
| No button differs, but something else does (a progress bar, an image, a label) | That is the signal instead, if it comes and goes as cleanly. |
| Nothing in the tree differs | The button idea falls for this app. The CPU and the files are what is left. |

The results go into [`architecture.md`](architecture.md), in the same form as Claude
Desktop's table.
