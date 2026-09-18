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
here. That is step 6.

**No trigger.** Nothing tells this app that an AI answer has landed. Detection is a
browser problem and the extension is where it is solved; an app that reaches everything
needs an answer to this question that does not exist yet. It is the open end of the
product, not an oversight.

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

Three projects since 2026-09-18, sharing their settings through
`desktop/Directory.Build.props`:

| Project | Output | What it is |
|---|---|---|
| `Viblyy.Audio` | library | WASAPI, SMTC and `DuckOrchestrator` — the hands |
| `Vibly.Probe` | `vibly-probe.exe` | the measurement tool above; the published artifact |
| `Viblyy` | `viblyy.exe` | the app; published as the `viblyy` artifact, framework-dependent (6.9 MB zipped, needs the .NET 8 runtime) |
