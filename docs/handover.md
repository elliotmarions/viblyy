# Handover — for the state of the code at `38ebab3` only

**Delete this file once the points below are settled.** It describes a state, not
knowledge. If

    git log -1 --format=%h -- extension tools

answers anything other than `38ebab3`, or the scaffolding below has been removed, the file
is false and must go — not be updated. Pointing at the code and not at the very last commit
is deliberate: a handover measured against `git log -1` becomes false by being written at
all, and we have already broken that rule three times. Everything meant to survive belongs
in [`architecture.md`](architecture.md) and is already there.

## The state

`main` = `38ebab3`, everything pushed. `tools/verify-*.mjs` is green, twelve tests.
Outside the suite are two tests that need playwright and a real Chromium:
`probe-extension-reload.mjs` and `probe-slider-live.mjs` — the latter has to be run headful
(`xvfb-run -a node ...`), since headless never reports `audible: true` and the test then
goes green for the wrong reason.

**The recipe below has been run on the user's machine, with Spotify, and passed.** That was
what was missing in three handovers in a row. The slider takes the music back after every
release, ducks only once the answer is done, and bottoms out at 1 %.

What was done along the way:

- **The reload trap is gone.** The worker sweeps at every load and takes back a duck that
  was left standing. See [The tap survives a reload, the bridge does
  not](architecture.md#the-tap-survives-a-reload-the-bridge-does-not).
- **`d92e2b8` has been exercised with a real mouse in a real browser**, and after that by
  hand with Spotify. See [Ownership of a duck cannot be read from
  `duckedByUs`](architecture.md#ownership-of-a-duck-cannot-be-read-from-duckedbyus).
- **A fault nobody was looking for**: a drag that comes to rest at the bottom dropped the
  element in two layers at once. Fixed in `130eb4b`, and the path there closed with a floor
  of 1 % in `6207865`. See [The preview loses its own element
  mid-drag](architecture.md#the-preview-loses-its-own-element-mid-drag).
- **A log that survives the worker dying** (`960a8c0`), since the faults that remain are the
  timing-dependent ones — and for those an open DevTools changes what is being measured.

## What is NOT settled

**A single observation that could not be reproduced.** Reported 2026-08-21: after a finished
answer the level was changed several times in a row, and in the end the music went up to
normal volume instead of staying at the chosen level. On a re-run everything went right, and
the log was therefore empty when it was read.

It could not be provoked in the test either: four drags in a row mid-turn against a clean
audio element behave correctly, and the release reports `0 elements restored` every time,
i.e. that the turn still owns the duck. `duckedByTurn` is only cleared by the turn's own
restore, and that path has been read line by line.

Three possibilities remain, and they are told apart by a single line in `flowTrace()`:

| the line | what it means |
|---|---|
| `... → music back (signal: ...)` | the sensor decided the turn was over. Then full volume is **correct** behaviour, not a fault |
| `release after N preview(s): ... 1 elements restored` without the line above | the release took the music back even though a turn owned the duck — a real fault |
| `the duck didn't bite in tab N` | Spotify wrote its own volume back and Flow fell back on pausing |

So the net is out. Don't chase the ghost in code — wait for it to get caught in the log.

## Next steps

The recipe has been run and is green. What remains is not more fixes but use:

1. **Use Flow as usual for a while.** If the observation above gets caught in the log, read
   it off with `flowTrace()` straight away — the lines live until the browser is closed, no
   longer.
2. **If it doesn't turn up, take out the scaffolding** per the list below, and delete this
   file.
3. **Done.** `main` carries everything again (`cb9e443`, fast-forwarded from
   `claude/vi-fortsatter-90tphm`). The gap was not cosmetic: the user's clone sat on an old
   session branch, and a reload in Chrome then faithfully pulled in week-old code — which
   cost a round and looked like a code fault. With the clone on `main`, `git pull` suffices
   from here on.

**How to measure something that only happens sometimes:** run `flowTraceClear()` in the
worker's console, **close DevTools**, do the thing that usually fails, open the console and
run `flowTrace()`. The order is not pedantry — MV3 tears the worker down after a while of
inactivity and takes the console with it, and an open DevTools prevents that by keeping the
worker awake. If the fault is timing-dependent it is therefore gone for as long as you are
looking at it.

## Scaffolding to be removed — but not yet

Pure debugging scaffolding, added in `13db942` and `d7179ed`. The condition for removing it
has changed once and now reads: **it stays until the observation above has either been
caught in the log or failed to appear over a period of normal use.** Removing the
measurement points right after a fault you failed to catch is throwing away the net before
checking whether anything swam into it.

The argument that spoke for removing it — "one log line per release is noise in normal
operation" — no longer applies in the same way: the lines go to `storage.session` and are
visible only to whoever asks for them with `flowTrace()`.

- `extension/src/ui/popup.js` — `mark()` and its three calls in the `change` handler
- `extension/src/background/index.js` — `case 'log'`, `previewsSinceRelease`,
  `previewsMissed` and the log line in `previewEnd`

`trace()` and `flowTrace()` do NOT belong there. They are not scaffolding but a channel: the
worker is torn down after a while of inactivity and takes the console with it, and keeping
DevTools open to avoid that keeps the worker awake — the measurement then changes what is
measured. That is worth keeping however this question ends. What must go is the noise sent
into it, not the channel.

Do keep, on the other hand, `flowPreview` / `flowPreviewEnd` (`b2c9efd`), the status fields
`duckedByTurn` / `previewPending` (`8aedc73`) and the line in `sweepStrandedTabs` — the
first two made it possible to halve the problem, the third answers the whole decision tree
after a reload and is written once per load.

## Two things not to repeat

**Don't stub away the layer the fault can live in.** Two tests were written to catch the
threshold fault and both missed it: one ran the tap without the worker, the other the popup
without the worker. `verify-slider-end-to-end.mjs` exists to cover the seam.

**Measure before fixing — and re-measure an explanation that is merely reasoned.** The
diagnosis "the new tap is empty" stood in the README for five days and steered both the
debugging and a ritual for the user. It could be falsified in twenty minutes with a real
Chromium, and all it took was asking the tap whether it was still there.

## Environment

- The extension is loaded unpacked from `C:\Users\ellio\Documents\flow\extension`, i.e.
  **from a clone of the repo** — read off in `chrome://extensions` 2026-08-21. Earlier
  handovers claimed `C:\Users\ELMA0022\Downloads\extension`; that is not true, and the
  incorrect detail cost a round. If you want to know where the code comes from, read the
  path under the card in `chrome://extensions` — it is the only thing that answers the
  question.
- **The gap is not repo against copy, it is branch against branch.** The clone sat on an old
  session branch (`claude/flow-latest-update-c124cu`) while the work was on a new one, so a
  reload in Chrome faithfully pulled in code that was several weeks old. The recipe after
  every push is therefore: `git fetch origin` → `git checkout <the branch>` → `git pull` in
  `C:\Users\ellio\Documents\flow`, then the reload button on the Flow card and a reload of
  the music tab. Check with `git --no-pager log --oneline -1` that the clone is on the
  commit you expect — not that the reload "went through".
- Spotify runs as a Chrome app in **`Profile 1`**, not in `Default`.
- No .NET SDK on the machine. The app is built in CI (`desktop.yml`, `workflow_dispatch`,
  artifact `flow-probe`). `dist/flow-probe.exe` is built from `ffd12d3`.
- The extension → app chain is switched off via `desktop.available: false` in the registry.
  The app is run by hand with `tools/flow-say.mjs`, the hand in the mixer with
  `tools/vol.ps1`.
- `probe-extension-reload.mjs` needs playwright (`npm i -g playwright`) and a Chromium with
  extension support — the headless shell loads no extensions.
