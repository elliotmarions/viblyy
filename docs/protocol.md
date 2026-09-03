# The protocol between the sensor and the app

> **The client end no longer exists.** The extension stopped speaking this protocol on
> 2026-09-03, when it was scoped to the browser alone — see
> [Two products, one boundary](architecture.md#two-products-one-boundary). What is
> described below is implemented by `LinkServer.cs` and `LinkStore.cs` in the Windows
> app, which still build and still run; nothing calls them. The document is kept as the
> specification of that surface, and as the starting point for whatever drives Vibly
> Desktop when it reaches everything on its own.

Built in step 4. The sensor (the Chrome extension) was the client, the desktop app is the
server. The transport and the reasons for the choice are in
[`architecture.md`](architecture.md#transport--localhost-websocket).

```
ws://127.0.0.1:<port>/vibly
```

## The port

The server binds the first free port in **8393–8397** and writes down which it was. The
sensor saves the port that worked last and tries it first.

Remembering the port is not performance, it is legibility: Chrome logs every failed
WebSocket as a red error in the console regardless of us handling it, so a blind sweep
through the whole range gives five red lines every time the app is down.

A fixed port would have been simpler to document and worse to live with: an occupied port
is a normal state on a development machine, and the error it gives — "the app is not
responding" — points the wrong way.

### The sweep, and why it doesn't happen every time

Since 2026-08-03 the sensor sweeps the rest of the range only on **every fifth** retry. In
between, only the remembered port is tried.

Remembering the port only helps when the app answers. If it is down the whole range was
swept anyway, on every retry, forever — with the backoff at its ceiling that became five
red lines a minute in a situation the code itself describes as normal. Real errors drown in
that volume, which is the whole cost; no function was broken.

The outcome at rest: **1.8 lines a minute instead of 5** — four single attempts and one
sweep per five-minute period.

The price lies in a single case. If the app has moved to another port it isn't found until
the next sweep, so up to about five minutes. If it starts on its usual port the sensor
connects within a minute exactly as before, and the port only moves if something else got
there first.

The whole range is always swept at worker start and when the connection is switched on, so
a newly paired app notices none of this.

**Verified 2026-08-04.** That the cadence returns to a sweep every fifth round was computed
but never seen — and if it weren't true, a moved port would never be found again until the
extension was reloaded, a failure that looks like the connection has simply stopped working.
`tools/verify-sweep-cadence.mjs` imported `portOrder` and `retryDelayMs` from the client
and ran them, i.e. the code that actually ran and not a copy of the reasoning. Both the
client and that test went with the boundary on 2026-09-03; the measurement is kept because
it is the cadence a future client would have to reimplement:

| | Outcome |
|---|---|
| Sweep at round | 1, 6, 11, 16 — evenly every fifth |
| Wall clock between sweeps, settled | 300 s, i.e. **exactly** five minutes |
| The first window | 9 red lines over 104 s |
| At rest | 1.8 lines/min against 5.0 for the old code |

The last two rows are the same numbers measured by hand with the app stopped when the
change was made. That the model hits the hand measurement exactly is what makes the
computed numbers above trustworthy.

## The handshake

Two checks. Neither suffices alone, and that is the whole point:

| Check | Stops | Does not stop |
|---|---|---|
| `Origin` = `chrome-extension://<our ID>` | any web page — the header is set by the browser and cannot be forged by a page | another **program** on the machine, which writes whatever header it likes |
| Token in the first message | programs without read access to the token file | a page — if Origin were not checked and the token leaked |

Origin is tested **before** the upgrade: a rejected connection must never have been a
WebSocket even for a moment. A wrong origin gives `403`, a wrong path `404`.

The token is compared in constant time. A comparison that stops at the first wrong
character leaks how far a guess got.

If no `hello` arrives within **3 seconds** the connection is closed with `1008`.

The client opens:

```json
{ "type": "hello", "token": "…", "client": "chrome-extension", "version": "0.1.0" }
```

The server answers `welcome`, or `{ "type": "error", "code": "bad-token" }` followed by a
close.

`welcome.sources` is whatever the app's watchdog has had time to measure, never a
measurement made on the spot: an enumeration costs seconds on a machine with many output
devices, and the handshake has five to move in. The list is therefore empty for the first
few seconds after the app starts. Empty means "don't know yet", not "nothing is playing" —
`status` gives the whole list when it is needed.

## The token

Generated at the app's first start — 32 bytes from a cryptographic source, base64url — and
kept between restarts. A token that rotated at every start would have forced a new pairing
every time the app restarts.

```
%LOCALAPPDATA%\Vibly\link.json
```

Inheritance from the profile is broken when the file is written, so neither `Administrators`
nor `SYSTEM` remains in the ACL. The token is the only thing that separates the sensor from
any other program on the machine.

The sensor cannot read files. The user runs `vibly-probe pair`, copies the value and pastes
it under **Vibly Desktop** in the extension's settings. That is a deliberate manual step —
the alternative, the app writing the token somewhere the extension can read, makes it
readable to everything else too.

## Messages

All are JSON objects with a `type`. Commands from the sensor carry an `id`; the answer
carries the same `id` back. If no answer arrives within 5 seconds the sensor gives up on
that particular command — a desktop app that stays silent must never stop the music in the
browser from being ducked.

**`id` is a number.** The app reads the field only when `ValueKind` is `Number` and
otherwise answers `id: null` — the answer arrives, but cannot be paired with its question,
and whoever asked waits out their five seconds for nothing. The extension sends `nextId++`.
Measured 2026-08-15 with a client that sent a string.

### Sensor → app

| `type` | Fields | Means |
|---|---|---|
| `hello` | `token`, `client`, `version` | handshake, always first |
| `duck` | `volume` (0–1, a *proportion*), `fadeMs` | duck everything playing outside the browser |
| `restore` | `fadeMs` | take back what we ducked ourselves |
| `pause` | — | pause via SMTC instead of ducking — the extension's pause mode |
| `resume` | — | play again, but only what we paused ourselves |
| `status` | — | a snapshot of the audio sources |
| `ping` | — | keeps the connection and the MV3 worker alive |

**`volume` is a proportion of what is playing, not a level to lower to.** 0.15 means "turn
down to 15 % of the source's current volume", and is computed per source: two players at
different volumes are ducked to different numbers from the same factor. The sensor sends the
user's setting as it is, and both layers read it the same way — the web layer since
2026-08-12, the app since 2026-08-14. The reasons are in
[`architecture.md`](architecture.md#the-duck-level-is-a-proportion-not-a-floor).

Until then the app read the number as an absolute floor and returned without action when the
process was already below it, which is precisely the silent no-op the web layer had before
its change: a turned-down desktop player was not ducked, and it was reported as a successful
duck. The same number meant two different things depending on whether the music played in a
tab or in an app.

### App → sensor

| `type` | Fields |
|---|---|
| `welcome` | `app`, `protocol`, `sources` |
| `ack` | `of`, plus `affected`, `restored` or `resumed` respectively. `duck` additionally carries `pausedInstead`, `restore` carries `resumed` for what the fallback paused |
| `status` | `port`, `clients`, `sources` |
| `pong` | — |
| `error` | `code` (`bad-token`, `unknown-command`) |

A source in `sources`:

```json
{ "pid": 12345, "name": "Spotify", "device": "Speakers", "volume": 0.8,
  "playing": true, "browser": false }
```

`browser: true` means the app sees the source but never touches it — browsers mix all tab
audio into a shared session, so ducking there would have hit video calls too. Those are
controlled from inside the page instead. The sensor doesn't list them in the interface, but
needs them to tell "no music" from "the music is in a tab".

## What is *not* here

No state machine. Commands are carried out as they come, and the app has no memory of why.
Rule 1 — the user always wins — is so far only enforced in the web layer. Moving the
decision to the app is step 6.

No negotiated fallback. That a duck didn't bite is not something the sensor gets told in
time to do anything about — see below, the app takes that step itself.

## The fallback when the duck doesn't bite

A player that writes its own volume back cannot be lowered. After `duck` the app therefore
checks whether the value is still there, takes it back up to three times, and then pauses
the source via SMTC instead. That pause is recorded as the app's own, so `restore` takes it
back — otherwise the fallback would have left the music switched off.

The decision lies in the app, not with the sensor, and it is not the state machine that is
step 6. The app gets no memory of *why* it ducked, only of what it did itself — the same
kind of bookkeeping the volume-before-duck already is. Reporting back and waiting for a
`pause` instead would have cost a round trip mid-fade, and the sensor could not have
answered anything else anyway.

Only the player's own old value counts as it fighting. If the volume is anywhere else it was
the user's hand, and then we release the source entirely — rule 1 with no logic of its own.

That applies to **the app**. The web layer did the same until 2026-08-03, when YouTube showed
the assumption doesn't hold: that player puts back its own saved value, not the one that
applied before the duck, and therefore fell through as the user's hand every time. Since then
the tap has a value-agnostic branch for providers marked `reassertWhileDucked` — see
[`architecture.md`](architecture.md#when-the-player-puts-back-its-own-value).

`ReassertAsync` is unchanged and still has the same blind spot. No measurement says any
desktop player behaves that way, but `vibly-probe fight` cannot show it either: the
counterpart holds the process at precisely its old volume, which is exactly what the
value-based rule assumes. Insufficient in one layer, untested in the other.

The link between the layers is harder than it looks. WASAPI gives a process name, SMTC gives
an `AppId`, and they share no identity. For a desktop installation the name suffices:
`Spotify.exe` without the extension is exactly WASAPI's `Spotify`. For the same app installed
from the Microsoft Store there is no similarity at all — `Spotify` against
`SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify`.

The bridge is the package family, and it is already in data we have: the WASAPI session's
identifier carries the path to the exe, and the folder under `WindowsApps\` is called
`Name_Version_Architecture__PublisherId`. The package family is `Name_PublisherId`, which is
exactly what SMTC writes before the exclamation mark. If neither the name nor the family
matches, the source gets no fallback, and that shows in the log as "could neither be ducked
nor paused".

The web layer does the same for its part: `ducking-unsupported` from the tap pauses the tab,
and `restore` starts it again. Two layers, the same step, no shared decision.

The exception is a provider with `reassertWhileDucked`. There the tap corrects the player
instead of giving up, so `ducking-unsupported` never happens and the tab is never paused. The
fallback remains but is unreachable for exactly those services.

Testing it requires a player that fights, and none of the ones we've had does so
spontaneously. `vibly-probe fight <pid>` is the counterpart: it holds a process at its volume
for thirty seconds. Let an answer finish during that time and the whole chain shows in the
server log — three attempts, then a pause.

Verified 2026-08-01 against Spotify from the Microsoft Store, two turns in a row: duck, three
attempts, giving up, pause via SMTC — and `resumed 1 paused` at the next send. The
counterpart reported 75 rewrites, so a player that genuinely held out.

## Several clients

The server accepts several connections at once — two browsers, or a tab that has just
reloaded before the old connection had time to die. Fades are serialised behind a semaphore:
two simultaneous ramps against the same process give stuttering audio and a lost original
volume.

The volume-before-duck is recorded per process in the app, not per connection. Two sensors
ducking the same Spotify must not be able to arrive at two different notions of what "back"
means.
