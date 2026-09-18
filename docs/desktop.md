# The Windows app

`vibly-probe` — the half of Viblyy that reaches audio the browser cannot. The extension is
the other half and the two do not talk; the boundary and the reasons for it are in
[`architecture.md`](architecture.md#two-products-one-boundary).

This document is what survives of `protocol.md`, which described the WebSocket the
extension used to speak to this app. The wire is gone. What is kept here is everything
that was about the app's own behaviour rather than about the transport — because that is
what a standalone Viblyy Desktop gets built on.

## What it can do today

```
vibly-probe list     Audio sources and which are actually playing
vibly-probe watch    The same list, refreshed every second
vibly-probe raw      Unfiltered dump of every session — for debugging
vibly-probe duck <pid> [vol] [fadeMs]
vibly-probe restore <pid> [fadeMs]
vibly-probe demo     The whole chain: duck everything playing, wait 5 s, restore
vibly-probe fight <pid> [sec]   Imitate a player that writes its volume back
vibly-probe smtc     Windows media sessions and how they match WASAPI
```

`duck` and `restore` take one process and do one thing. `demo` runs
`DuckOrchestrator` — duck everything playing, defend the level, pause what refuses to
stay down, and take all three back. That class is the app's behaviour in one place, and
what step 6's state machine grows from.

## What is *not* here

**No state machine.** Commands are carried out as they come and the app has no memory of
why it ducked — only of what it did itself. Rule 1, the user always wins, is not enforced
here. That is step 6, planned below.

**No trigger.** Nothing tells this app that an AI answer has landed. Which AI the app is
for, and where each of its signals comes from, was decided 2026-09-18 — see
[the plan](#viblyy-desktop--the-plan).

## Viblyy Desktop — the plan

Decided 2026-09-18. Nothing in this section is built yet.

### Scope

The app is for AI that does **not** run in a browser tab:

| Where the AI runs | Examples | Signal | Status |
|---|---|---|---|
| a terminal | Claude Code | the agent's own hooks | first-party, deterministic — built first |
| its own program | Claude Desktop, the ChatGPT app, Copilot | UI Automation, or the app's own toast | unknown until [`desktop-measurement.md`](desktop-measurement.md) is run |
| a browser tab | claude.ai, chatgpt.com | — | the extension's job; a bonus here, not a goal |

The browser row is not a gap. The extension already covers it, and a way for the app to
see a tab again would reopen [the boundary](architecture.md#two-products-one-boundary). If
it is ever wanted, Chrome's Native Messaging is the route that does not bring back the
loopback socket, and it is a separate decision.

### Shape

One long-running process per user, and a short-lived client that talks to it:

```
signal sources                 inbox                 state                 hands
──────────────                 ─────                 ─────                 ─────
Claude Code hooks ─┐
  (viblyy signal)  ├──► named pipe ──► TurnTracker ──► DuckOrchestrator ──► WASAPI / SMTC
UIA watcher ───────┘   (one line of      (step 6)            ▲
  (in-process)          JSON each)           ▲               │
                                             └── volume events from WASAPI (rule 1)
```

Every source says the same three words — `turn-start`, `turn-end`, and later `working` — and
knows nothing about audio. Everything after the inbox knows nothing about where the words
came from. That is what lets the terminal source be built and dogfooded before the harder
one is even measured.

### The inbox — a named pipe, not a socket

`\\.\pipe\viblyy-<user SID>`, created with an ACL that admits the current user only.

The WebSocket was removed because any web page can open a connection to `127.0.0.1`; the
token existed to stop exactly that. A named pipe cannot be reached from a browser at all,
and the ACL keeps other accounts on the machine out, so there is no token and no pairing.
On .NET 8 the ACL needs `NamedPipeServerStreamAcl.Create` from
`System.IO.Pipes.AccessControl`; the plain constructor gives the default DACL, which is wider.

One JSON object per line, one line per message:

```json
{"v":1,"source":"claude-code","session":"<id>","event":"turn-end"}
```

`session` is the agent's own id for the conversation. Two terminals are two sessions, and
without the id a `turn-end` in one would be read as the end of the other.

**The client must never cost the user anything.** A hook runs in the user's terminal, and
the terminal waits for it. So `viblyy signal` writes its line and exits; if nothing
listens on the pipe it exits 0 at once and says nothing. A hook that fails or hangs because
the music app is closed would be a worse product than no hook.

**Its start-up time is unmeasured, and it may decide the packaging.** The binary is
self-contained and about 89 MB, and it will start once per prompt and once per answer. The
target is under 150 ms from a cold start. If it misses, the client becomes its own small
executable (NativeAOT) — the pipe protocol is what makes that swap free.

### TurnTracker — step 6

The state machine the extension already has, rebuilt for sessions instead of tabs. Same
rules, same numbers, so the two products behave alike to someone who has both:

- **Turn-start restores at once** under `duckAt: on-response-end`, the default.
- **Turn-end ducks after a 1200 ms grace** (rule 3), and a turn-start inside the grace
  cancels it. An agent that ends a turn and starts a tool call immediately is one turn, not
  two.
- **The most recent turn-start owns the music** — rule 5, with a session where the
  extension has a tab. A turn-end from any other session is ignored while the owner works.
- **The hand wins** (rule 1). A volume change the app did not make, on a source it has
  ducked, moves the baseline rather than ending the duck: `volumeBeforeDuck = v / duckFactor`,
  clipped to 1 — see [The hand moves the baseline](architecture.md#the-hand-moves-the-baseline-not-the-duck).
  A pause the app did not make releases the source entirely.

`on-response-start` is not offered for the terminal. It needs the first byte of the answer,
and no hook fires then — `UserPromptSubmit` is the send and `Stop` is the end.

**Recognising our own volume changes can be exact here, and in the browser it cannot.**
The extension tells its own writes from the user's with a ~500 ms echo window and a value
comparison, because an `HTMLMediaElement` gives no author. WASAPI does:
`ISimpleAudioVolume::SetMasterVolume` takes an event-context GUID, and
`IAudioSessionEvents::OnSimpleVolumeChanged` hands it back. A write carrying our GUID is
ours; anything else is the hand. Unverified: NAudio's wrapper passes `Guid.Empty` and does
not surface the context in its event handler, so this may need the raw COM call.

The state machine is pure — sessions, events and a clock in, commands out — so it is
tested without audio, in CI, which is the only place this compiles.

### Source 1 — Claude Code hooks

Two hooks in `~/.claude/settings.json`:

```json
{
  "hooks": {
    "UserPromptSubmit": [{ "hooks": [{ "type": "command", "command": "viblyy signal turn-start --source claude-code" }] }],
    "Stop":             [{ "hooks": [{ "type": "command", "command": "viblyy signal turn-end --source claude-code" }] }]
  }
}
```

The hook gets the session id as JSON on stdin; `viblyy signal` reads it from there rather
than from an argument.

The same settings file is read by Claude Code in the terminal, in the IDE extensions and in
the desktop app's Code tab. If the hooks fire in all three, one source covers all three —
expected, not yet verified.

**Installation starts as a snippet, not an installer.** Writing into someone's
`settings.json` means merging with hooks they already have, and a merge that goes wrong
breaks their agent rather than our app. `viblyy hooks` prints the block above; a
`viblyy hooks install` that merges and shows the diff comes after the first version works.

Other terminal agents are later, one at a time, and each is measured before it is listed —
the same rule as the provider registry. Some only signal the end of a turn; then the send
has no source and the music would stay down, so an agent with only one hook is not
supported until something stands in for the other.

### Source 2 — AI in its own program

Blocked on [`desktop-measurement.md`](desktop-measurement.md). The run takes about an hour,
needs no code, and answers whether this source exists at all:

- **Question 0** — does Claude Desktop already notify when an answer is done? If it does,
  it is both a competitor to the feature and a possible signal: an app with package
  identity can read other apps' toasts through `UserNotificationListener`, with the user's
  consent. It gives the end only.
- **Question 2** — do UIA events keep coming while the window is minimised? If not, the
  signal works only while the user is looking, which is exactly when it is not needed.

If both fall, the app does not support Claude Desktop, and the site says so. The silence
heuristic is not a fallback here: at ~15 seconds it is the same thing as no product.

If UIA holds, the watcher runs inside the app, not as a hook, and reads the stop button:
appears is `turn-start`, disappears is `turn-end`. Its labels are per language — the
registry already has "Stoppa svar" from another service — so they belong in data next to
the providers, not in code.

The ChatGPT app and Copilot follow the same run, after Claude, one at a time.

### Build order

| Step | Contents | Depends on |
|---|---|---|
| D1 | Split `desktop/` into a library (`AudioSessionController`, `MediaControls`, `DuckOrchestrator`) and two programs: `vibly-probe` stays the measurement tool, `viblyy` becomes the app | — |
| D2 | The inbox and `viblyy signal`; verified by hand, a terminal sending lines to a running app | D1 |
| D3 | TurnTracker with its tests; rule 1 through the event-context GUID | D2 |
| D4 | Claude Code hooks, dogfooded for real | D3 |
| D5 | The Claude Desktop measurement run, questions 0–3 | — (can run in parallel) |
| D6 | The UIA watcher | D3, and D5 passing |
| D7 | Tray icon, autostart (`HKCU\…\Run`, no admin), settings, installer, code signing | D4 |

Code signing is last in the order and first in importance for selling it: an unsigned exe
meets SmartScreen on every machine, and on a managed one it may not run at all.

### Open questions

- **Several sessions at once.** Rule 5 fits tabs, where you look at one at a time.
  Three Claude Code sessions in parallel is common, and "the most recent send owns the
  music" means the other two can finish unheard. Duck when *any* session finishes, and
  restore only when you write in that one? Undecided.
- **The permission prompt.** Claude Code's `Notification` hook fires when it waits for
  your approval — also a moment to come back. But approving is not a prompt, so no
  `UserPromptSubmit` follows, and the music would stay down through the rest of the turn.
- **Music that starts while ducked.** A player started mid-duck plays at full volume. The
  extension's behaviour in the same case should be looked up before this is decided.

## The fallback when the duck doesn't bite

A player that writes its own volume back cannot be lowered. After a duck the app checks
whether the value is still there, takes it back up to three times, and then pauses the
source via SMTC instead. That pause is recorded as the app's own, so the restore takes it
back — otherwise the fallback would leave the music switched off.

Only the player's own old value counts as it fighting. If the volume is anywhere else it
was the user's hand, and then the source is released entirely — rule 1 with no logic of
its own.

**`ReassertAsync` has a blind spot, and it is untested rather than absent.** The web layer
hit it on 2026-08-03: YouTube puts back *its own saved value*, not the one that applied
before the duck, so a value-based rule reads it as the user's hand every time. The tap
grew a value-agnostic branch for providers marked `reassertWhileDucked` — see
[`architecture.md`](architecture.md#when-the-player-puts-back-its-own-value). The app's
rule is unchanged and still value-based. No measurement says a desktop player behaves that
way, but `vibly-probe fight` cannot show it either: the counterpart holds the process at
precisely its old volume, which is exactly what the value-based rule assumes. Insufficient
in one layer, untested in the other.

## WASAPI and SMTC share no identity

This is the hard part of the fallback, and it is the piece most worth keeping.

WASAPI gives a process name. SMTC gives an `AppId`. For a desktop installation the name
suffices: `Spotify.exe` without the extension is exactly WASAPI's `Spotify`. For the same
app installed from the Microsoft Store there is no similarity at all — `Spotify` against
`SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify`.

The bridge is the package family, and it is already in data we hold. The WASAPI session's
identifier carries the path to the exe, and the folder under `WindowsApps\` is called
`Name_Version_Architecture__PublisherId`. The package family is `Name_PublisherId`, which
is exactly what SMTC writes before the exclamation mark.

If neither the name nor the family matches, the source gets no fallback, and that shows in
the log as "could neither be ducked nor paused".

**Verified 2026-08-01** against Spotify from the Microsoft Store, two turns in a row:
duck, three attempts, giving up, pause via SMTC — and `resumed 1 paused` at the next send.
The counterpart reported 75 rewrites, so a player that genuinely held out.

## Fades are serialised

`DuckOrchestrator` holds a semaphore and every ramp goes behind it. Two simultaneous ramps
against the same process give stuttering audio and a lost original volume.

The volume-before-duck is recorded **per process**, not per caller. Two callers ducking the
same Spotify must not be able to arrive at two different notions of what "back" means. That
mattered when several browsers could connect at once; it still matters, because the reason
was never the connections — it was the process.

## Building it

There is no local .NET toolchain on the development machine. CI is the only place this
compiles: `.github/workflows/desktop.yml`, which runs on every pull request touching
`desktop/`. The artifact it produces is the one tested by hand.
