# The provider canary

The `verify-*` suite holds the registry against measurements taken once. It cannot notice
that a service rebuilt its page yesterday. `tools/canary-providers.mjs` is the check that
goes and looks: it opens each AI service in a signed-in Chrome, sends one short message,
and watches the turn with the registry's own selectors and patterns.

## What it checks

| Field | The question |
|---|---|
| `dom.input` | is the composer on the page |
| `dom.stopButton` | does it match while the answer is written, and let go afterwards |
| `dom.answerText` | does text grow inside it |
| `network` | does a request matching the pattern go out, past `networkExclude` |

When a field fails, the report lists what the page offered instead — the stop-button
candidates, the containers that grew, the streaming requests — taken from
`tools/inspect-ai-provider.js`, which is injected into the same turn.

**Not checked:** `abort`, `waitingForYou`, thresholds such as `answerMinChars`, and any
turn that searches, thinks or runs tools. Claude Code gets the composer only, because a
turn there starts a cloud session. Cowork is skipped; it redirects to the chat. The
desktop apps are outside it entirely.

## Three answers

- **ok** — the field matched the turn.
- **CHANGED** — the page was reached, a turn ran, and the field did not match it. Exit 1.
- **unknown** — the question could not be put: signed out, a bot check, a message that
  never went out. Exit 2. It is not evidence of a rebuild.

## Setting it up

```
node tools/canary-providers.mjs --login
```

opens a Chrome profile of its own (`%LOCALAPPDATA%\Viblyy\canary-profile`) with one tab
per service. Sign in to each yourself, then close the window. The profile is separate
because Chrome refuses remote debugging on the everyday one.

```
node tools/canary-providers.mjs
node tools/canary-providers.mjs --only claude,chatgpt
```

runs the check. The summary is printed, and written to `captures/canary/latest.txt` with
a dated JSON beside it. `captures/` is not committed.

```
powershell -File tools\canary-schedule.ps1
```

registers it as a daily task at 09:00 (`-At 13:30` for another time, `-Remove` to take it
out). The task runs with `--notify`, which opens the summary when a field has changed, or
when a service is **unknown** that was not on the run before. The same **unknown** as
yesterday opens nothing: a summary on screen every morning is not read on the day it
matters.

`node tools/canary-providers.mjs --self-test` runs the driver against a local fake
provider, healthy and rebuilt, with no account involved.

## What it costs

One message per service per day on the accounts signed in to the canary profile, and one
conversation left in each history. Nothing the model writes is stored: the page probe
counts characters and records times.

## Bot checks

Measured 2026-10-01, signed out, fresh profile: claude.ai answered the driven Chrome with
a verification page on three runs of three, and it did not clear by itself. Perplexity
did the same on two of three. The canary reports that as **unknown** and does nothing to
get past it.

Signed in, 2026-10-02, one run: claude.ai let the canary profile through with no check,
and claude, claude-code, gemini and perplexity were **ok**. Copilot took the typed message
and did nothing with it (**unknown**).

chatgpt.com showed its stop button and kept it, left the prompt in the composer, sent no
completion request and wrote no answer. The first report called that **CHANGED** on three
fields. It was not: the same registry entry turned the music down on real turns in an
everyday Chrome the next morning. A message still in the composer at the end, with no
request and no answer, is now **unknown**. A second run the same morning got a bot check
in place of the page, so chatgpt.com does not want the driven Chrome, and nothing here
tries to get past it.

For a service that does not let the canary through, the daily check has to come from
somewhere a person's own browser already is — the extension observing real turns — and
not from here.

## Open, as of 2026-10-02

- **A run ended without a report**, and the cause is fixed but the original run is not
  reproduced. `node tools/canary-providers.mjs` printed one line and exited 0 with no
  summary. A command sent to a browser that had gone away waited for ever, and Node
  exits 0 when nothing is left to wait on. `send` now rejects on a closed socket, and the
  exit code is 2 until a report exists. Measured by closing the browser under a pending
  run; whether that is what closed it on the day is an inference — most likely the window
  was closed by hand.
- **chatgpt and copilot are not checked.** Both end **unknown** on the one signed-in run,
  so a rebuild of either would go unnoticed by the canary.
- **Scheduled on one machine**, since 2026-10-02, daily at 09:00. No scheduled run has
  been seen yet.

## When it says CHANGED

"The page offered" is a candidate, not a measurement. Before the registry is edited:

1. Open the service and run `tools/inspect-ai-provider.js` as in
   [`inspection.md`](inspection.md), over more than one kind of turn.
2. Edit `extension/src/registry/providers.json` and `site/providers.json` together, raise
   `version`, and add the fixture to `tools/verify-stop-selectors.mjs`.
3. Push. Installations take the new registry within twelve hours; no store release.
