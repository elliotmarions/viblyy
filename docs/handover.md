# Handover — for the 1.0.2 store submission only

**Delete this file once 1.0.2 is submitted and the data declaration is recorded in
[`store-listing.md`](store-listing.md).** It describes a state, not knowledge. If

    git log -1 --format=%h -- extension

answers anything other than `e023d6f`, the package described below is no longer what `main`
builds, and the file is false — delete it, do not update it. Everything meant to survive
belongs in [`store-listing.md`](store-listing.md) and [`architecture.md`](architecture.md).

## The state, 2026-09-10 evening

Everything from today is pushed and merged, in both repos. `tools/verify-*.mjs` is green,
37 tests.

**The extension is at `e023d6f`, version 1.0.2.** 1.0.1 is the version in review; merged
into `main` since it:

| PR | What |
|---|---|
| #27, #29 | claude, cowork and Claude Code duck on the answer's first character |
| #28 | a turn opened on `/new` survives the tab moving to `/chat` or `/cowork` |
| #30 | a send after switching Turn down → Pause takes back the duck the old mode left |
| #31 | the status chips are iOS-style tinted labels, not pills |
| #32 | the version bump |
| #33 | the privacy policy says what the sensor actually looks at (docs only) |

**The package is `vibly-store-1.0.2.zip`**, built by CI on `main` at `5b670dd`, run
[34510372905](https://github.com/elliotmarions/vibly/actions/runs/34510372905). Checked
after download: version 1.0.2, `manifest.json` at the archive root, no `key`, fourteen
hosts, four permissions. Everything merged after it is docs, so it is still exactly what
`main` builds. The artifact expires 2026-12-09.

It is not in the repo (`dist/` is ignored). On any machine with `gh`, no clone needed:

    gh run download 34510372905 -R elliotmarions/vibly -n vibly-extension --dir vibly-1.0.2

`vibly-1.0.2/vibly-store-1.0.2.zip` is the upload. `vibly-1.0.2/vibly-extension/` is the
same build for Load unpacked.

**The privacy policy was rewritten and is published.** It used to say Vibly does not read
prompts, page titles, conversation names or anything typed, which the sensor contradicts.
It now states each thing that is looked at and what is kept of it (nothing but the timing
signal). Source `docs/privacy.html` at `4c32ace`, published from `vibly-registry` at
`4509e59`, and `node tools/check-published-privacy.mjs` passes. The live page reads "Last
updated 10 September 2026".

## The steps, in order

### 1. The two manual checks

From "Before you submit" in [`store-listing.md`](store-listing.md), points 5 and 6. Load
`vibly-1.0.2/vibly-extension/` unpacked.

- **One duck-and-restore per AI surface** against one music service: Claude, Claude Code,
  Cowork, ChatGPT, Gemini, Perplexity, Copilot. Worth watching while you are at it: the
  new status chips in the popup, and switching Turn down → Pause while the music is down
  (the first send after the switch should bring it back).
- **Settings page → "Read the privacy policy".** It must open the Vibly copy and show
  "Last updated 10 September 2026".

### 2. The data declaration — dashboard, Privacy tab

**Read the definition next to each checkbox before ticking.** Google's published docs do
not define the categories; the wording only appears in the dashboard. Its FAQ does say that
data handled only on the device must still be declared. Proposal, with what in the code
makes each one apply:

| Category | What in Vibly | Proposal |
|---|---|---|
| Web history | the support log — last 20 events, domain and timestamp — and when each AI service was last seen (`events.js`) | tick |
| User activity | `webRequest` on the AI endpoints; the Enter listener in the message box (`ai-sensor.js`, `onKeydown`) | tick |
| Website content | counts characters in the answer and working-status areas; reads the label of a clicked button | tick |
| Personal communications | on Enter, reads the message box only to check whether it is empty (`composerText`), keeps nothing | tick if the dashboard's text covers chat messages |

Ticking too many costs nothing; ticking too few is a policy violation. The policy now
describes every one of these, so the ticks and the policy agree — a reviewer reads them
side by side.

The certifications all hold: nothing is sold or transferred, nothing is used for an
unrelated purpose or for creditworthiness, because no data reaches any server. The
permission justifications to paste are in the "Privacy tab" section of
[`store-listing.md`](store-listing.md).

### 3. Upload and submit

Upload `vibly-store-1.0.2.zip`. It replaces 1.0.1 in review, and review starts over. Just
before, from a clone:

    node tools/check-published-privacy.mjs
    node tools/check-published-registry.mjs
    node tools/verify-store-package.mjs

### 4. Record it, and delete this file

In [`store-listing.md`](store-listing.md), replace the paragraph "Two disclosure answers
that need reading, not reflex" with the boxes actually ticked and the date, the same way
Trader status and the support email were recorded. Delete this file in the same commit.

## Not settled, and not blocking

- **The status chips are below 4.5:1 in light** — 3.96 (Spotify) and 3.79 (Cowork) on the
  ducking card. Chosen with the number known; recorded in `popup.html`. A darker tone per
  service is the fix if it has to move.
- **The project folder is still `projekt\flow`.** Renaming it to `vibly` was skipped on
  2026-09-05; it has to be done with the Claude app closed, and Claude Code's memory for
  the project does not follow the rename.
- **`claude/latest-update-8tqky6`** is an unmerged macOS branch from 2026-09-01, untouched.
- **Trader status** is to be revisited the first day the desktop app is sold — see
  [`store-listing.md`](store-listing.md).
