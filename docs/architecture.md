# Viblyy — architecture

Turns the music down when an AI answer has finished streaming, brings it back when you send
the next message. Decided 2026-07-30.

## Product shape

Two parts, and it is not a design choice — it follows from two hard limits:

**AI detection cannot leave the browser.** The AI services are web apps. The alternatives to
an extension are MITM with our own root certificate (which looks like spyware to antivirus and
to the customer) or accessibility APIs against the DOM (slow and brittle). Neither is sellable.

**Per-tab music control cannot leave the browser.** Chrome mixes all tab audio in a separate
audio process, so Windows effectively sees one audio session for the whole of Chrome. An
external app that ducks "Chrome" also ducks your video call.

Therefore two products. As they stand on 2026-09-25 — the history of how they got here
follows below the table:

| | Viblyy (the extension) | Viblyy Desktop |
|---|---|---|
| Form | Chrome extension, MV3 | Windows tray app, C# / .NET 10, MSIX |
| Where | Chrome Web Store | Microsoft Store |
| Role | a whole product for AI and music in the browser | a whole product for AI and music outside it |
| Owns | its state machine, its settings, its UI, the provider registry | its own state machine (`TurnTracker`), its settings, its window; and, while the two are linked, the music settings for both |
| Music | web players in their own tab | WASAPI per process — Spotify, Tidal, foobar, VLC, everything but browsers |
| AI | webRequest + MAIN world tap | Claude Code's hooks, the Claude desktop app (UI Automation, its cache on disk) |
| Together | optional, through Native Messaging: each passes on what it decided, and the popup hands its controls to the app — see [Two products, one boundary](#two-products-one-boundary) | |

### Distribution lives in the extension

Decided 2026-08-12, and it is a reversal: until then this section said the app was the
product, that the extension was a free companion, and that distribution lay in the app and not
in the Chrome Web Store.

*Since then (2026-09):* the app became a product of its own, for AI outside the browser, and
went to the Microsoft Store rather than to a download on the product page. The reasoning
below still holds for the extension: it never presupposes the app, and is whole without it.

The extension is submitted to the Chrome Web Store and is the whole product for anyone who
plays music in the browser. Viblyy Desktop is downloaded separately from the product page by
anyone who plays music in an *application*, and only adds that source.

Three reasons, and none of them is taste:

**The extension is the only part that works on both platforms.** That was already in
[The floor requires no Mac](#the-floor-requires-no-mac) below — the analysis pulled this way
before the product shape did. Letting distribution hang on the Windows app is letting it hang
on the part that doesn't exist on macOS.

**That part is also the only one buildable without hardware we don't have.** The Windows app
is only built in GitHub Actions, and macOS desktop is still unanswered and requires a Mac. A
launch that presupposes the app presupposes the most uncertain thing we have.

**The table's `Owns` row was already wrong in the other direction.** The registry lives in
`extension/src/registry/providers.json` and is fetched by `registry.js`; the settings in
`chrome.storage.local`; the interface in the popup and settings page; the turn state in
`chrome.storage.session`. The app owned a token and a port on top of the per-process
volume, and owns only the volume now that the socket is gone. The code had therefore
already chosen, and the document described an intention that never happened.

The price is that we launch without the moat. Ducking a `<video>` element is something anyone
can do; the hard part is WASAPI per process. The extension first means the product page has to
carry the story about the ceiling until the app is available.

The consequence for the extension was that it must never presuppose the app, and the
attempts to satisfy that are the whole reason the link is gone. First `enabled` defaulted
to `false`; then the pairing had to be hidden in a store build as well, because an
interface offering a connection to something that doesn't exist produces one failure state
and no successes; then the gate had to be a registry field rather than a constant, so it
could be switched on without a submission; and then the gate had to control two things at
once, because hiding the interface alone would have left anyone already paired with a port
sweep running and no button to stop it.

Four mechanisms to keep half a product out of sight. On 2026-09-03 the half went instead —
see [Two products, one boundary](#two-products-one-boundary).

### The interface has a token layer

A consequence of the decision above: if the extension is the product, the popup is the first
thing anyone sees of it, and then it is not enough that it works.

Colours, radii, motion timing and typefaces live in `extension/src/ui/theme.css` and nowhere
else. The popup and the settings page never invent their own values — they may only add
*layout*. The rule exists because the opposite already happened: the buttons were green
(`#1a7f37`) while the brand mark in `tools/vibly.svg` is navy, and two colours that are not
related read as two products.

The accent is therefore the mark's own navy `#2E2A5D`, taken straight from
`tools/vibly.svg` — one value for the brand rather than two related ones to keep in step.

**One fill in both modes, and it costs two ratios.** A filled control is read against the
panel behind it and — for the slider — against the unfilled part of its own track, and
that track is `#CBD2E1` in light and `#33405B` in dark. Light needs a fill darker than the
first, dark needs one lighter than the second, and no single value is both: nothing put
here can clear the 3:1 that WCAG 1.4.11 asks for a control boundary on both sides. The
indigo that shipped until 2026-09-02 sat at 1.65:1 on that row for as long as it existed,
and nothing said so.

The navy is used in both modes anyway. That is a design decision taken with the numbers on
screen, not an oversight: one accent across both appearances was judged worth more than the
ratio. In dark it puts the fill at 1.31:1 on the panel and 1.26:1 on the slider track. What
carries a control there is not the fill but what sits on it — the label is white at 13,1:1,
the knob is white on navy, the slider handle is white at 10,4:1 against the bare track. The
shape is legible; the fill is a tint behind it.

For a week the file inverted instead, with a near-white fill in dark carrying the navy. It
cleared every ratio and was rejected on sight: the light chips read as holes punched in the
panel. `--brand` and `--on-brand` stay a pair regardless — the dark blocks simply override
neither now — because the indirection is what made that week reversible, and what keeps the
four rules that used to hard-code `#fff` from breaking if the fill ever lightens again.

`tools/verify-contrast.mjs` recomputes every one of those ratios out of `theme.css`. The two
rows under their floor are listed there as exceptions **pinned to the value they were
accepted at**: anything worse fails, and anything that climbs back over the floor fails as a
stale entry. A floor was lowered once, deliberately, to a measured place — the check was not
removed.

`--brand-ink` is a separate thing: the brand as *text* — links, the settings page’s
summaries, the ducking meter — never on a fill, so it is measured against the grounds it
sits on instead. It kept the old indigo `#4338CA`/`#818CF8` through the accent change
earlier the same day, and that leftover is what made dark mode read as muddy: a periwinkle link beside
a violet label on a blue-tinted panel is three chromatic families in one small window. It
is now the navy itself in light (13,1:1 on white) and a light tone at the navy’s own hue
in dark, `#9895BB` — 245° rather than the periwinkle’s 234°, at a third of its saturation.
The retired hexes are banned by value in `verify-contrast.mjs`, because a palette grows an
exception back one literal at a time.

Both appearances since 2026-08-22 — see
[The appearance is choosable](#the-appearance-is-choosable-and-that-requires-three-modes--not-two).
`color-scheme` is not cosmetic: without it Chrome draws its own parts after the wrong mode, and
a scrollbar of the wrong colour shines in the middle of the panel.

No emoji. They are drawn by the system typeface, cannot be coloured with tokens and sit
outside the rest of the icon language; the icons are strokes in a `<symbol>` sprite in the
popup's markup, all with the same stroke width. The music icon is the same three bars as the
brand mark.

Two traps when measuring in a browser: a tab that isn't compositing frames (a hidden panel)
freezes every `transition`, and then `getComputedStyle` reports the starting value — it looks
as if the rule doesn't apply. `getComputedStyle` on `::-webkit-slider-runnable-track` also
doesn't answer about the slider's fill; it has to be seen.

## Two products, one boundary

**Reopened 2026-09-23, through Native Messaging** — Elliot wants Viblyy Desktop to follow
AI in the browser too. What the extension decides (`duck`, `restore`, `release`) is passed
on by `background/desktop.js` to `desktop/Viblyy/NativeHost.cs`, and the app moves the
music outside the browser at the same moments. It is not the seam that was removed below:
there is no socket a web page can open (Chrome starts the app's exe, and only for our
extension ids), the browser does not own the app's lifetime (what Chrome starts is a relay
that exits), and it is optional — `nativeMessaging` is an optional permission behind a
switch in Settings, so the extension alone is still the whole product. The app never ducks
a browser's own audio, so the two cannot duck the same thing. Details in
[`desktop.md`](desktop.md), "The browser, through the extension".

**Both ways, and the app sets the music up** — 2026-09-24 and 2026-09-25. The extension
keeps a port open to the app, so the app's decisions for Claude Code and Claude Desktop move
the tabs too ("And back" in `desktop.md`). The app also sends what it is doing and its
music settings — Turn down or Pause, the level, when the music goes down — and while the
two are linked those are the settings in force for the tabs as well, kept as the
extension's own so they hold after the app closes. The popup hands its controls over to a
"Working in Viblyy Desktop" panel, with a button that opens the app's window. The rule
above still holds in the other direction: nothing the extension needs to work comes from
the app, and with the app closed the popup is the whole product again.

What follows is the decision as it stood on 2026-09-03, kept because its reasons still
hold for the shape the link must not take.

Decided 2026-09-03. **The extension is the browser and nothing outside it.** The AI it
watches is in a tab, the music it turns down is in a tab, and there is no third thing it
reaches. The Windows app is the other product, and its remit is the opposite one: reach
everything, the browser included.

They used to be one thing with a seam down the middle — the extension detected the turn
and sent orders over loopback to an app that ducked what the browser could not. That is
gone. `desktop-link.js`, the pairing box under Advanced, the `desktop.available` field in
the registry, the loopback permission and the two tests that only measured the link were
removed together, because a seam kept half-open is worse than either whole: it made every
statement about the product conditional on which half you had installed.

**What it costs.** Whoever plays music in the Spotify desktop app gets nothing from the
extension. That is now a plain sentence rather than a pairing flow that can be in one of
three failure states, and it was already the truth on macOS, where no app exists to pair
with. See [Platform](#platform).

**What was kept in `desktop/`, and on what test.** Everything that helps build the app;
nothing that only served the browser. `AudioSessionController.cs` and `MediaControls.cs`
are the capabilities and are untouched.

`LinkServer.cs` looked like transport and was not. Its command handlers held the app's
only orchestration — duck everything playing, defend the level against a player that
writes its own value back, pause what refuses to stay down, and take all three back
together. Nothing else had it: the CLI's `duck` lowers one process and is done. That is
now `DuckOrchestrator.cs`, and `demo` runs it, so the chain is exercised rather than
merely stored.

What went with the server was the part that existed because a *browser* was the client:
the `Origin: chrome-extension://<id>` check, the pairing token, `LinkStore.cs`, and the
`serve` and `pair` commands. Keeping the socket without the token was not an option —
any web page can open a WebSocket to `127.0.0.1`, and an unauthenticated server is worse
than no server. Either both stay or both go, and with no client, both go.

The app's own knowledge moved to [`desktop.md`](desktop.md): the SMTC fallback, the
WASAPI/SMTC identity bridge, and the measurements behind them.

## Music control — one generic layer

The goal is to avoid a catalogue of service-specific adapters. One mechanism covers almost
everything the extension can reach:

```
Web players  →  HTMLMediaElement.volume in a content script  (per tab)
```

The Windows app has its own, unconnected to this one:

```
Desktop audio  →  WASAPI IAudioSessionControl2.SimpleAudioVolume  (per process)
```

Fallback chain per source:

```
adapter (only where the generic one breaks)
  → the generic mechanism above
  → SMTC play/pause or tabs.update({muted}) — blunt but never fails
  → Web Audio gain node — only with explicit opt-in
```

Web Audio is last on purpose: `createMediaElementSource` cannot be undone for the element, and
on a cross-origin source without CORS the output becomes *silent* rather than ducked. Better a
blunt mute than a silent player.

The step down the chain is taken automatically since 2026-08-01: the tap steps down after
`ducking-unsupported`. What is paused is recorded as ours, so the restore takes it back.
The app implements the same rule on its own side, after three failed attempts to hold the
volume — the same idea reached twice rather than one rule crossing a wire.

Since 2026-08-03 there is a provider that does **not** take that step: a service marked
`reassertWhileDucked` in the registry corrects the player instead of giving up, and therefore
never reaches the pause. Right for the two services that carry the flag today — ducking does
work there — but it means the chain has a hole: a flagged service that still cannot be ducked
has no way onward. See the section on value-agnostic recognition below.

The app's half is verified the same day against a player that genuinely fought back. The web
layer's half is verified 2026-08-03, and in the same way: no web player we have writes its
volume back, so the counterpart had to be built. A `new Audio()` with a stream from an
oscillator at gain 0.001 is a real `HTMLMediaElement` that the tap registers via the
constructor patch, is inaudible, and writes back `volume = 1` every 60 ms. The outcome: three
`player-restored-volume` 60 ms apart, `ducking-unsupported`, and the tab paused.

Two things make the counterpart dependent on a real player beside it. The enumeration is
`chrome.tabs.query({ audible: true })`, and the tone is too quiet to flag the tab itself — so
it has to sit in a tab that is already audible. And `isPlaying()` requires `currentTime > 0`,
which a `srcObject` stream only reaches a while after `play()`.

The test also showed that giving up leaked: `duckedByUs` is unset, and after that the player's
continued writes fell through to user attribution — ten `actor: user` over 600 ms, each one a
message to a service worker that only handles `diagnostic`. The element then carries
`duckingUnsupported` until the next duck, and writes matching the volume before the duck are
silenced.

`IAudioMeterInformation` additionally gives per-process peak measurement, which makes "is
music playing right now?" a measurement instead of a guess. That is the answer to rule 2 — if
nothing was playing when the message was sent, start nothing.

## AI detection — SignalStack

Layers that fall through, and that report which layer was actually used.

| Tier | Signal | Note |
|---|---|---|
| 1 | `chrome.webRequest` against the provider's completion endpoint | primary, ground truth |
| 1.5 | MAIN world tap on `fetch`/`WebSocket` | for WebSocket providers, and a more exact sentinel |
| 2 | MutationObserver on the stop button | fallback — and the only signal for WebSocket providers |
| 3 | Silence heuristic | last resort, threshold ~15 s |

Measured on claude.ai 2026-07-29: the network signal is 0.5–8.9 s ahead of the DOM signal.
See [`providers/claude.md`](providers/claude.md).

### When tier 1 doesn't exist at all

`chrome.webRequest` does not see WebSocket traffic. Claude Code streams the whole answer over
`wss://claude.ai/v1/sessions/ws/…/subscribe`, and for that provider there is therefore no
network signal to fall back on — tier 2 *is* the signal.

This section is about the mechanism and applies to every provider in that situation — Copilot
is the second since 2026-08-09. Site facts for the two are in
[`providers/claude-code.md`](providers/claude-code.md) and
[`providers/copilot.md`](providers/copilot.md) respectively.

It made a silent bug visible, measured 2026-07-31. The DOM sensor matched Code via claude's
`*://claude.ai/*` and reported sends, whereupon the undo in `noteUserSent` waited ten seconds
for a completion request that does not exist. The music was ducked mid-answer, every time, in
a turn that took 29 seconds. A provider that has no confirming request therefore sets
`confirmWithinMs: 0`.

The provider chooses its signal with `completion: "dom"`. Two signals for the same turn would
be worse than one: they say the same thing at different times, and the late one always wins by
arriving last.

That is exactly what happened anyway, all the time, until 2026-08-03. Under tier 2 both
`dom-send` and `dom-stopbutton` reported the same turn as started, so every turn gave two
`restore`s. The debounce in `act()` should have caught it but is 250 ms, and the button is
measured at 261–262 ms after Enter — it missed by eleven milliseconds. With default settings
the damage was only duplicated broadcasts and a restarted ramp, because `fadeInMs` was 450 ms
then and the second signal landed mid-ramp. But in the measured case where the session is
provisioned the button took 3639 ms: by then the ramp is done, `volumeBeforeDuck` is cleared,
and in `resumeMode: "always"` the target becomes `?? 1` — the music is pushed to full volume
wherever the user had it.

No time limit catches 3.6 seconds. The idempotence belongs to the turn, not to the clock, and
now lives in `noteDomGenerating`: if there was a registered send, the button confirms that
turn rather than announcing a new one. The 15 s window exists only because a provider with
`confirmWithinMs: 0` has no undo timer — without it, a leftover entry could have swallowed the
next turn's signal, which is worse than the duplication it fixes.

Verified 2026-08-03 in a Code session that also had to be resumed, i.e. the slow case. The log
for a whole turn:

```
unknown → music back (signal: dom-send)
claude-code: the stop button confirms the send (tab …)
claude-code: DONE (tab …, stop button)
claude-code → ducking (signal: dom-stopbutton)
```

One resume, one duck. The `unknown` in the first line is a small blemish of its own: at
`dom-send` the provider id is not yet set, because `noteUserSent` reads
`state.tabs[key]?.providerId`, which is first written by `noteDomGenerating`.

**What `confirmWithinMs: 0` costs, written down.** The undo is not merely unnecessary under
tier 2 — it is *absent*, and that is a different thing. `onKeydown` does not check whether the
composer holds any text, so any Enter inside it is reported as a send. Under tier 1 that is
harmless: the ten-second undo takes back an Enter that led nowhere, which is exactly what it
was built for. Under tier 2 nothing does. `noteUserSent` returns at `if (!confirmWithinMs)`
before arming any timer, so an Enter that starts no turn brings the music up and **leaves it
up until some later turn ends**.

That is the price of the fix of 2026-08-22, not a regression: the timer had to go because it
ducked in the middle of answers it could not see the transport of. It is worth knowing that we
bought quiet on real turns with a stuck restore on stray ones.

The cheap guard would be to ignore an Enter in an empty composer. It is not free — a send
carrying only an attachment has an empty composer too, and under tier 1 missing that send
costs the 71–4081 ms the DOM signal exists to save. Measure both before choosing.

**Seen once, unexplained**: 2026-08-26, `+1753.19s unknown → musik tillbaka (dom-send)` on
Copilot with no `ducking` before the next send 23.6 s later. Consistent with a stray Enter —
the provider id stayed `unknown`, so no stop button was ever registered for it — but the user
was not certain whether they pressed Enter twice, and a guess is not a measurement. The
mechanism above holds either way; only this instance is unaccounted for. The trace line is
quoted as it was printed in August 2026; it has since been translated and now reads
`music back`, which is what to grep for in a fresh log.

### Claude Desktop's chat, read from outside — measured 2026-09-19

The run in [`desktop-measurement.md`](desktop-measurement.md), step D5 of the desktop plan.
It decides whether Viblyy Desktop can follow the chat in Claude Desktop, where no hook runs.

**Setup.** Windows 11 (build 26100), Claude Desktop 2.2553.1 with its interface in English,
one laptop. Instead of Accessibility Insights: a PowerShell poller on the managed UIA
client. Every ~0.4 s it read the main window's whole tree and logged a line whenever
something changed:
- a Button whose name starts with "Stop"
- the number of elements whose `ClassName` contains `standard-markdown`, and the length of
  their text
- the number of `StatusBar` elements, which is how Chromium exposes `role="status"`

It logged lengths and times, never text. Four turns with web search, each over a minute: one
focused, two minimised, one behind another window.

| Question | Answer |
|---|---|
| 0: a notification when the answer is done | **Probably not; corrected the same night (see D6b below).** A Claude notification did arrive, but it was created at 00:51:10, 5 s after the next turn was sent and after the window had been restored from the previous one. It does not line up with an answer ending. |
| 1a: the stop button | **Yes.** In the chat it is named "Stop response"; in the Code tab it is named "Stop". It appeared when the turn started and went away when it ended. The Swedish label was not measured. |
| 1b: `standard-markdown` | **Not found**, in any poll, in any mode, although HTML classes are otherwise exposed (`ProseMirror` on the composer, for example). Either Desktop's build names it differently or that element is not exposed. The tree was not dumped during an answer to find out. |
| 1c: the working signal | `role="status"` elements exist (8–22 of them), but their name was empty in every poll. |
| 2, minimised | **Falls.** Both turns kept "Stop response" in the tree for as long as the window was minimised (2 min 8 s and 1 min 35 s). It disappeared within 0.6 s of the window being restored. The answer had finished long before, because the notification had already come. |
| 2, behind another window | **Holds.** The button went away while the window was still covered. |
| 2, focused | Holds. |
| 3: the cost | Not measured. Each read of the tree took 40–570 ms and grew with the conversation (up to 546 nodes), so a product would need UIA events rather than polling. |

**What it means.** Read from outside, a minimised Claude Desktop reports the end of an answer
only when you come back to it. That is the outcome `desktop-measurement.md` calls worse than
no signal, because the music would drop just as you return. Covered or focused, the stop button
works as both the start and the end. Minimising is the typical "walk away" case, and there the
only end signal left is the notification from question 0. An app with package identity can read
it through `UserNotificationListener`, with the user's consent.

**D6b, the notification, measured later the same night.** A probe with package identity
(a sparse package registered with an external location, which needs Developer Mode) got
`UserNotificationListener` access at once, with no consent dialog. It could subscribe to
`NotificationChanged`, and it could see Claude's toasts: 6 of the 9 in the notification
centre came from `Claude_pzs8sxrjxfjjc!Claude`. It logged the sending app only, never the
text.

But no chat answer produced a Windows toast:
- 0 of 3 turns with Windows notifications for Claude switched off (minimised with Do not
  disturb on, minimised with it off, and focused)
- 0 of 1 turn after they were switched on (minimised, Do not disturb off)

That last answer notified the person's *phone* instead. On this machine, Claude Desktop
reports a finished chat answer as a mobile push, not a Windows notification, so the
notification is not the end signal for a minimised window. The older Claude toasts most
likely came from Code sessions waiting for input.

A minimised chat is therefore not followed, and the candidates left to measure are:
- whether Claude flashes its taskbar button (`HSHELL_FLASH`)
- whether it changes its window title
- whether a Claude Desktop setting sends the notification to Windows as well

**The taskbar and the title, measured 2026-09-19 at 13:18** with
`tools/measure-minimised.ps1`: four chat turns, sent and then minimised, eight minutes in
all.
- **Taskbar flash: none.** Not one `HSHELL_FLASH` in four turns. The probe had caught three of
  three from a `FlashWindowEx` sent from outside earlier the same day, so the silence is
  Claude's, not the probe's.
- **Title: no change.** Six characters with the same hash from start to finish.
- **Other shell messages:** only `activated`, and every one was the person restoring the
  window.

Both candidates are closed.

**What did move is the CPU.** The probe logged Claude Desktop's own processes each second.
Claude Code, which is `claude.exe` from another folder, was excluded. While minimised, the
series has three levels:

| Phase, while minimised | CPU, summed |
|---|---|
| thinking, before any text | 0.0–0.1 % |
| the answer streaming | a steady 0.3–0.9 % |
| after the answer | 0.0–0.1 % again |

Read by eye against the marks, the step down came:

| Turn | Sent | Step down | Marked done |
|---|---|---|---|
| 1 | 13:19:41 | ≈13:21:40 | 13:21:40, amid several restores |
| 2 | 13:22:14 | 13:23:26 | 13:23:44, from the phone |
| 3 | 13:24:10 | 13:26:34 | 13:27:04, after a restore at 13:26:51 |
| 4 | 13:27:11 | 13:27:42 | 13:27:49 |

In all four turns, the step down came before the person knew.

It is a heuristic and should be read as one:
- n=4, on one machine.
- Minimising and restoring each spike to 3–12 % for a second or two, so a rule has to let
  those settle.
- Not measured:
  - an answer that pauses mid-stream for a search or a tool. That would look like an end.
  - a Code session streaming in the same window, which would hold the plateau up.
- A naive rule, 5 s of plateau then 3 s at or below 0.15 %, got turn 3 wrong. It read the
  decay after a minimise as a plateau, and the thinking phase after it as the end.

**Not answered here.**
- whether UIA *events* also stop while minimised; this was a poller
- the Swedish label
- where the answer container went (1b)
- latency against the truth
- the cost of keeping the tree switched on
- whether the ChatGPT app and Copilot behave the same way

**The CPU rule, measured live on 2026-09-21 (12 cores).** Four answers without a search each ended once, at the right time. The web searches showed three problems:
- **The CPU moves in steps of one scheduler tick.** On 12 cores that is 0.13 % a second, and two ticks read as 0.25 or 0.26. A one-tick dip broke the five-second run, and 0.25 fell outside the band. Two of four answers never ended. A one-second gap is now allowed, and the band starts at 0.2 % (PR #74).
- **A search pauses the stream.** The answer streams, pauses 5–10 s while the search runs, and streams again. The pause looks like the end, so the music came down 10–20 s early.
- **Some answers barely move the CPU.** Two short minimised answers never reached the plateau.

**Other signals checked the same day, before the cache:**
- **Windows notifications:** none for a chat answer, whether the window was minimised or behind another window. "Response completions" was on, and the notification went to the phone. Windows had Claude notifications only for Code sessions.
- **Network I/O of the network service** (`GetProcessIoCounters`, no admin): the pause and the end look the same. The counter is mostly IPC. Traffic per connection needs admin, which the product cannot ask for.

**The end is in the chat's cache on disk.** claude.ai persists its query cache in IndexedDB. Chromium writes a value that large as a blob file under `%APPDATA%\Claude\IndexedDB\https_claude.ai_0.indexeddb.blob`. Every save writes a new file and deletes the one before.
- **Format:** `ff 11 02` wraps raw Snappy, which holds a V8-serialised value. Each message object is `uuid` (with `rowKey` for an answer), then `sender`, `index`, and on to `stop_reason`.
- **When the answer appears:** a new answer is added only once the server has finished it, with `stop_reason` set. It was saved 0.4 s after the server's own `updated_at`. That held minimised and behind another window. The saves during a search pause did not contain it.
- **The window up:** the screen was still typing the answer out when it was saved. In one turn the stop button stayed 20 s longer. With the window up, the stop button stays the end, and the saved answer is only remembered for a minimise that follows.

| Answer, minimised | Saved (turn ended) | CPU rule would have said |
|---|---|---|
| web search, 14:52:07 | 14:52:36.5 | 14:52:45 |
| long, 14:53:49 | 14:54:19.7 | 14:54:31 |
| web search, 15:08:47 | 15:09:04.6 (server 15:09:04.19) | 15:09:14 |

`ChatCache` reads only each answer's uuid and whether `stop_reason` is set. The text is in the same file and is never read, and no real cache file is a test fixture. Live on 15:15–15:16, three minimised answers (two with a web search) all ended from the cache. Elliot heard each one land within a second or two of the phone's notification.

The format belongs to claude.ai, not to anyone who publishes it. If anything in it does not look as expected, the reader gives up quietly and the CPU rule takes over.

**Long answers, later the same day.** Three long answers were sent and minimised at once. They streamed at 0–0.5 % with quiet runs of 3–4 s, and the 3-second CPU rule ended two of them 15–23 s early. In one of those, the cache saved the answer 23 s after the CPU had already ended the turn. While the cache is read, the CPU now needs 20 s of quiet (PR #80). The next three long answers all ended from the cache, 35–43 s after the send.

**Sent, then minimised at once.** The stop button shows 0.34 s after a send. A window minimised right after hid it within 0.12 s, and a look every half second never saw the turn start. The chat's "Send message" button is on while there is text in the box and goes off at the send (PR #79). While it is on, the watcher looks every 0.15 s. A turn starts if the window is minimised in either of these cases:
- within 2 s of the send button going off with no stop button
- within 1 s of a look that still had text in the box

A draft minimised in a hurry is then taken for a send. The music comes up, and the turn closes quietly when the window is back.

### Claude Desktop's Code tab with a cloud session — measured 2026-09-27

A Claude Code session that runs in the cloud has no hook on this machine. Opened in Claude
Desktop, Viblyy Desktop heard nothing of it, and Now said "No session yet". The run is in
[`desktop-measurement.md`](desktop-measurement.md#the-code-tab-with-a-cloud-session), with
the probe [`tools/measure-code-tab.ps1`](../tools/measure-code-tab.ps1).

**Setup.** Elliot's machine, Claude Desktop with its interface in English. The session was a
cloud session in the Code tab. The probe read the window's buttons every 0.4 s and logged
"Stop", "Send" and the window's state, never text. There were five turns: one in front, three
behind another window, and one minimised.

| Question | Answer |
|---|---|
| 1: "Stop" with a cloud session | **Yes.** It showed at the send (2.2–2.6 s before the hand's mark, which lags) and went at the end, 1.5 s before the hand saw the answer done. Turns were 6–32 s. |
| 2, behind another window | **Holds.** All three turns ended while the window was covered. |
| 2, minimised | **Falls, as in the chat.** "Stop" stood from 22:35:57.8 until the window came back at 22:36:55.6, and went 0.12 s later. |
| 3: a Windows notification at the end | **Not shown.** One was marked in the first run, 17 s after a short turn ended, and none in the minimised turn. |
| 4: what tells cloud from local | **Not answered.** The local snapshot was not taken. |
| "Send" | On while there is text in the box and gone at the send, like the chat's "Send message". |
| The cost | 71–243 ms a read, 38–204 buttons. |
| The CPU | **Useless here.** Claude Desktop ran at 3–5 % idle and 10–30 % through a cloud turn, with nothing that marks the end. |

**What was built.** `ClaudeDesktopWatcher` reads "Stop" and "Send" in the same look as the
chat's buttons and posts them as the session `claude-desktop/code` through a
`StopButtonTurns` of its own. That gives the same rules as the chat: nothing counts
minimised, and the catch-up after a restore is quiet. It has no cache and no CPU rule, so a
cloud turn that ends minimised leaves the music where it was.

**A local session that ends minimised — measured 2026-10-02.** It was reported as the music
staying up after an answer with Claude Desktop minimised. The hooks would have covered it
and ran an exe that was gone (see `ClaudeCodeHooks.Repair`), which left the tab's button,
standing still. Claude Desktop keeps a file per Code tab session,
`claude-code-sessions\…\local_<id>.json` in its data folder, and `completedTurns` in it
went up at the end of each of three turns: 1.2 s and 1.9 s after the button went with the
window shown, and at 11:14:36 in a turn minimised from 11:14:25 to 11:14:50. `CodeSessionFiles`
reads that count, and a turn open in a minimised Code tab ends on it
(`StopButtonTurns.CountedDone`). With the window up the button stays the end.

Not measured: a cloud session, which may have no such file and then stays as above; two
sessions working at once, where the one sent to last is taken for the one in the window;
and the Mac, where none of this is wired.

**Where Claude Desktop keeps its files.** The same day showed that the Claude Desktop from
the Microsoft Store keeps them inside its package
(`%LOCALAPPDATA%\Packages\Claude_…\LocalCache\Roaming\Claude`) and that `%APPDATA%\Claude`
did not exist on that machine. The chat's cache and the language were looked for there and
never found. `ClaudeDesktopData.Folder` now takes whichever of the two was written to last.

A local session in the Code tab is heard twice, through its hooks and through the tab. The
tracker keeps the hooks: a tab turn-start within 5 s of a hook's `turn-start` is ignored with
its end, and a hook `turn-start` within 5 s of the tab's removes the tab's session
(`TurnTracker.HookTwin`). The gap is not measured in Claude Desktop. On claude.ai/code the
button showed 0.26–3.6 s after the send. The price is that a cloud turn sent within 5 s of a
local one is not followed.

The tab's button also goes in the middle of a turn: "Stop" is "Send" while the next message
is typed, and another session or view in the window takes the button with it. Seen on the
Mac on 2026-10-05 (macos.md): after the first such going the button's return was a cloud
turn to the tracker, and its next going put the music down under someone typing. So once the
tab's turn is a hook's twin, the tab is not heard until that session's turn is over —
answered, closed, or silent for an hour (`TurnTracker.TwinHeld`), which is for one killed
mid-turn. The price grows with it: a cloud turn in the tab while that local session works
is not followed. The ChatGPT app's button is not held this way, since nothing of the kind
has been measured there.

A session in the cloud has no hook to hold the tab for it, and the same day showed the same
fault there: the button went 1.8 s after the send, as the first word was typed. So the Code
tab's `StopButtonTurns` is made with `draftHidesStop`: a stop button that goes with the send
button on in its place has not gone, and the turn stays open until the stop button is back,
or until the draft has been gone for four seconds without it (`DraftThenStop`: a draft sent
brings the stop button, 0.26–3.6 s after the send on claude.ai/code). An answer that ends
behind a draft is then not heard at its end. The chat's reader is as it was; whether its
stop button goes while one types has not been looked at.

### The ChatGPT app for Windows — measured 2026-09-28

It decides whether Viblyy Desktop can follow the ChatGPT app the way it follows Claude
Desktop. The run is in
[`desktop-measurement.md`](desktop-measurement.md#the-chatgpt-app-for-windows), with the probe
[`tools/measure-chatgpt-app.ps1`](../tools/measure-chatgpt-app.ps1).

**Setup.** Elliot's machine, Windows 10, the ChatGPT app from the Microsoft Store with its
interface in Swedish. Three turns, each a prompt that took 1–2 minutes: the first sent in
front and covered by another window after a minute, the second covered throughout, the third
minimised throughout. The log's clock is local time (UTC+2).

**The app is Codex.** The package is `OpenAI.Codex_2p2nqsd0c76g0` (version 26.924.2738.0), and
its exe is `app\ChatGPT.exe` in it. The window is Chromium (`Chrome_WidgetWin_1`), like
Claude Desktop's. The app keeps its Electron data in `%APPDATA%\Codex` and its sessions in
`%USERPROFILE%\.codex`, the same folder the Codex CLI uses. The probe watched the package's
folder and `%LOCALAPPDATA%\OpenAI` and saw nothing written there. The files it wrote were found
afterwards by their times.

| Question | Answer |
|---|---|
| 1: what the app is | `ChatGPT.exe`, Chromium, from the package `OpenAI.Codex`. |
| 2: a button only while writing | **Yes, "Stoppa"** (Swedish; the English label was not measured). It replaces "Skicka" (Send) in the composer. Between them, "Tänker" (Thinking) and "Kommando körs" (Running a command) come and go as the turn works, and at the end "Arbetade i 1m 51s" (Worked for …) is left in the chat. None has an automation id. |
| 2, behind another window | **Holds.** In turns 1 and 2 "Stoppa" went while the window was covered, 0.7 s and 6.9 s after the session file said the turn was done. |
| 2, minimised | **Falls, as in Claude Desktop.** Minimised from 13:09:24.7, "Stoppa" stood in the tree until the log ended at 13:10:52, although the turn had ended at 13:10:39.9. What happens on restore was not logged. |
| 2, in front | The tree stood still for 10 s after the first send (13:05:13–13:05:24, CPU up to 97 %), so "Stoppa" showed only then. Later, while in front, "Tänker" and "Kommando körs" followed within a poll. |
| 3: a Windows notification | **Came in the two turns that ended unseen:** 0.6 s after "Stoppa" went (covered) and 3.3 s after the turn ended (minimised). The first turn's end was not marked. |
| 4: the CPU | **Useless.** 1–2 % through thinking, both covered and minimised, with a short 5–30 % blip at the end that is no larger than the blips at other times. |
| 4: a file at the end | **Yes, and it is the best signal.** See below. |
| The cost | 40–320 ms a read, 89 buttons; one read of 482 ms saw each button five times over while the window came forward. |

**The session file.** Each chat is a JSONL file in
`%USERPROFILE%\.codex\sessions\YYYY\MM\DD\rollout-<time>-<id>.jsonl`. Each turn writes an
`event_msg` with `payload.type` `task_started` when it begins and `task_complete` when it
ends. All three turns wrote both, minimised too:

| Turn | `task_started` | "Stoppa" came | `task_complete` | "Stoppa" went | Notification |
|---|---|---|---|---|---|
| 1, front then covered | 13:05:14.69 | 13:05:24.1 (tree stood still) | 13:07:07.84 | 13:07:08.54 | not marked |
| 2, covered | 13:07:41.70 | 13:07:42.53 | 13:08:56.00 | 13:09:02.87 | 13:09:03.5 |
| 3, minimised | 13:09:22.86 | 13:09:23.73 | 13:10:39.95 | never, while minimised | 13:10:43.2 |

`task_complete` follows the final `message` by 0.6 s. The window's "Stoppa" goes 0.7–7 s
later, while the window still reveals the answer that has already arrived. So the file is a
little early for the eye, but not for the answer.

**What it means.** The button idea holds for the ChatGPT app as it does for Claude Desktop,
and falls when minimised in the same way. Its labels follow the app's language, and Viblyy's
watcher knows only English names today. The session file does not have these problems: it
is written in every window state and in every language, it names the start and the end, and
it lies outside the package, where Viblyy Desktop can read it. It also covers the Codex CLI,
which writes the same files.

**What was built.** `CodexWatcher` follows the session files and posts `task_started` as a
`turn-start` and `task_complete` or `turn_aborted` as a `turn-end`, into the same loop as
the hooks, so to the tracker each conversation is one more session. It needs no hook and no
setting, and with no `.codex` folder it reads nothing.

- **Which files.** Those in the day folders of the last two days, scanned every 5 s, and any
  file a `FileSystemWatcher` reports written. Codex keeps the file open, and Windows updates
  an open file's size in its folder late, so the length is read from the file itself, as
  `TranscriptWatcher` does. A file made in the last 30 s is read from its start, so its
  first send is heard. Any other file is read from its end, so turns from before Viblyy
  started are not replayed.
- **How often.** Every 250 ms for a file that grew in the last 10 minutes, and at each scan
  for the rest.
- **Who.** The first line's `originator` tells the app (anything with `desktop` in it,
  `codex_work_desktop` measured) from the CLI. The app is shown as "ChatGPT" with no folder,
  because its folder is made per conversation and named after the prompt. The CLI is shown
  by its folder, as Claude Code is. A file whose `source` is an object (a subagent) or whose
  `thread_source` is not `user` is not followed, since its end is not the answer.
- **When.** "As it arrives" does not reach these sessions: the end ducks after the grace,
  as for Claude Desktop's chat. `task_complete` comes 0.6 s after the final message, so
  there is little to gain.
- The extension keeps the surfaces `chatgpt` and `codex` (`desktop.js`). Its popup
  reads only the phase, so it showed these turns before that too.

**Codex in WSL.** The ChatGPT app ships a Linux `codex` beside `codex.exe`, so a chat can run
in WSL, and the CLI can too. Its session files are then in the Linux home. Reading them from
Windows (`\\wsl$`) starts the distribution, and a read every 250 ms would keep it running,
so the files are not read there. Codex has hooks instead, in Claude Code's shape
(`~/.codex/hooks.json`, events `UserPromptSubmit`, `Stop`, `Interrupt`, `PermissionRequest`,
`PostToolUse`, `SessionEnd`, and `session_id`, `cwd` and `transcript_path` on stdin;
learn.chatgpt.com/docs/hooks, read 2026-09-28). Settings' WSL "Connect" now writes them
too, in each distribution where `~/.codex` exists (`CodexHooks`, the merge of
`ClaudeCodeHooks` with its own map). `Stop` is only a completed turn, and a stop by hand is
`Interrupt`, so both are a `turn-end`. Codex runs a hook only once someone trusts it with
`/hooks`, and again after it changes, and the connect says so. Written without a WSL to try
it in, and not yet run live.

**Tried live 2026-09-28** with the CI build of 3042c85 and the app in Swedish:

| Turn in Work mode | `task_started` | Music up | `task_complete` / `turn_aborted` | Music down |
|---|---|---|---|---|
| 1 | 13:46:22.71 | 13:46:27.28 (4.6 s, see below) | 13:48:02.32 | 13:48:03.76 |
| 2 | 13:48:19.37 | 13:48:19.52 | 13:50:18.08 | 13:50:19.33 |
| 3 | 13:50:39.08 | 13:50:39.22 | 13:52:12.03 | 13:52:13.33 |
| 4, stopped by hand | 13:52:36.83 | 13:52:37.01 | 13:52:47.30, `turn_aborted` | 13:52:48.60 |

Every end ducked 1.2 s after the file said it, which is the grace. The first send was heard
4.6 s late. The file had been written last an hour before, and Windows kept that date in
its folder while the app held it open, so the file was read only at the 5 s scans. Up to
32 followed files are now all read every 250 ms (`CodexWatcher.FewFiles`).

**The Chat mode writes nothing.** A turn in the app's Chat mode (plain ChatGPT, without
Codex) made no session file, and Viblyy heard nothing of it. Work mode is Codex, and only
Codex writes these files.

**The Chat mode, measured 2026-09-28** with the probe, three turns in Chat mode, the app in
Swedish. The probe now watches `%APPDATA%\Codex` and `%USERPROFILE%\.codex` too.

| Question | Answer |
|---|---|
| The stop button | **"Stoppa", as in Work mode.** It showed at the send, as "Skicka" went, in front. |
| Behind another window | **Mixed.** Turn 1 was sent in front and covered 2 s later; "Stoppa" went at 13:59:25.6 while covered, 2.4 s before the hand's mark. Turn 2 was covered throughout, and "Stoppa" stood until the window came forward at 14:00:16.4, then went 0.15 s later. Chromium stops drawing a window that is fully covered, and the tree stands still with it. |
| Minimised | **Falls**, as everywhere: "Stoppa" stood until the window came back. |
| A file at the end | **None.** The app rewrites `.codex-global-state.json` at focus changes and Chromium writes its cookies and Sentry files, none at an answer's end. |
| The CPU, hidden | **A usable shape.** Covered or minimised, the app ran at 2.2–9 % while the answer streamed (spikes of 12–19 % at the send and the minimise) and fell to 0.6–2.3 % after it, 17–18 s after the send in both hidden turns. In front it idles at 4.7–8.9 %, so the CPU says nothing there. |
| A notification | None was marked. |

**What was built.** `ChatGptWatcher` reads the window as `ClaudeDesktopWatcher` does: the
top-level `Chrome_WidgetWin_1` of `ChatGPT.exe`, and a button named "Stoppa" or "Skicka"
("Stop" and "Send" in English, measured the same day). It posts `chatgpt/chat` through
`StopButtonTurns`, which now takes the app's CPU shape (`MinimisedAnswer.Shape`: streaming
2.5–30 %, quiet at or under 2.4 % for 3 s after 5 s of streaming) and a `covered` flag. While
the window is not in front, the button still counts if it goes, and the CPU can end the
turn as when minimised. An end taken that way leaves the stale button standing, so it is
not read again until the window is in front, and the catch-up then is quiet. The CPU rule
rests on two turns on one machine.

A Work mode turn shows the same button. The tracker's `HookTwin` rule, written for the
Code tab and Claude Code's hooks, now covers this pair too: a `chatgpt` session-file send
within 5 s of the button's takes the turn, and the button's turn and its end are dropped.

**Tried live 2026-09-28** with the CI build of 79a7947, in Chat mode and one Work mode turn:

- **In front:** "Stoppa" showed at 14:14:19.0 and went at 14:14:26.0; the music went down 1.2 s later.
- **Covered:** the CPU ended the answer at 14:14:57.1 (5.99, 3.61, 2.16, … 17.71, 4.38, then
  1.46, 1.09, 1.09 %). The stale button went quietly when the window came forward at 14:15:02.
- **Work mode, covered:** the button showed at 14:16:09.9 and the session file's send came
  3.3 s later, so the tracker dropped the button's turn. The file's end ducked at 14:16:19.5,
  and the button's end added nothing.
- **Minimised: never ended.** With nothing reading its tree, the app streamed at 0.4–9.7 % in
  a ragged few seconds and then sat at 0.00 %, with a lone tick of 0.39 % now and then. The
  covered numbers came from the probe, which read the tree every 0.3 s even while minimised,
  and serving those reads cost the app a few percent. The rule wanted five seconds over 2.5 %
  and never saw a stream. A send made just before a minimise was caught ("sent, then
  minimised before the stop button showed") and brought the music up.

So minimised has a shape of its own (`ChatGptWatcher.MinimisedCpu`): a stream is two seconds
above 0.5 %, and three seconds at 0.4 % or less end it. Replayed on the two minimised
answers, it ends them 3 s after the last streaming second (`MinimisedAnswerTests`).

**Minimised, live with 740df91** (2026-09-28), two Chat mode answers sent and minimised at once:

| Sent | CPU while minimised | Ended | Music down |
|---|---|---|---|
| 14:24:21.1 | 12.4, 7.0, 1.6, 4.3, 3.1, 5.1, 14.4, then 0.39, 0.00, 0.00 | 14:24:32.7 | 14:24:33.9 |
| 14:24:44.7 | 1.9, 2.3, 2.3, 4.7, 3.9, 4.3, then 0.00, 0.00, 2.34, 0.00, 0.78, 0.39, 1.56, 0.00, 0.00, 0.00 | 14:25:02.4 | 14:25:03.6 |

Both ended. In the second, stray ticks after the stream held the end back by up to 9 s
past the first quiet seconds; when the answer really ended there is not known.

**In English** (the app switched to English, 2026-09-28): "Stop" and "Send", as guessed, in
Chat mode and in Work mode alike; the watcher saw them. The run found a bug of its own: the
window was clicked forward at 14:29:24.2 and a send followed at 25.2, and the catch-up
after coming forward took the new button for the old one. The send was not heard, and
the music, down from the answer before, stayed down. Coming forward now keeps a button
that shows quiet only when the CPU had ended the turn and left the old one standing.

**Not yet known.**
- Whether `CODEX_HOME` moves the folder for the app as it does for the CLI. The app's
  `codex.exe` reads the variable (the name is in it 76 times), and Viblyy reads the same one.

### The sensor ran everywhere, and its signals counted everywhere

Fixed 2026-08-14, after a report that the music ducked by itself: you started a track, typed
in a scratch tab, and the music sank without any AI turn being involved.

`ai-sensor.js` is registered on **every origin Viblyy has host permission to** — see `syncNow()`,
which takes the whole of `permissions.getAll()`. That is right, because `media-tap` and the
bridge have to be where the music plays. But the sensor came along to the music sites in the
manifest and to every origin the user allowed themselves, and there it was supposed to be
passive by its own comment: *"If it doesn't arrive, the site is not a known AI service, and the
sensor stays passive — the listeners remain but match nothing."*

The comment was false, on three levels:

**The Enter branch falls back to "any editable field"** when the registry's selector misses.
The fallback exists because a site can change its markup, and it is right for that purpose —
but it was not conditioned on there being a provider at all. Every `<textarea>` and every
`contentEditable` on every allowed origin therefore counted as a composer field.

**The click branch matches `stop|stoppa|avbryt|cancel`** in a button's `aria-label`,
`data-testid` or `title`. Such buttons are in every other dialog on any site whatsoever.

**Nor did the service worker check.** Of the four sensor messages, `vibly/ai-generating` and
`vibly/ai-idle` looked the provider up and returned early
(`if (p?.completion !== 'dom') return`), while `vibly/ai-sent` looked the provider up and used
the answer only to read `confirmWithinMs` — `p?.send?.confirmWithinMs ?? 10000` went on even
when `p` was `null`. `vibly/ai-stopped` looked up no provider at all.

Two audible consequences, both reproduced against the real code:

| action in a tab without a provider | what Viblyy did |
|---|---|
| Enter in a text field | `dom-send` → the music back, and ~10 s later `dom-send-rollback` → **ducking** |
| a click on a button labelled "Cancel" | `abort-dom` → **ducking immediately, with no grace period** |

The first is the one that explains the report. The undo in `noteUserSent` announces the send
immediately and ducks when no completion request has arrived within `confirmWithinMs`, and a
duck ten seconds after a keystroke does not read as a consequence of the keystroke — it reads
as the music sinking by itself. That it also ran `state.activeAiTabId = tabId` means a scratch
tab additionally took over control under rule 5, from a real AI tab that might have had a turn
running.

The guard now sits at both ends, and that is deliberate and not duplicated work. The sensor
keeps track of `providerId` and does nothing without one; the worker drops both messages when
`providerForTabUrl` gives `null`. Content scripts are not re-injected by Chrome on an update —
see the trap below — so an old content script lives on in open tabs until they are reloaded,
and then it is the worker's guard that carries.

**The fallback remains, but only in its purpose.** It assumes the selector is outdated, and
that is answerable: if `config.input` is found on the page it is not. Enter in another box on
an AI site — renaming a chat, a search field, a notes field — is therefore no longer a send,
while a site that has actually changed its markup is still caught by the blunt test. It is the
same scratch tab in its narrower form, and it remained after the origin guard was in place.

`tools/verify-sensor-scope.mjs` runs both halves of this — the sensor in a vm context with a
stubbed DOM, the worker against a stubbed `chrome.*` — and keeps apart the two cases that must
remain different: a missed selector should fall back, another field should not.

### Rule 5 applied in one direction only

Fixed 2026-08-14, after a report that the flow held together with one AI tab open and fell
apart with two: *"when the other one wrote something, the whole flow was ruined"*.

Rule 5 says that only the most recently used AI tab controls the music. It was built on the
ducking side — `onRequestEnd` and `noteDomIdle` compared against `activeAiTabId` and returned
early — but **not on the resuming side**. `onRequestStart` and `noteDomGenerating` set
`activeAiTabId` conditionally and then fired `onGenerating` whoever was in control.

The consequence is worse than a missed duck, because the asymmetry leaves the state wrong:

```
you are reading in tab A, the music is ducked
tab B starts writing      → onGenerating passes     → THE MUSIC COMES BACK
tab B finishes            → onIdle is stopped by rule 5 → no ducking
```

The music therefore stays up until *your* tab completes a whole turn. A signal that only works
in one direction is not half as good as one that works in both — it is worse than none,
because it leaves the system in a state it cannot get out of by itself.

The rule now sits in `mayAct()` and applies to every route to the music: both edges of the
network, both edges of the stop button, the abort, and the undo in `noteUserSent`. The
bookkeeping remains independent of the rule — the turn is running in that tab whoever is
watching, and if we drop it the tab stays marked as generating forever. It is only the music
that is reserved for the controlling tab.

**The cold start is a trap of its own.** With a guard on `activeAiTabId`, Viblyy goes mute when
the field is null, and neither `onActivated` nor `onFocusChanged` fires for a state that hasn't
changed — if you are already sitting in an AI tab when the browser starts, Viblyy doesn't know
it. The tempting solution is to let the first signal take control. It looks like it works and
does the wrong thing exactly when it matters: the first signal comes just as readily from the
background tab writing to itself. `adoptFocusedAiTab()` therefore looks up the focused tab
rather than guessing, and nobody taking over is a valid outcome — better a missing duck than
one coming from a tab the user isn't looking at.

### A locked tab — when rule 5 isn't enough

Rule 5 follows focus, and that is the right default but wrong as soon as you work in two
services at once: clicking over to the other tab to read moves control there. Since
2026-08-14 it is therefore possible to **lock** control to a tab in the popup.

`pinnedAiTabId` beats `activeAiTabId` in `controllingTab()`, and the lock holds against
everything that otherwise moves control: focus changes, requests in other tabs, stop buttons,
and sends. Sends especially — `noteUserSent` sets `activeAiTabId` without requiring the tab to
be `active`, because a send is the strongest expression of intent there is, and without an
explicit guard an Enter in the other tab would have gone around the choice.

The picker is shown as soon as an AI tab is open. The threshold was two at first, on the
grounds that the choice is already made with a single tab — the same reason that keeps the
five AI services collapsed into one chip in the status box. That reasoning was wrong about
this particular control, and it showed immediately: a control that only exists sometimes
cannot be found when you need it, and someone who looks for it and doesn't see it cannot tell
"hidden on purpose" from "broken". The difference from the status box's chips is that they
*describe* a state, while this is something you should be able to go to. `status()` also
returns the same list, so `viblyStatus()` in the worker's console answers which tabs Viblyy
actually sees.

Two things that are not arbitrary:

**The lock lives in `storage.session`.** A tab id means nothing after a browser restart — it
then points at someone else's tab, or at none — and a lock that outlives its own object is
exactly the kind of silent failure that is hardest to understand.

**Closing the locked tab releases the lock.** `forgetTab` does it, and without that line
`controllingTab()` answers with an id that can never match: Viblyy never touches the music
again, silently, with nothing in the interface to explain why.

**So does the locked tab leaving the AI service**, since 2026-10-07. A tab that stays open
and goes somewhere else kept the lock: a page load is the one url change the worker does
not act on, so nothing forgot the tab, every send in the AI tab that was left was "locked —
the music is left alone", and the popup named that tab as the one being followed. The lock
is now asked about where it is about to decide something — a send, a turn starting, the
popup's list (`releaseStaleLock` in ai-detector.js) — and released when its tab is no
longer an AI tab or cannot be read. `tools/verify-lock-leaves-with-the-tab.mjs` holds it,
with the control that a tab still on the service keeps its lock.

`tools/verify-tab-control.mjs` runs the real worker with two AI tabs and a music tab, and
keeps the four cases apart: a background tab touches nothing, the one you sit in gives
`restore` + `duck`, the lock beats both focus and sends, and a closed locked tab leaves
control usable.

### Two traps when measuring this

The service worker console is the right instrument. Counting `vibly:cmd` in the music tab
looks more exact but measures the wrong thing, for two reasons that each cost an afternoon:

**A reloaded extension leaves open tabs orphaned.** Content scripts are not re-injected by
Chrome. The sensor keeps detecting and logging correctly while every `sendMessage` dies with
`Extension context invalidated` — visible only in the page console, where nobody is looking.
The tabs have to be reloaded after every reload of the extension. That applies to users at
every update, not only to us while testing.

**Spotify Web is not necessarily the audio source.** If the tab controls playback on another
device via Connect, it is enumerated in the UI without being `audible`, and then Viblyy logs `no
tab is playing audio — the command went to the desktop app`. That is the right behaviour. The
tap's registry in that situation contains only a detached element with `readyState: 0`.

**Status 2026-07-31: tier 2 is proven all the way.** The chain closes, in both directions and
in the same turn: the page console showed `stop button gone — done`, the service worker
`claude-code → ducking (signal: dom-stopbutton)`, and the app `ducked 1 source(s) to 15 %` —
a process outside the browser, driven by a signal `chrome.webRequest` could never have seen.
The button appearing brings the music back, the button disappearing ducks it.

The suspicion that the stop button messages weren't being recorded was wrong. The bookkeeping
works; the sensor was deaf — see the traps below.

The duck arrived ~15 s late at first, and that was never in the signal path.
`DuckPlayingAsync` ran `ListWithPeakAsync` before touching the volume, and the cost lies in
the COM enumeration: ~2.4 s per pass on a machine with six output devices, 14.7 s for the six
passes the measurement makes (measured 2026-07-31, against ~15 s of perceived delay). The
300 ms peak window is negligible, and a cache for the process names gave nothing — 14.6
against 14.7 s — which rules out `Process.GetProcessById`.

Fixed the same day: a watchdog keeps the list warm in the background, and the duck uses what
is already known instead of measuring at the moment it needs to act. Verified 2026-07-31 —
the music starts falling when the stop button disappears.

**The cost is per session — measured 2026-08-13.** The process start was isolated first:
`pair` only reads a file and takes 0.10 s, so the self-contained exe's startup is not the
cost. `smtc` 0.58 s, `list` 2.10 s.

Then `list` was measured in two different machine states, which is what gives the model. With
**one** output device throughout:

| audio sessions | before | after |
|---|---|---|
| 2 (nothing playing) | 1338 ms | 598 ms |
| 4 (music running)   | 2133 ms | 757 ms |

A single extra session cost ~400 ms in the old code, spread over six passes. Subtracting the
start and the 250 ms the measurement sleeps, the equation works out at **~66 ms per session
and pass**, plus a fixed cost of around 33 ms per device. So it is the per-session readings
that dominate — not the devices, as the first guess said. That the machine on 31 July had six
output devices still explains its 2.4 s: every device carries its own session list, so more
devices means more sessions to walk.

The figures are not comparable over time, only within the same state — the number of sessions
changes with whatever happens to be open. The rows above are therefore paired runs minutes
apart, not numbers taken from different occasions.

**Fixed the same day.** `ListWithPeakAsync` redid the whole pass once per sample even though
only the meter value changes. Now one pass is made, and `MasterPeakValue` is re-read on the
sessions the pass already holds. A re-read costs ~5–8 ms against ~66 ms to enumerate the
session afresh, i.e. a tenth — that is the whole gain, and it grows with the number of
sessions.

Two things come with it, both deliberate. The session object is kept rather than the meter:
NAudio's `AudioSessionControl` cleans up its interfaces in its finalizer, and a meter whose
session was collected mid-window would have spoken as occasional zeros in the peak — that is,
"nothing is playing" about something that is. And everything except the peak now comes from
the start of the pass rather than its end. That is harmless for the three that read the list:
the watchdog re-runs every second, `Warmed` is already a second old, and `DuckAsync` reads the
volume fresh with `GetVolume` at the very moment it ducks. The list chooses who, never which
value.

**Tested on hardware 2026-08-13**, both binaries against each other in the same machine state:
2133 → 757 ms with four sessions, 1338 → 598 ms with two. Peak detection was checked in the
same run and lives — Spotify is reported `Playing: yes` with a peak of 0.84 against the old
one's 0.78, which was what had to be proven: a peak window that always gave zero would have
meant Viblyy believing nothing is playing.

### Two traps that each cost a debugging round

**The sensor's provider is frozen at injection** — a latent gap, not what we were chasing.
The content script asks for its configuration once, at page load, and only attaches the stop
button watcher if the answer says `completion: "dom"`. The background, on the other hand,
looks the provider up per message from `sender.tab.url` and is always current. If they drift
apart, nothing catches the switch: there are no `popstate` or `pushState` listeners, and
`webNavigation` is absent from the manifest.

Today we are saved by claude.ai having no client-side navigation at all that we can reach.
Measured 2026-07-31 via `tabs.onUpdated`: every URL change carries `status: "loading"`,
including switching session inside Code — the page reloads, and the injection sets the
identity. There is also no internal link between `/chat` and `/code`; you switch through the
address bar or a new tab.

The gap therefore stands open without being walkable. It was first assumed to be the cause of
a failed measurement; that was wrong, it was the deaf sensor below. The service worker now
sends out new configuration on `tabs.onUpdated` regardless, so the identity follows the tab
the day the routing moves to the client side.

**The extension reloaded after the page gives a deaf sensor.** Every `post()` throws
`Extension context invalidated` while the sensor keeps logging the right things in the page
console. The order is the only difference: reload the extension first, the page last.

**The entrance to a service is not the same path as its sessions.** `*://claude.ai/code/*`
does not match `https://claude.ai/code` — and that is where you land before choosing a
session. The tab then fell through to `claude`, which matches the whole domain, and took that
provider's whole behaviour with it: `confirmWithinMs: 10000`, i.e. an undo that ducked ten
seconds into the answer, and `completion: "network"`, which makes the background discard the
sensor's stop button messages. The result looked like two different faults — the music ducked
mid-way through the first answer and not at all in the second — but was one.

Measured 2026-08-01, and invisible the day before because the measurement was made with the
session already open. A match pattern that only covers the place you happened to be standing
when you tested is not verified, it is lucky.

The symptom to recognise: the sensor logs `active on /code` with `composer:
div[data-testid="chat-input"]` — the `claude` entry's selector — and the line about the stop
button being the completion signal is absent.

### A tab that has never been visible cannot start the music

Chrome will not load media in a tab that has never been shown, and it fails silently in
exactly the way that costs an afternoon. Measured 2026-08-27 while driving Chrome over CDP: a
YouTube live stream, an ordinary YouTube video and a `data:` URI handed to `new Audio()` all
behaved identically — `paused: false`, so the player believed it was playing, but
`readyState: 0`, `networkState: 2` and `currentTime` frozen at zero. Three unrelated sources
rule out the page's own player as the cause. One machine and one Chrome means the mechanism
is inferred; only the observation is measured.

**From Viblyy's side this looks like a dead extension.** No tab is `audible`,
`findAudibleTabs` comes back empty, no command is ever sent, and nothing anywhere reports an
error. Meanwhile the sensor goes on logging `sent: enter` correctly, which is what makes the
wrong conclusion so easy to reach: the AI side is visibly alive, so the fault looks like it
has to be in the music side or in the duck decision. It is in neither.

**WebAudio is the way past it.** It does not go through the media loader: an `AudioContext`
with an oscillator, started in a hidden tab, comes up `state: "running"` with `currentTime`
advancing, and the tab becomes `audible`. Viblyy then finds it, injects the agent and sends
commands to it like any other music tab.

What that buys is Viblyy's *decision*, not its effect. There is no media element behind a
WebAudio tone, so `duck` reaches the tap and finds nothing playing. The ramp itself still
needs a visible tab, or `tools/verify-*.mjs`. That is enough to measure provider work —
selectors, patterns, the grace period — and it is not enough to conclude anything about the
tap.

### Nothing in the browser says which build is running

Reloading the extension is a manual step on `chrome://extensions`, and afterwards nothing
observable separates "done" from "not done". Content scripts are re-registered either way,
and `window.__viblyMediaTap` is `true` either way. A stale build answers every question you
put to it — convincingly, and about the wrong code.

What settled it 2026-08-27 was the page console, which reports the source line of every
sensor log. `[Vibly/sensor] active on …` was read as `ai-sensor.js:262`; the same statement sits
at 263 on the branch under test and at 248 on `main`, so the build was the branch's.

The off-by-one in that reading is worth naming, because it was first written down here as
Chrome's behaviour. It is not. Read through an automation bridge the line came back one below
the file's own numbering; the same statement in DevTools on the same machine, minutes later,
reported `ai-sensor.js:71` for `sent:` — exactly where the file has it. The reading tool
shifted it, not the browser. Which is the argument for the gap and against the absolute
number: fifteen lines between two builds survives a tool that miscounts by one.

That is a trick, not a method. It works only while the two builds happen to differ in line
numbers near a statement that logs, and it says nothing when they do not. **A build stamp in
the sensor's opening line would answer the question directly and costs one string.** Until
that exists: reload the extension first and the page second, and read the line number as the
receipt.

### The asymmetry — why "send" and "done" use different layers

`onBeforeRequest` is the wrong signal for *resuming*. The measurement shows that the time
from Enter to the completion request going out varies between 71 ms and 4081 ms. If we
waited for the request, you would sit with ducked music for four seconds after pressing
Enter.

```
Resume:  DOM send (Enter/click)      → immediately
         request start within 10 s   → confirmation, otherwise roll back
Duck:    the network's stream end    → ground truth, no hurry
```

Under tier 2 the resume arrives twice per turn: once from Enter and once from the stop button
appearing, measured ~260 ms later. The 250 ms debounce misses them with room to spare.
Harmless — the second command finds nothing to take back — but it is two commands over
loopback where one suffices, and in the log it looks like a fault that isn't there.

### Why the silence heuristic is dangerous

Extended thinking gives several seconds of network silence *in the middle of* a running
answer (measured: 2 chunks over 6881 ms). A threshold below one second ducks the music mid
reasoning. The heuristic is therefore fallback-only, never a watchdog.

### Two ends of a turn — `duckAt`

Added 2026-08-28, after an external tester asked for the opposite behaviour. Both are
valid and they answer different situations, so it is a setting rather than a change:

| `duckAt` | restore | duck | who it is for |
|---|---|---|---|
| `on-response-end` (default) | at the send | when the answer is finished | you walked away; the drop is the notification that it is ready |
| `on-response-start` | delayed after the send | as the answer begins arriving | you are reading as it is written, and the music is in the way for exactly that stretch |

**The delay is the whole difficulty, not the trigger.** Moving the duck is one branch.
But under `on-response-start` the restore and the duck are the send and the first byte of
the reply, which the measurements put a fraction of a second apart — cowork's stop button
at 268 and 380 ms, claude's first network signal at 71–4081 ms from Enter. Restoring at
the send would raise the volume and drop it again inside half a second, which is the
flicker rule 3 exists to prevent.

So under `on-response-start` the restore is scheduled `RESTORE_DELAY_MS` (2000 ms) ahead
and a response arriving first cancels it outright. Under `on-response-end` there is no
delay at all — the restore is immediate, exactly as before.

**And no delay where the answer has its own signal.** The wait guards against a duck that
follows the send by a fraction of a second. A provider with a measured `dom.answerText`
does not produce one: its answer is a separate event, 50.5 seconds after the send in the
cowork measurement. Keeping the wait there bought nothing and cost the whole point of
pressing Enter — 2000 ms of delay on top of an 800 ms fade is 2.8 seconds to full volume,
against 800 ms in the other mode, and that gap was audible enough to be reported. The
restore is immediate for those providers.

What that does not cover is a provider with an answer signal that answers a trivial
question at once; the music would rise and fall a second or two apart. That is a human
interval rather than a glitch, and it is unmeasured. If it grates, the number belongs in
the registry per provider — measured, not guessed.

**Cancelling is a sequence number in storage, not `clearTimeout`.** The worker sleeps
between events and a timer id in a module variable does not survive that; the callback
would return to a worker that had forgotten it was cancelled. Every scheduled restore
carries a number, the callback checks the number is still its own, and cancelling is a
bump — the same pattern the detector uses for pending sends.

**The trigger is two signals, not one.** `chrome.webRequest.onResponseStarted` on the
patterns already in use covers the four providers with a network signal. It never fires
for claude-code, cowork or copilot, whose transports webRequest cannot see, so a DOM
signal stands in for it there — but *which* DOM signal is the part that was got wrong.

### The stop button is the turn, not the answer

Fixed 2026-08-28, one day after it shipped. The first version used the stop button
appearing as "the answer is arriving". On a chat surface that holds. On an agentic one it
does not, and the gap is not marginal:

| cowork, one measured turn | |
|---|---|
| send | 0 ms |
| stop button appears | **273 ms** |
| first character of the actual answer | **50820 ms** |
| answer finished, button gone | 64893 ms |

So `on-response-start` put the music down half a second after the send and held it there
through fifty seconds of tool work. And because a response signal also cancels the pending
restore, a message sent while the tools ran did not bring the music back either — one
fault presenting as two.

**The handle is where the answer is written.** All six growing elements belonging to the
answer sat under `.standard-markdown`; not one working-phase element did — those are
`[data-testid="session-status-line"]`, `[data-testid="tool-row-caret"]`,
`.timeline-status-layer` and `p.pl-1.text-muted`. The registry therefore carries
`dom.answerText` per provider, the sensor watches for growth inside it, and
`noteDomWriting` is the response signal for anything that has one. The stop button keeps
its old meaning for providers that do not — right where the turn is the answer (copilot),
still wrong where it is not (claude-code, unmeasured).

**Not the hashed siblings.** `_blocks_fp3b6_47` and `_animating_fp3b6_10` are CSS module
hashes that change on any rebuild. Picking one would repeat exactly the mistake that
removed the only working stop button selector on 2026-08-26.

**Per provider, and claude-code is why.** Measured 2026-08-28, one agentic turn: the stop
button at 271 ms and the answer at 22543 ms — the same shape as cowork, and nothing else
in common. There is no `.standard-markdown` on Code at all; the answer grows under
`.prose > .contents`. The two surfaces already differed on the stop button (`aria-label`
"Stop" against "Stop response") and the composer, so carrying one over to the other would
have failed.

### A turn is not prose-then-done

Found in use on 2026-08-28, the day the answer signal shipped. Code writes a sentence —
"I'll go deeper this time" — then runs eleven commands, and only then writes the real
answer. Announcing the answer once per turn put the music down at that opening sentence
and left it there through every command.

So the signal is two, not one. `dom.answerText` takes the music down, `dom.workingText`
brings it back, and a turn may alternate between them as often as it likes. The restore
is the existing cancellable schedule rather than an immediate one — here the delay earns
its keep in the opposite direction from the send: a tool block that flickers inside a
stretch of prose is overtaken by the next answer signal before the volume moves.

That was still not enough. The requirement, as stated after trying it: while the model
works and narrates what it is doing, the volume stays up — it may only come down for the
real answer. A dip during the opening sentence is not a smaller version of the right
behaviour, it is the wrong behaviour for two seconds.

**And nothing structural separates narration from the answer.** Both are prose in
`.prose > .contents`. What separates them is length: the reported opening sentence ran to
about 120 characters, the captured answer to 2760 across its containers. A factor of 23.

So `dom.answerMinChars` is how many characters must accumulate in the answer container
before it counts as the answer, reset whenever the tools speak. 400 on Code, with 3.3× of
headroom above the narration and 6.9× below the answer. It is a threshold, and
`docs/architecture.md` warns about those — the warning is against thresholds that are
guessed, and both numbers behind this one are in the registry entry for the next person
to judge.

The cost has moved rather than gone: the duck now arrives about 3.5 seconds into the
answer instead of at its first character, and an answer shorter than 400 characters never
ducks at all. A one-line answer is also one nobody needs quiet to read.

`workingText` is optional and absent on cowork, deliberately. Cowork behaves correctly as
it is, and its obvious candidate is worse than nothing: `[data-testid="session-status-line"]`
also grows after the answer is finished, which would raise the volume exactly while it is
being read.

And not `.contents` alone, which is the trap in that measurement: a second element with
that class grows at 7544 ms, in the working phase, fifteen seconds before the answer. The
two are told apart only by their parent — the answer's sits directly under `.prose`. A
selector of `.contents` would duck while the tools were still running, which is the fault
the field exists to fix. `verify-stop-selectors.mjs` holds both fixtures and rejects it.

**Two shapes, not one.** A streaming answer grows inside a container already on the page,
so the mutation's target sits inside it. An answer short enough to arrive complete is
built detached and attached in one go, and then the target is the container's *parent* —
`closest` walks away from it and nothing matches. The first version asked only the first
question, so a trivial turn in Cowork produced the send, the stop button appearing and
going, and no answer signal at all: short answers never quieted the music, and it looked
like the selector was wrong rather than the walk. `tools/probe-answer-shapes.html` drives
both shapes against the real sensor and is what says the fix holds.

**Growth, never content.** The sensor asks which element a mutation landed in and nothing
about what it said; no text reaches the worker or the report. The promise on the settings
page was rewritten the same day to say so, because the old wording described a Viblyy that
no longer existed.

The instrument is `tools/inspect-ai-provider.js`, which records where the page grew, when,
and by how much. It was itself measured against a synthetic turn with a known answer
before being trusted: `textContent +=` replaces the text node rather than extending it, so
counting only what arrived reported 9840 characters for 480 written.

**Fired once per turn.** A turn is several requests on most providers — tool calls,
artifacts — and each starts a response. Ducking on each is inaudible after the first, but
it would count one answer as six in the per-mode statistics.

**What decides the default later is the count, not taste.** Ducks are tallied per mode in
the stats and printed in the support report as `By mode`. The totals are cumulative and
survive a mode change on purpose: someone who tried the other one for a day and went back
is exactly the signal worth having.

`tools/verify-duck-timing.mjs` measures the interval rather than the end state, because
the end state is correct under both designs — the music is down either way, and only a
reading taken across the window tells a cancelled restore from one that never existed.

### A stop is not the end of an answer

Reported 2026-08-28 from a real session on Claude Code: under `on-response-start`
everything behaved except pressing the stop button, which left the music up.

It is the shape of the mode that makes that a hole rather than a detail. The volume comes
up when a turn starts and stays up through the working phase — minutes of it on an agentic
surface — and exactly one event ever takes it down again: the answer arriving. Stop the
turn before that and no answer arrives, so nothing lowers the music, and nothing will until
some LATER turn answers. The ordinary end of a turn is deliberately not a duck here, which
is right for an answer that finished and wrong for one that was cut off.

| what the stop button means | |
|---|---|
| `on-response-end` | duck immediately, no grace period — since long before `duckAt` existed |
| `on-response-start`, before | nothing at all, and nothing else was coming either |
| `on-response-start`, now | duck, exactly as an answer arriving does |

So `onIdle` reads the signal rather than the mode alone for a second reason. `abort-*`
arrives there because the turn is over, but it is not the end of an answer — it is the end
of the WAIT for one, and after a stop you are reading the same screen the quiet exists for.
Where the answer had already begun the music is down and the duck is a no-op: the tap skips
an element it has already ducked.

**The cancel is not optional.** The tools resuming arms a restore `RESTORE_DELAY_MS` out,
and a stop pressed during tool work lands inside that window nearly every time — that is
when the button is there to press. Without bumping the sequence number first the music went
down on the stop and came back up a second later, waiting for an answer that was cancelled.
The second case in `verify-duck-timing.mjs` asserts the tail of that sequence and fails on
`restore → duck → duck → restore` if the bump is removed.

The stop reaches Viblyy as a click on the button, not as the button disappearing 208 ms
later: `noteAborted` empties the pending set, so the `dom-stopbutton` idle that follows
finds no turn to end and says nothing. One duck, from the faster of the two signals.

## Transport — removed, and what it would cost to bring back

There was one, built in step 4 and deleted on 2026-09-03 with the rest of the seam: a
WebSocket on `ws://127.0.0.1:<port>`, a token generated at first start, and an `Origin`
check pinning the client to our extension ID.

The reasoning is worth keeping because a standalone Viblyy Desktop will need *some* trigger,
and this is the shape the last one had. Not native messaging: there the browser owns the
process's lifetime, which is wrong for a tray app meant to live on when Chrome closes. A
WebSocket lets several browsers connect at once, and makes a Firefox or Edge client possible
without changing the app.

**The security bar is the reason it could not be kept half-way.** Any web page can open a
WebSocket to `127.0.0.1`, so without protection the app is a remote control for anyone's
audio. Three things were required together — a token in the handshake, an `Origin` of
`chrome-extension://<our ID>`, and a listener bound to loopback and never `0.0.0.0` — and
the first two only mean anything when there is a known client to check against. With none,
the server was deleted rather than left open.

## State and rule 1 — manual control

State per music source:

```
{ lastActor: 'user' | 'extension', duckedByExtension: bool, volumeBeforeDuck: number }
```

A volume event can come from three places, not two:

1. **ourselves** — ignored via an echo window of ~500 ms *combined with* a comparison against
   the value we set
2. **the player restoring its own state** — we take it back, and only give up when it becomes
   a war; see below for what counts as a war
3. **the user** — always wins, and since 2026-08-14 the hand mid-duck moves the baseline
   instead of ending the duck; see
   [The hand moves the baseline](#the-hand-moves-the-baseline-not-the-duck)

Neither the time window nor the value comparison suffices alone. An event within the window
that does *not* match our value is a genuine user action that happened to occur shortly after
our command, and it must not be swallowed.

### The duck level is a proportion, not a floor

`duckVolume` is a factor on the volume that is playing: 0.15 means "turn down to 15 % of the
current volume". Until 2026-08-12 it was an absolute floor, with `to = Math.min(volume, from)`
to keep the promise of never ducking upwards.

That shape assumes `element.volume` is the volume the user perceives. It is not, for players
that put a perceptual curve between their own slider and the element. Measured on
open.spotify.com 2026-08-12: the slider around 40 % gives `element.volume` 0.086 — already
below the floor of 0.15. `Math.min` then chose 0.086, the element was set to the value it
already had, `affected` was incremented and `duckedByUs` was set. Viblyy reported a successful
duck that never happened.

The silent no-op is the fault's worst property. No diagnostic entry was written, no branch in
the attribution was reached, and the status view showed `duckedByUs: true` — the only
anomaly was that `volume` was *below* the configured level, which is impossible for a ramp
going down towards a floor. That is also what makes the fault readable in hindsight: a ducked
element whose volume is below `duckVolume` can only have been ducked to its own starting
value.

As a factor the shape carries its own protection. The factor is never above 1, so `Math.min`
is no longer needed to never raise, and the level becomes independent of where the player's
own slider happens to sit.

**The layers have agreed since 2026-08-14.** The app's `DuckAsync` read the number as an
absolute floor for two days after the web layer changed shape, and therefore carried the same
silent no-op against a turned-down desktop player: if Spotify sits at 10 % and the floor is
15 % it returned without action, and the duck that never happened was reported as successful.
The quieter the music already was, the more certainly the duck failed to occur.

Two follow-on changes belonged to the shape and not to the fault. `ReassertAsync` compared
against a shared `targetVolume` in two places — the level to defend and the level to write
back — which only works when every source goes to the same number; with a proportion, two
players at different volumes have different targets, and the check would have defended the
wrong level for all but one. It now reads `_duckTarget` per process, and the parameter is
gone from the signature because a shared level no longer exists to send. And `DuckAsync` now
returns early for a source we already ducked: with a floor a second duck was harmless — the
same number, the same level — but a proportion is computed on what is playing, so it would
have been multiplied by itself and shrunk the music one more step with every message. The web
layer has had that guard all along in `if (s.duckedByUs) continue`.

### `resumeMode: "always"` pushed the music to maximum

Fixed 2026-08-14. `restore()` in the tap read `const target = s.volumeBeforeDuck ?? 1`.

`volumeBeforeDuck` is null for everything Viblyy didn't duck — a track that started after the
duck, or an element where the user took over the slider. In `respect-manual` it made no
difference, because `if (!s.duckedByUs) continue` came first. In `always` there was no such
guard, and `?? 1` then meant **full volume on every sent message**, on music the user might
have had at 30 %.

That this is wrong shows most clearly against the promise in
[The duck level is a proportion](#the-duck-level-is-a-proportion-not-a-floor): Viblyy never
raises music above the level it lowered it from. A value we never measured cannot, by
definition, fulfil that promise, so `?? 1` was not a cautious guess but a way around the rule.

The setting is also about **pausing**, not about volume. The popup's help text says "whoever
paused last", and `resumeAll` is where the modes actually differ. The rise to 1.0 was never
designed behaviour, only what `?? 1` happened to do when the memory was empty.

Without a measured starting value the element is now skipped, in both modes.

**The consequence is that the modes coincide in duck mode**, and that is worth writing out,
because at first it looked as if there were an exception. Giving up (`ducking-unsupported`)
unsets `duckedByUs` but keeps `volumeBeforeDuck`, so `always` ought to be able to take back a
player that won the volume fight. Measured: no. When the tap gives up, the volume already sits
at `volumeBeforeDuck` — it was the player's rewrites of exactly that value that felled it —
and if the player touches the volume after that, the event falls to the user branch, which
clears the memory. The difference between the modes therefore lives only in `resumeAll`.

`tools/verify-restore-target.mjs` runs the real tap in a vm context against a fake
`HTMLMediaElement` and **measures the volume after the ramp**. Against the old code:
0.30 → 1.00.

### The appearance is choosable, and that requires three modes — not two

**Superseded 2026-09-26: two modes, dark by default.** The extension took Viblyy Desktop's
design that day — the popup is the app's flyout, the settings page the app's Settings, and
both are drawn with the app's components and surfaces (`--page`, `--card`, `--card-hover`,
`.setting`, `.seg`, the switch with "On"/"Off" beside it, the app's slider). With it came
Elliot's decision for both products: **Light or Dark, and Dark for everyone at first**. The
system is no longer asked. Both pages carry `data-theme="dark"` in their markup, so the first
frame is dark before storage has answered; `theme-init.js` switches to light only when Light
was chosen, and a stored `'system'` from before reads as Dark. There is one dark palette, so
the two copies below and their comparison are gone — `verify-theme-modes.mjs` now holds that
no media query comes back and that the dark block only overrides tokens the base defines, and
`verify-theme-default.mjs` holds the default. The rest of this section is the history of the
three-mode design that preceded it.

**The app's window of 2026-10-09, since 2026-10-10** (Elliot's choice, worked out in a
preview before any of it was built; `desktop.md`, "Across the window, never down it").

- **The popup is one card that moves with the music, and three rows.** The card holds the
  state in large type, a sentence under it, what is playing with its level as the one large
  number, and the curve of the last fifteen minutes. It takes the state's colour in one
  0.8 s fade (`--state` in `popup.html`, a registered colour property): green while the
  music is up, the brand's ink while Viblyy holds it down. The state reads "Music down",
  "Music paused" and "Music playing", the app's words, where it said "Turned down to 15 %"
  and "Music is playing": the number is the card's largest thing now, and said once.
- **It still names no service.** The first preview drew "Spotify" and "Claude answered" in
  the card, and was approved as a look. Built that way it would have reversed the rule of
  2026-09-16 that `verify-status-names.mjs` holds, which the preview was drawn without and
  never put as a question. So the rule stands until it is asked about by name: the box
  beside "Music" is the one the app draws for a player with no cover — the brand's colours,
  the music's glyph, and bars that move while something is heard — and the sub-lines are
  the ones from before.
- **Room, not compact.** The first drawing of the card at the compact measures of
  2026-09-26 (320 px, 12 px inside, 13 px text) read as too much on too small a surface.
  The popup is the flyout's size again, 360 px with 16 px inside and 14 px text, and says
  less: no line under a setting's name, no icon before it, no frame per row, no keys in the
  foot. The tallest state measured 538 px on 2026-10-10 (music down, two AI tabs, the
  invitation to link showing), under Chrome's 600.
- **The settings page is laid out across.** Three pages named down the left, each with a
  line that says how it stands, and tiles to their right, under the app's names: **Music**
  (was Behaviour), **Connections** (was Viblyy Desktop and Where Viblyy listens) and
  **General** (was Appearance and About). Music has the app's picture over its tiles: one
  answer, from the send to the next send, and the music's level through it, drawn from the
  choices under it (`paintHow` in `options.js`). The services are two open tiles of pills
  where they were a closed drawer. Under 760 px the names lie in a row over the page.
- **"What to do" and "Turn down to" are on the settings page too.** They were the popup's
  alone. The picture draws them, and the popup's rows no longer explain themselves, so the
  sentences that did moved here. One key each, written from either place; the slider is
  heard only in the popup, which has the preview and its release.

Seen as the real pages with a stubbed `chrome`, in a browser, in every state the popup has
and each page of Settings, light and dark. Not seen in Chrome as a loaded extension when
this was written.

Added 2026-08-22. Following `prefers-color-scheme` was not enough: anyone wanting a dark
popup on a light system had no route there. The setting `theme` is
`'system' | 'light' | 'dark'` and lives under **Appearance** on the settings page.

**Why three and not two.** A checkbox for "dark mode" would have forced a choice on someone
who doesn't want to make one — and the guidelines explicitly warn against building your own
versions of global settings. What makes this an addition and not a duplicate is that `system`
is the default: anyone who doesn't care gets what the operating system already decided, and
the stamp on `<html>` is absent entirely.

**The pattern in CSS.** `system` stamps nothing, so the media query is then the only thing in
force. An explicit choice stamps `data-theme`, and must win in both directions:

```css
:root { color-scheme: light; /* light palette */ }

@media (prefers-color-scheme: dark) {
  :root:not([data-theme="light"]) { color-scheme: dark; /* dark palette */ }
}

:root[data-theme="dark"] { color-scheme: dark; /* dark palette again */ }
```

The guard `:not([data-theme="light"])` is the half that is easy to forget. Without it an
explicit light choice loses against a dark system, and the fault shows only for that
combination — that is, rarely, and never for the person who wrote the code.

**The dark palette sits in two places, and that cannot be avoided.** CSS has no way to write
one set of tokens once and use it both behind a media query and behind an attribute selector.
Two copies drift apart, and a colour fixed in only one place is invisible until someone
switches mode — and then the fault looks like "the theme is broken" rather than "a line is
missing". `verify-theme-modes.mjs` therefore compares the blocks token by token.

**A fault that was already in the file.** The knob in the switch had its only definition
inside the media query (`.switch .track::after { background: #94a0b8 }`). As long as the modes
merely followed the system it worked. The moment a manual choice existed, the knob would have
been white on white at "light chosen on a dark system". It is a token now, and the test
rejects every colour that sits outside the token layer — the exception is black with alpha,
which is a shadow and not a colour. The `#fff` that used to be allowed on a filled control
is gone: it is `--on-brand` now, because the fill is no longer dark in both modes.

**Measured in a browser**, all four combinations: system dark/light × chosen light/dark. Each
gives the right palette, the right `color-scheme` and the right `--switch-knob`.

**What cannot be closed entirely:** one frame with the wrong palette. `theme-init.js` reads
the choice from `chrome.storage.local` in a blocking script in `<head>`, but storage has no
synchronous path. For anyone who picked a mode that differs from the system's it is a race
between the read and the first paint. The price of winning it for certain would be holding
the page invisible until storage answers, and a blank popup is worse than one frame of the
wrong colour.

### The popup has a height budget, and it was exceeded

Redesigned 2026-08-22 after a review against Apple's guidelines. Four things did not hold,
and the fifth was a consequence of fixing them.

**Dark mode only.** `theme.css` locked `color-scheme: dark`. The reasoning was right — without
it Chrome draws its own parts light in the middle of a dark panel — but it solved the wrong
problem: a popup opens on top of Chrome's own interface, so for anyone on a light system Viblyy
was a black rectangle in a light browser. `color-scheme: light dark` gives the same protection
both ways. The token layer now has a complete light set, and every contrast value is computed
in the file's header.

**Hit targets below the floor.** The switch sat at 38×22 and the slider knob at 14 px. The
desktop floor is 28×28, absolute minimum 20×20. Now 44×26 and 20 px respectively.

**Fixed width and fixed pixels.** `width: 300px` with `font-size: 13px` clipped the content
when someone raised Chrome's minimum font size. The width is min/max and the typography in
rem, so the popup grows with the text instead.

**Tracked uppercase.** `.eyebrow` was 10.5 px uppercase with 0.07 em tracking — the smallest
text in the interface set in the hardest form to read. `.glabel` is sentence case with a colon.

**And then the height.** Chrome gives the popup 600 px and scrolls everything beyond. The old
layout sat at 590 px *with two open AI tabs*, and the vertical tab picker grew 39 px per
further tab — at three it scrolled. Merely fixing the hit targets made it worse: 775 px. The
height was therefore taken in three places:

| change | gain | why it is right regardless of height |
|---|---|---|
| the picker became a dropdown | −115 px | the height becomes *predictable*, not merely lower — the same popup every day |
| the status line took over the help texts | −64 px | the four texts described controls sitting a centimetre further down |
| `resumeMode` moved to the settings page | −74 px | it is set once; something like that should not pay rent on the daily surface |

Measured afterwards, in a browser with the token layer inlined: **445 px** at rest, 360 in
pause mode, **505 px** in the tallest state (blocked, with a warning and an action button).
95 px of margin to the ceiling in the worst case.

**The status line is a state machine now**, not a sentence reading out the settings. It is
silent when it has nothing of its own to say — and only speaks about what *cannot* be read
off the controls: that Viblyy is holding a duck right now, or that it can't reach the tab. The
latter has a "Grant access" button; a warning without a way out is a dead end. The box is
`role="status"` with `aria-live="polite"`, which it was not.

**The service chip shows who is driving**, not how many are allowed. The old number ("5 AI
services") never changed, because they all sit in the manifest from installation. The chip
carries the service's brand colour in a variant that meets 4.5:1 against both grounds — the
brands' own tones do not, Anthropic's clay gives 3.1:1 against white. The colour carries
nothing on its own: the name sits next to it, and the chip has the same shape whatever the
service.

**What is NOT measured:** how it looks in a real popup. The measurements above come from a
browser with `theme.css` inlined into `popup.html`, because the preview reads relative paths
from a `data:` URL and otherwise renders the popup unstyled. The layout is therefore measured,
the appearance is seen — but not in Chrome's own popup frame.

### Cowork inherited claude's network signal and ducked mid-answer

Fixed 2026-08-22, after a report from a real session: the music started as it should at the
send, but was then ducked while the stop button was still up.

Cowork sits at `claude.ai/cowork/cse_…`, and claude's `*://claude.ai/*` matches it. Without
an entry of its own, Cowork therefore inherited claude's `network` pattern —
`chat_conversations/*/completion` — which Cowork never goes through.

The consequence was not silence, which would have been the obvious failure. It was worse: the
DOM send started the music, and ten seconds later the undo in `noteUserSent` fired, because no
request had confirmed the send. `dom-send-rollback` → `onIdle` → ducking, in the middle of an
answer still being written.

It is the same trap Claude Code already had, and the code already described it in the comment
on `confirmWithinMs`: *"the undo below would then always have fired — ten seconds into an
answer still being written."* What was missing was not the insight but an entry for the
surface.

The fix is therefore a registry entry and no code: `cowork` before `claude`,
`completion: "dom"`, `confirmWithinMs: 0`, and claude's own DOM selectors — which the
measurement showed hit here too.

**The invariant that catches the class already existed.** `verify-provider-patterns.mjs` tests
that `completion: "dom"` is always followed by `confirmWithinMs: 0`, with exactly this
reasoning. It did not protect Cowork, because Cowork had no entry — it fell through to
`claude`, which has a network signal and is therefore not covered. The lesson is that a test
over the registry's entries says nothing about a surface missing from the registry.

**What is not settled:** the transport. That `chrome.webRequest` doesn't see the stream is a
conclusion from the undo firing, not a reading. Whether it is WebSocket as in Claude Code is
untested, and `verified` in the registry says so outright rather than guessing. It makes no
difference to the fix — tier 2 is right whatever the invisible transport is — but it must not
stand as measured.

*Closed one notch on 2026-08-26: it is not WebSocket, and not a streamed fetch or XHR. See
[`providers/cowork.md`](providers/cowork.md#the-transport-is-invisible-to-all-three-hooks).*

### The settle window was pushed forward by the answer it was waiting for

Fixed 2026-08-26. Tier 2 waits `STOP_SETTLE_MS` before believing that the stop button has
appeared or gone, so a button swapped out for a couple of frames doesn't read as the turn
starting or ending. The wait was armed like this:

```js
clearTimeout(stopTimer);
stopTimer = setTimeout(/* read again */, STOP_SETTLE_MS);
```

inside `check` — which is the MutationObserver's own callback. **An answer being written
mutates the DOM continuously**, so every mutation cleared the pending re-read and scheduled a
new one. The window elapsed only if the page happened to fall silent for 800 ms in the middle
of an answer, and on a fast surface it never did.

The second half is what made it permanent rather than intermittent. `visible` is only updated
inside the timeout, so it stayed `false`. When the button then disappeared at the end of the
turn, `now === visible` was true, `check` returned at its first line, and **the watcher was
deaf for the rest of the tab's life** — no generating, no idle, no error anywhere. The music
went up on the DOM send and never came back down.

The fix is one line in each direction: arm the re-read only if none is pending
(`if (stopTimer) return`), and clear the handle when it fires. That is what the comment above
it always claimed the code did — *read again once, after the state has settled* — as opposed
to *wait until the page goes quiet*, which is what it actually said.

**Why no test caught it.** Every test of the watcher fired the observer once per state change,
which is the one case the old code survives. The fault lives in the rate, not in the state, so
a test that doesn't mutate cannot see it. `tools/verify-stop-settle.mjs` therefore drives the
observer every 100 ms — shorter than the window — for the length of a turn, and measures
against the old code: two failures, one for each direction. It also keeps a swap of 150 ms and
a page whose button never appears, so it can't go green by reporting on any mutation at all.

**It was measured, not reasoned.** The user's Cowork session on 2026-08-26 produced two turns
where the stop button stood for 4.6 s and 56.1 s. `tools/inspect-ai-provider.js` saw it appear
and disappear in both; `viblyTrace()` showed `dom-send` and then nothing. Two instruments over
the same turn disagreeing is what pointed at the watcher rather than at the selector — the
selector was right the whole time, and three hypotheses about the registry, the tab and the
interface language died before this one.

**It affected all three tier 2 providers** — Cowork, Claude Code and Copilot — since they share
the watcher.

**Copilot is confirmed, and it corrects what the flicker was thought to cost.** Its stop button
flickers at the start of a turn, which is the case the settle window exists for, so it was the
one place the fix could have had a visible side effect. Measured on `copilot.microsoft.com`
2026-08-26, after the fix: two turns of 12.9 s and 15.0 s, each ending with
`copilot → ducking (signal: dom-stopbutton)`, and no ducking early in either. Against the old
code the same flicker gives **zero** announcements of the turn rather than a premature end of
one — so the danger this window was written against, *a fourteen-second turn read as finished
one second in*, was never actually reachable. Nothing was ever announced at all.

Claude Code is the one surface left unmeasured after the fix. Its entry is the oldest of the
three and it has no flicker, so it is the least likely to surprise anyone.

### An updated extension left every open AI tab deaf

Fixed 2026-08-26, after a user sent in three identical entries from the errors list on
`chrome://extensions`: `[Vibly/sensor] could not reach the extension: Extension context
invalidated.`

That warning is not a fault — it is `post()` telling the truth, deliberately and loudly, since
2026-07-31. The fault is what it reveals. Chrome does not re-inject content scripts into open
tabs when an extension updates, and `registerContentScripts` only applies to future
navigations. **The music side never had the problem**: `ensureAgent` injects before every
command, idempotently, so a music tab repairs itself the moment anything is asked of it. The
sensor has no command to hang off, so it was simply left orphaned until the user happened to
reload the tab — with the only signal in a console nobody opens. It hit every user at every
update from the store, not only us while testing.

`reinjectSensor` closes it: once per load of the extension, walk `listAiTabs()` and inject the
sensor into each. Three things about it are worth more than the ten lines they take.

**The premise had to be measured.** The sensor opens with `if (window.__viblyAiSensor) return`.
Had a reloaded extension re-entered the same isolated world, the flag left behind by the
orphan would have blocked every re-injection, and the fix would have looked done while doing
nothing. It gets a fresh world — measured in a real Chromium, not read in a document.

**The mark is not spent on an empty room.** The sweep marks before it works, because two
rounds restoring a volume at once is a real fault. Injecting twice is not — the sensor's own
guard makes the second a no-op — and here the opposite risk is the live one: at the instant
the new worker runs, `tabs.query` can still answer with nothing, and half a second later
answer with the tab. Marking first burned the single chance against an empty room and left
the tab deaf with a mark saying the repair was done. So the mark is set after a round that
found tabs, and a round that finds none costs one `tabs.query` and stays unspent.

**Rule 4 hid the first version of the fix.** It passed `allFrames` at the top level of
`executeScript`, where it belongs to `registerContentScripts` instead. Chrome answers
`Unexpected property: 'allFrames'`, the quiet catch swallowed it as designed, and the pass
repaired nothing while logging only into a console nobody was reading. The quiet catch is
right — a closed tab must not be an error — but it means a wrong call and a working one look
identical from the outside. Only running it in a browser told them apart:
`tools/probe-sensor-reinjection.mjs` fails against both the old code and that first fix.

### Turning Viblyy off left the duck standing

Fixed 2026-08-21. `restore()` begins with `if (!s.enabled) return []`, and nothing listened
for the setting changing — `case 'settings'` only saved the value. Turning Viblyy off while the
music sat at the duck level left it there: Viblyy was no longer allowed to touch it, and the
sweep that would have rescued it only runs at load.

The way back was to turn Viblyy on again and send a message, or to turn the volume up by hand.
It is the same experience that cost debugging rounds on 2026-08-15 and motivated the sweep —
music left down from the previous attempt — but by a different entrance.

The fault shows in no interface. The popup reports off, the status is correct, everything
looks successful. The music is just still down.

`releaseAll()` now runs on the **on → off edge**, from both routes leading there:
`case 'settings'` and the shortcut `toggle-enabled`. Two things are worth writing out:

**Why not reuse `restore()`.** It asks for `resumeMode`, and `always` would have taken back
even music the user paused themselves. Turning Viblyy off is cleaning up our own, not an action
Viblyy performs on the user's music — the same reason
[the sweep](#the-tap-survives-a-reload-the-bridge-does-not) has for hardcoding
`respect-manual`. It also means the shutdown can never become the route around rule 1.

**Why the edge and not the end state.** `if (!after.enabled)` would have been green on the
obvious test and wrong in practice: every save while Viblyy is off would have run the release
path, and a save during a running duck would have brought the music back in the middle of it.
The condition therefore reads `before.enabled && !after.enabled`.

`tools/verify-release-on-disable.mjs` runs the real worker against a stubbed `chrome.*` with a
tab recorded in `duckedTabs` and reads **which commands went out to the tab**, not what the
worker answered the popup. Against the old code: five failures, no command sent. The test also
measures the three cases that must not release — an unrelated patch, a switch-on, and a save
on an already-off Viblyy with something recorded. That last case is the reason the others mean
anything: without the bookkeeping it would have gone green because there was nothing to
release rather than because the edge was read.

### The hand moves the baseline, not the duck

Changed 2026-08-14, after a report that a raise mid-session didn't behave like a raise:
*"if I raise the volume during a session it should keep raising/ducking as usual"*.

Until then, every user change cleared `volumeBeforeDuck` and unset `duckedByUs`. That was
rule 1 read as the hand ending Viblyy's business with the element — which is right for a
pause, but wrong for the volume, because the volume is not a state but a **relationship**:
the duck is a proportion of a baseline, and the hand touches only one of the two.

The consequence was that the one time you actually want to touch the slider — the music is
too quiet in the middle of an AI turn — cost you both the baseline and the duck:

| | old | new |
|---|---|---|
| the level you dragged to | stays after the turn, as the new baseline | the ducked level, exactly as before you dragged |
| after the turn | the music stays at the ducked level | the music rises to the baseline the hand pointed at |
| the next duck | 15 % of the already ducked level | 15 % of the new baseline |

The last row is what makes the fault audible over a whole session. Measured in
`tools/verify-duck-rebase.mjs`: baseline 0.40, ducked to 0.06, the hand drags to 0.12 — the
second duck landed at **0.018** against 0.120. The music crept downwards with every message,
and every single step looked correct.

The rebase computes `volumeBeforeDuck = v / duckFactor`, clipped to 1. That the factor is
stored at the duck and not derived from the ratio between `v` and `expected` matters in
exactly one case: if the hand steps in **mid-way** through the ramp down, `expected` is an
intermediate value that was never a duck target, and the baseline would have been computed
against a meaningless number.

We never write back. The level is the user's — the only thing that changes is what Viblyy
believes it means. That is also why the rebase cannot start a new volume war: after it,
`expected == duckFactor * volumeBeforeDuck` holds again, which is precisely the invariant the
re-duck defends.

**Three cases fall through on purpose.**

- **A factor of 0.** Silence carries no relationship to preserve — any number divided by zero
  is not a baseline. The hand takes over as before. Since the slider bottoms out at 1 % the
  factor can no longer be reached from there, but the case stands: a saved zero from an older
  version can still get here.
- **The player.** A player that writes back its own value hits the re-duck branch and returns
  before the rebase. Without that order the volume war would be won by walkover and
  `ducking-unsupported` could never have happened — it is the most important regression guard
  in the test.
- **The ramp up.** There the turn is over and Viblyy on its way out, so there is no duck to
  rebase. The hand wins outright, and the ramp is cancelled rather than overwriting the last
  400 ms. The latter was broken even before this change: `restore` faded on to its target
  whatever the user did during the rise.

Lowering is the same rule. The symmetry is not a convenience — it is the claim: the
relationship holds still and the baseline moves, whichever direction it goes.

**The modes are affected.** `respect-manual` skips elements where `duckedByUs` is unset, and
a raise no longer unsets it. The mode is still about **pausing** — that is where `resumeAll`
differs, see above — but for the volume the change means that a raise mid-turn is no longer a
way to ask Viblyy to stay away. That is the intent: you ask Viblyy to stay away with the slider
in the popup or by switching it off, not by happening to touch the volume.

#### Ownership of a duck cannot be read from `duckedByUs`

**The rule:** releasing the slider must leave behind the level you just listened your way to
if an AI turn owns the duck, and remove it entirely if the preview made it itself. Who owns
it is in `duckedByTurn` — never in `duckedByUs`, which is set by both.

The difference lives in the rise's 800 ms. `preview-end` ramps up and only clears its flags
once the ramp is done, so a second drag beginning inside that window read `duckedByUs` as
true, believed a turn owned the duck and left the music down. Trying several levels in a row
is exactly what the slider is for, so the window was hit every time anyone actually used it.

Ownership is therefore recorded per element in `previewPrev`, a snapshot taken by the drag's
FIRST preview. The popup cannot hold that truth for us: it reads a status picture when it
opens, and that picture is either not ready yet or describes an element that has since
changed. Two failures followed from it trying anyway — if the hand beat the answer nothing
was sent at all, and a duck left behind by an earlier preview locked the state for every new
popup.

Tested in real Chromium 2026-08-20 with `tools/probe-slider-live.mjs`, with a real mouse, a
real popup and the music tab in the background with Chrome's timer throttling on:

| | |
|---|---|
| four drags in a row, each begun 250 ms into the previous rise | the music back at 0.800 |
| the same drag mid-turn, released at 40 % | the music stays at 0.320, and the turn's `restore` takes it to 0.800 |

That answers the question the stubbed tests could not: that it holds when the time is real
too, and the frames arrive when they arrive.

#### The app sees only a fraction of the movements

The web layer has `volumechange` and sees every movement. The app has nothing to subscribe
to: `ReassertAsync` is the only thing that reads the volume, it starts after the duck and is
over after a little more than a second. A raise two minutes into a turn therefore passed
entirely unnoticed, and `RestoreAsync` faded back to the number it measured at the duck —
straight over what the user had just set.

`RestoreAsync` therefore reads the volume before it ramps, and compares against `_duckTarget`
instead of trusting its memory. If the source is anywhere other than where we left it,
someone has touched the slider, and the baseline moves with the movement. It is the same rule
as in the tap, derived from two readings instead of from an event.

`_duckTarget` exists because a single reading cannot be interpreted: a number says nothing
about whether the source is still where we left it. The rebase rewrites both numbers in the
same breath, otherwise the same movement is scaled twice — first in the re-duck loop, then in
`RestoreAsync`.

The risk in this direction — that a player, and not a hand, moves the baseline upwards — is
under [When the player puts back its own value](#when-the-player-puts-back-its-own-value).

**Measured in the app 2026-08-15**, against a generated continuous tone in its own process:

| Test | Outcome |
|---|---|
| A turned-down player is ducked at all — `duck <pid> 0.15` against a source at 10 % | 10 % → **1.5 %**. The same call against the binary without `fd88f37` left it at 10 % |
| A raise mid-turn gives a rise to the new baseline | 60 % → ducked 9 % → the hand drags to 40 % → **back to 100 %**, with the right log line. 0.60 × (0.40 / 0.09) = 2.67, capped at 1.0 |
| A silent log through a turn where nobody touched a slider, passive player | empty log, back to exactly 60 % |
| A silent log when **the player** writes back its own value | empty log, three rounds of three — but only after the fix below |

The first row is a real A/B: two binaries, the same machine state, minutes apart.

Measured against a tone and not against Spotify, for two reasons that both belong to the
machine and not to the code. Spotify plays here via Connect and has no WASAPI session of its
own to duck, and a ringtone with silences flaps against `SilenceThreshold`. The tone sits
steadily 160 times above the threshold.

The hand is imitated by `tools/vol.ps1`, which writes through `ISimpleAudioVolume` with a
zeroed event context — the same route as the mixer, so the app sees a volume it did not set
itself. Without the tool the rows above cannot be repeated: a hand cannot be scheduled, and
the movement has to happen in a window of a few seconds mid-turn.

Two traps in the measuring itself, both dearly bought. The app's diagnostic lines go to
**stderr**, so a run that only captures stdout looks silent even when it has something to
say. And the timing cannot be computed: the self-contained exe needs a couple of seconds
before the duck even begins, so a hand that moves the slider by the clock lands mid-fade and
is measured as a starting position rather than as a movement. Sync against the app's own line
`Restoring in 5 s...` instead.

#### The player that put back its own value was read as a hand

The last test failed at first, three times out of three, with `vibly-probe fight` as the
counterpart:

```
fight holds pid 25004 at 60 %   demo ducks to 9 %
-> level moved during the turn — back to 100 % instead
```

No hand touched anything, and the ramp went towards a volume **higher** than the music
started at. That the final volume still became 60 % was only because the counterpart kept
writing; if the player stops writing, the rise stands.

The fault was an asymmetry between two readings of the same thing. The re-duck loop tells
hand from player by comparing against `before` — if the source is at its own old volume it is
the player fighting. `RestoreAsync` never made that comparison; it only asked whether the
source had moved from `target`, which a player putting back its old value satisfies every
time. The loop could have caught the case but runs out after a little over a second, and
after it there was no discrimination left at all.

`RestoreAsync` now requires the source to be far from **both** numbers. It is not a duplicate
of the loop — it is the same rule in the one place that is left once the loop is over.

### The ramps are measured in dB in both layers

The rise sounded like a switch rather than a fade — pointed out 2026-08-13, and two faults
lay behind it.

**The curve.** `element.volume` and `ISimpleAudioVolume` take amplitude, but the ear hears
logarithmically. The web layer therefore interpolates in dB (`gainAt`), while the app's
`FadeAsync` was still in linear amplitude. Linear in amplitude puts almost all of the
perceived change into the ramp's first instant, and that is most audible on the way up: the
music seems to switch on and then creep through the last stretch. The same fade therefore
sounded different depending on whether the music played in a tab or in an app. The app now
uses the same exponential curve with the same smoothstep and the same floor at −80 dB.

**The length.** `fadeInMs` went from 450 to 800 ms. The asymmetry against the 900 ms on the
way down is still deliberate, but smaller: the ear notices sound *arriving* far sooner than
sound leaving, so a rise needs almost as long to be perceived as equally smooth.

**The trap that made the change invisible.** `fadeInMs` cannot be set in any interface, but
the `settings` patch wrote back the whole DEFAULTS-filled object. The first button press in
the popup therefore froze a copy of the ramp lengths in `chrome.storage.local`, and after
that the copy beat the code forever. A silent no-op of the same kind as the floor above:
everything reports success, the music just behaves as before. `CODE_OWNED` in the service
worker clears those keys both on read — so old installations thaw without a migration — and
before write. `tools/verify-settings-persistence.mjs` runs the real worker against a stubbed
`chrome.*` and fails if either of them ends up in storage again.

### When the player puts back its own value

Until 2026-08-03, point 2 above rested on an assumption: that a player that fights puts back
**the value that applied before the duck**, and does so immediately. Both halves turned out
false on YouTube.

Measured on www.youtube.com: a duck from 0.96 to 0.15 got 0.32 written back — the player's
own saved value, so neither our ducked value nor the one we ducked from. The value comparison
therefore never matched, the event fell through to the user branch, and the duck was released
silently after a second or so. Nothing showed in the diagnostics view, because none of the
existing branches had been reached.

Nor could the delay be caught with a window. Measured: 1416, 5812, 7254, 14161 and 15053 ms
after our own change. A window set to 12000 ms released the duck anyway. The spread appears
to depend on where in a periodic reconciliation of ~15 s our change lands, and a cycle time
that has not been measured must not be guessed into a number in the registry.

The signature is therefore **that the volume goes up while we believe we are holding a
duck**, whatever value it lands on. It cannot be told from a human by the value, so it
applies only to providers that explicitly declared `reassertWhileDucked` — today `youtube`
and `ytmusic`. For everyone else the value-based rule applies unchanged.

The protection for the user then moves to two things in `media-tap.js`:

**The tempo.** Only corrections closer together than `RAPID_REASSERT_MS` (1000 ms) count
towards the cap of three. The threshold must sit below the fastest measured rewrite,
otherwise the player's corrections count as war and the cap trips anyway. A finger on the
slider produces events tens of milliseconds apart and therefore hits the cap immediately.

**The movement of the value.** A player writes back the same number every time; a hand climbs
through new ones. If the value climbs between two raises we release the duck and attribute it
to the user — no giving up, no fallback, because it was never a player we lost to. Without
that distinction a drag ended up in the give-up path, and since the fallback exists, giving
up means the tab is paused: you dragged the volume up and got silence. Measured before the
branch existed — ten steps over 30 ms was enough.

The cost is that a **single** raise is pulled down once, because a lone change has no
previous value to differ from. The slider wins immediately, the arrow key needs two presses.
A deliberate choice, not an oversight.

Verified in a live run 2026-08-03 on both services: the duck holds through the player's
reconciliations, the correction is inaudible (0 of 4396 samples over 18 s were above the duck
level), the drag wins without the tab being paused, and Viblyy lets go afterwards.

**The layers no longer agree, and the price rose on 2026-08-14.** The app's `ReassertAsync`
still does the purely value-based test — see
[`desktop.md`](desktop.md#the-fallback-when-the-duck-doesnt-bite). A desktop player that
behaves like YouTube would therefore be read as the user's hand there. No measurement says
anyone does, and `vibly-probe fight` cannot show it because the counterpart holds the process
at precisely its *old* volume. The assumption is thus known to be insufficient in one layer
and untested in the other.

What changed is the consequence of guessing wrong. Previously a misread source was simply
released — we didn't touch it again, and the music stayed where the player wanted it. Now it
is rebased, and a player that jumps back to its own memory far above the duck level moves the
baseline upwards: `before * now/target` with a large `now` is clipped to 1.0, and then the
music comes back **higher** than it was when the turn began. That breaks the promise in
[The duck level is a proportion](#the-duck-level-is-a-proportion-not-a-floor), and it is the
price of the hand being able to move the baseline in the direction the user actually asked
for.

The tempo test that tells hand from player in the web layer cannot be moved here directly. It
rests on a finger on the slider producing events tens of milliseconds apart while a player
lands on the same number every time — and the app has no events, only readings at 400 ms in
the re-duck loop and ~1 s in the watchdog. At that rate a drag that has already finished looks
the same as a player's single write. The distinction therefore requires a player of that kind
to be measured first, not the code to guess better.

What makes the risk manageable in the meantime is that it is audible and logged: `the
baseline moves to N %` in the server log, without anyone having touched a slider, is the whole
finding. If it appears there, the answer is to give the app the same climbing test as the web
layer — with a measured counterpart to write it against.

Modes: **A) Respect a manual pause** (default, we only touch what we ducked ourselves) and
**B) Always resume**.

### Lowering the volume destroys the search for itself

**The rule:** `broadcast` finds recipients with `tabs.query({ audible: true })`. Every
command that makes a tab quieter can therefore make it impossible to find for the command
meant to raise it again. Whoever lowers has to record their tabs, and whoever raises has to
address them explicitly through `alsoTabs` — never simply search again.

Three commands have had the bug, and they were found one at a time over two weeks:

| Command | Found | How it looked |
|---|---|---|
| `pause` | first | the music stopped when the answer finished and never came back |
| `preview` | 2026-08-15 | the "turn down to" slider left the music where you dragged it |
| `duck` | 2026-08-15 | undetected in use — found by looking for the same shape |
| `preview` again, in the same drag | 2026-08-20 | the music didn't follow the slider back up |

That `duck` carried the bug unheard doesn't mean it was harmless: a deep enough duck breaks
the product's whole promise, and how deep is a setting the user chooses themselves. It stood
here as a prediction — "the same trap awaits ducking the day `duckVolume` is allowed to be
0" — and the prediction had already come true without anyone noticing, because the slider
goes to 0.

`tools/verify-quiet-tab-reach.mjs` runs the real service worker against a stubbed `chrome.*`
where the tab's `audible` follows its volume. A negative test fells four checks:
`preview-end` and `restore` never arrive, and the volume stays at 0.00 and 0.02
respectively. Verified by hand 2026-08-15: drag the slider all the way to 0 and release —
the music comes back.

**The bug survived three fixes, and it is the method failure that is worth remembering.**
The two tests written to catch it both stubbed out exactly the layer the bug lived in: one
ran the tap without the worker, the other the popup without the worker. A bug cannot be
caught by a test that replaces the place it lives with a stub that always succeeds. Halving
it only became possible once the preview path could be run from the worker's console —
`viblyPreview` and `viblyPreviewEnd` exist for that.

#### Pause mode has to remember its tabs

Ducking can ask Chrome who to talk to every time: a turned-down tab is still audible, and
`tabs.query({ audible: true })` finds it as well on the way up as on the way down — as long
as it hasn't been dragged below the threshold, which is the rule above. The pause doesn't
even have that margin. A paused tab is not `audible` at all, so `resume` went to a list the
pause had just emptied — the music stopped when the answer finished and never came back.

The bug couldn't be read off until the desktop layer stopped interfering: before `e1eee26`
the app ducked even when the mode was "pause", so a run in pause mode mixed two layers and
said nothing unambiguous about which of them failed.

Pause mode therefore records the tabs itself, in `storage.session`, and only those that had
something to pause — a tab that was already stopped is not ours to start. The list is looked
up afresh at `resume` rather than trusting what was saved: the tab may have closed, and
`url` is only filled in for origins we have host permission to. It is cleared whatever the
outcome, for the same reason as the app's `_pausedByUs`.

#### The preview loses its own element mid-drag

The fourth case, and the first that strikes **inside** a single drag rather than between two
commands. The slider goes to 0, and 0 means silence. If the hand pauses at the bottom —
which it does, that is the whole point of listening your way to a level — the element is
lost in two layers at once, and the music doesn't follow back up however far you drag. Only
at the release does it come back, because `preview-end` addresses its tabs from the
bookkeeping.

Measured in real Chromium 2026-08-20 with `tools/probe-slider-live.mjs`:

| | |
|---|---|
| `preview(0)` | `affected: 1`, volume 0 |
| `preview(0.5)` straight after | **`affected: 0`**, volume still 0 — the command arrives, the tap doesn't take it |
| `audible` after 1 s at zero | still `true` |
| `audible` after 2 s at zero | `false` — and then `broadcast` answers with an empty list |
| `audible` at volume 0.004 | `true` — the flag flips at **exactly** zero, not at a threshold |

The last row is what decided what was done about it. The trap is a zero trap and not a
threshold trap, so it is enough that the slider does not reach zero: **it bottoms out at
1 %**, which at a normal volume is ~0.008 and therefore on the right side of both layers.
That 0 is also a poor setting made the choice easy — 0 is not a duck but silence, and Viblyy
already has a control for silence. Pause mode does what the player expects instead of
letting it play on for deaf ears, and the popup's help text says so on the spot when you
bottom out.

The floor sits in `persistSettings` **and** in `getSettings`, not only on `<input min>`:
otherwise a saved zero from an older version remains as the duck level for a turn, and a
turn that ducks to zero loses its own tab the same way. The fixes below stand regardless.
The floor closes the route into the trap; they remove the class, and `preview(0)` is still
reachable from the console and from code that isn't the slider.

The two middle rows are two different bugs with the same symptom. One is the tap's own
selection: `preview` picked its elements with `isPlaying`, which requires volume above zero
— and the preview is the only thing in Viblyy that deliberately sets the volume to zero. It
therefore made its own element invisible to itself. `heldByPreview` exists for that: an
element a running drag has already claimed counts as playing whatever its volume, and the
window is exactly the length of the drag because `previewPrev` is set by the first preview
and cleared by the release. The first preview still takes only what is actually audible —
that is where the selection belongs.

The other is the rule above, once more: `preview` recorded its tabs but sent its next
command without `alsoTabs`. The bookkeeping existed for the release's sake, and that it was
needed by the very next preview in the same drag went unseen, because Chrome's lag on
`audible` hides the bug for a good second. That lag is what makes the case hard to hit by
hand: a fast drag through the bottom gets away with it, a drag that pauses does not.

### The tap survives a reload, the bridge does not

**The rule:** a reload of the extension empties the worker's memory but not the tab's.
Everything to be taken back after a reload must therefore be requested by the worker at
startup — the value to go back to is still there, but nobody asks for it by themselves.

Measured in real Chromium 2026-08-20 with `tools/probe-extension-reload.mjs`, with the music
ducked from 0.80 to 0.12 when the extension was reloaded:

| | |
|---|---|
| `media-tap.js` (MAIN world) | **lives on**, with `volumeBeforeDuck` 0.80 and `duckedByUs` true |
| `music-agent.js` (isolated world) | orphaned — `Could not establish connection` |
| fresh injection of the bridge | **works**, and the tap answers with its old state |
| `chrome.storage.session` | **emptied** by the reload; `chrome.storage.local` remains |

The difference between the two worlds is the whole explanation: MAIN world is the page's own
JS world and has no extension context to invalidate, so the tap keeps running like any other
page code. The isolated world dies with the extension.

**The README claimed the opposite until 2026-08-20** — that the new tap is empty and that
the music therefore could not come back — and concluded that you had to reload the music tab
every time you reload the extension. The claim was reasoned, not measured, and it cost
dearly: the whole debugging round of 2026-08-15 started from the assumption that music left
down from the previous attempt was normal and unavoidable, so every fix looked ineffective
whatever it did.

What was actually missing was somebody asking for a `restore`. The turn that ducked never
ended — the sensor that should have reported the answer finished died with its extension
context, and the worker that should have sent the command started with an empty memory.

`recoverAfterReload()` in the worker now does it at every load: injects the bridge afresh in
every tab we may touch and sends `restore` and `resume`, both with `respect-manual` so the
tap only touches what Viblyy took itself. The sweep cannot go by `audible` — a tab ducked to
zero makes no sound, and a paused tab never does — and it doesn't ask for `enabled`:
cleaning up one's own is not an action Viblyy performs on the user's music.

That the sweep should happen once per **load** and not per **wake** rests on the marker
`vibly/booted` in `storage.session`, and therefore on the measurement above: that storage is
emptied by a reload but survives sleep. `chrome.runtime.onInstalled` would be the obvious
alternative and does indeed fire with `reason: "update"` on a reload, but the reason to
sweep is not that an install reason occurred — it is that the memory is empty while the
pages kept playing. The marker says exactly that.

`tools/verify-reload-recovery.mjs` runs the real worker against stubbed tabs and fells six
checks without the fix. `tools/probe-extension-reload.mjs` runs the whole chain in a real
Chromium: duck, reload, and the music goes back to 0.80 without anyone injecting or asking
for it.

**The desktop layer still has the same trap.** The app records the volume-before-duck per
process and takes it back for any connection, but nothing restores when the last connection
dies — and at worker start the socket isn't up yet, so the sweep cannot send there. The
chain is switched off in the registry on the development machine and the bug is therefore
unmeasured there. The fix belongs with `desktopRestore` needing a "once the connection is
up" mode, not with the sweep.

### Spotify Connect makes two sessions of one playback

Measured 2026-08-13, with music on `open.spotify.com` and the desktop app open but silent.
SMTC then shows **two** sessions for the same track:

```
SpotifyAB.SpotifyMusic_zpdnekdr.   Playing   Pause: yes   pid 28628
Chrome                             Playing   Pause: yes   browser      <- current
```

The desktop app claims `Playing` without making a sound. WASAPI tells the truth about the
same process: `Peak 0.0000`, `Playing: no`. The layers therefore disagree about what
"playing" means, and it is Connect mirroring the state to the app that doesn't have the
audio.

**Ducking is unaffected.** `DuckPlayingAsync` filters on `IsPlaying`, and the peak is zero,
so the mirror session is skipped.

**The pause does see it**, because `PauseAsync` reads `PlaybackStatus` and not the peak, and
a mirror session is not a browser — the exclusion cannot catch it. It looked like a hole:
two layers pausing the same playback, the app via Connect and the extension via the element
in the tab.

**Tested live 2026-08-13, and it holds.** A whole turn in pause mode with Connect running:
the music pauses cleanly and comes back cleanly, no bounce and no missing restart. The
protection lies in both layers only touching their own — `_pausedByUs` and `pausedTabs`
respectively — so a double pause is idempotent and a double restart likewise. That it was
the idempotence and not the exclusion that carried is worth knowing the day someone is
tempted to simplify either.

**The app's pause of the mirror is a silent no-op, measured 2026-08-15.** With the music in
the web app and the desktop app open but without a WASAPI session of its own, `TryPauseAsync`
answered **true** for `Spotify.exe` — the app recorded a pause in `_pausedByUs` — while
nothing was paused: all three sessions stayed at `Playing` and the Chrome audio continued at
peak 0.48. So the turn on 13 August that "paused cleanly" was the extension pausing the tab,
not the app pausing the mirror.

The wrong bookkeeping cleans itself up, and for a reason that wasn't written for it.
`ResumeAsync` requires `IsPlayEnabled`, and a session that never stopped playing has it
false — so `resumed 0 players`, no false restart. The rule 1 guard against the user's own
hand also catches a pause we thought we owned.

### The `_crx_` branch is tested, and it carries no case of its own

Measured 2026-08-15, with Spotify started from its installed Chrome app and playing:

```
Chrome._crx_pjibgdaldikeohf.UserData.Profile1   Playing   Pause: yes   browser
chrome  pid 29888   100 %   peak 0.0999   Playing: yes   (browser — controlled by the extension)
```

Both layers therefore exclude the same playback, independently of each other.

The attempt on 2026-08-13 gave the wrong shape because the app was in **`Profile 1`** and
the open profile was a different one. A tab gives AppId exactly `Chrome`, with no dot, and
is caught only by the process-name branch (`BrowserProcesses`, `OrdinalIgnoreCase`). The
profile is part of the AppId, so the same app in two profiles gives two different AppIds.

**Every branch carries its own case.** At first it looked as if `_crx_` were a duplicate of
`Chrome.` — both fell the installed app. Then the App ID column stopped truncating, and a
fourth shape came out in the same run:

| shape | measured | what fells it |
|---|---|---|
| `Chrome` | 2026-08-13 | the process name — and **only** that |
| `Chrome.M4WSXW6FALTLTS4WFZVE6NQWIQ` | 2026-08-15 | `StartsWith("Chrome.")` — and **only** that |
| `Chrome._crx_<id>.UserData.<profile>` | 2026-08-15 | `_crx_` first, but `Chrome.` suffices |
| `MSEdge.…` | never | `StartsWith("MSEdge.")` — untested |

The hashed shape is a **tab in a non-Default profile**: Chrome gives its windows a
profile-dependent AppId, and only the Default profile gets the bare `Chrome`. That the hash
corresponds to the profile is the reading, not the measurement — what was measured is the
shape and that neither the process name nor `_crx_` sees it.

The conclusion "a tab gives `Chrome`" from 2026-08-13 therefore only holds for the profile it
was measured in. `_crx_` is the only branch that does not yet carry a measured case of its
own; it stands for `Chromium._crx_…` and its relatives, which are invented until someone
measures them.

**The `_crx_` id is not the extension's id.** The folder is called
`_crx_pjibgclleladliembfgfagdaldikeohf` (32 characters); the AppId carries `pjibgdaldikeohf`
(15). Chrome shortens every segment in the middle — five characters from the start, ten from
the end — to keep the AppUserModelId under the Windows length limit. A future link from an
SMTC session to a **named** web app therefore cannot be built on equality against the id.

That the shape could stand truncated in the code for two weeks was `vibly-probe smtc`'s own
fault: the App ID column was 32 characters, and the string is 45. The column no longer
truncates — and the fourth shape above came out in the very first run after it stopped.

**The pause test, measured 2026-08-15** with `serve` running and both browser shapes live and
`Playing` at once:

```
pause   -> ack affected []              the log: paused 0 players
```

With desktop Spotify open a non-browser session is added, and then it becomes
`affected ["Spotify.exe"]` — so the zero is the exclusion and not a dead code path.

The test was done without the extension, with `node tools/vibly-say.mjs pause` — a script
that spoke the socket directly, with Origin and token like the sensor. Both the script and
the socket were removed on 2026-09-03; the measurement stands, but repeating it now means
calling `DuckOrchestrator.PauseAsync` from the app rather than from outside it. An attempt
without the Origin header was rejected at the time — `rejected connection with Origin
(missing)` — which was an unintended negative test of a guard that no longer has anything
to guard.

That is what the test looked like for the tab, verified 2026-08-01: two turns in pause mode
with the music in a Chrome tab, the music stopped when the answer finished and came back at
the next send, while the app reported "paused 0 players" both times. That that number is zero
is half the test — the browser is controlled from inside the page, and the app must never
touch it.

The same trap awaited ducking, and the wait is over: it struck 2026-08-15, see
[Lowering the volume destroys the search for itself](#lowering-the-volume-destroys-the-search-for-itself).

## The provider registry

All site-specific knowledge in one JSON structure, never scattered through the code. A
bundled version as fallback, cached in the app, fetched every 12 hours from remote. When a
site changes its markup a new JSON is pushed — no reinstall.

The remote address is `https://viblyy.com/providers.json`, served from `site/providers.json`
by the same Cloudflare Worker as the website.

It lived at `https://elliotmarions.github.io/vibly-registry/providers.json` from 2026-08-03
until 2026-09-14, in its own public repo. Until then it answered 404 — the target had never
been created. The separate repo was never the design, only what a private repository allowed:
Pages from a private repo requires Pro, so the one thing that had to be public got a public
repo of its own. Cloudflare has served the site since 2026-09-13 and that constraint is gone,
so the registry moved to the product's own domain with the name.

Three things the move changes, and one it does not:

- **The published copy is in this repository.** `site/providers.json` beside
  `extension/src/registry/providers.json`, so drift between them is a diff rather than a
  thing only a network check could see. `check-published-registry.mjs` still runs, because a
  correct commit that Cloudflare never built is exactly what a diff cannot show — and on
  2026-09-13 that happened.
- **Publishing a fix is a push to main**, not a commit in another repository. Still not a
  store release, which is the property the registry exists for.
- **The fetch needs a header it used to get for free.** `viblyy.com` is not in
  `host_permissions` and deliberately stays out of it — the granted domains are the services
  Viblyy reaches into, and the settings page shows them as the whole of its reach. So the
  service worker's request is an ordinary cross-origin one. GitHub Pages answered everything
  with `Access-Control-Allow-Origin: *`; Cloudflare does not, so the Worker sets it on that
  one path. Without it every installation stops updating, harmlessly and silently, which is
  the worst shape a failure can take — so `tools/verify-registry-cors.mjs` runs the real
  Worker against a stubbed assets binding on every build, and fails if the header goes
  missing or if the path stops being listed in `run_worker_first`.
- **What it does not change: the old address has to go on answering** until the version
  carrying the new one has reached every installation. An installed copy asks the address
  compiled into it, and the registry repo is what those copies still hold.

That the fetch fails is deliberately harmless — `refreshNow()` returns a result object
instead of throwing, and what is already there stays. The registry is an update route, never
a dependency.

Auto-degradation: if a provider repeatedly loses its primary signal it is logged locally and
shown in the UI. No telemetry leaves the machine without opt-in.

### Every measured provider has its own file

The rule applies to all, **including the music providers** — settled 2026-08-09, when YouTube
and YT Music got their files and `providers/` became complete. The question had been open
since 2026-08-03 with those two as the only exceptions.

The registry carries what Viblyy does; the file carries why, and what was measured to get
there. The difference is not academic. Before the files existed, YouTube's measurement lived
in code comments around `RAPID_REASSERT_MS` — the right place to explain the line below it,
the wrong place to explain why the flag became a boolean instead of a number, and invisible
to anyone looking for what we know about a service.

A provider without a measurement needs no file. The five music services that only have
`strategy: "generic"` and no `verified` are exactly those: they work, and there is nothing to
write.

**One exception opened and closed again.** `cowork` was added on 2026-08-22 with a `verified`
block and no file, which broke the rule the same day it was written down. It got
[`providers/cowork.md`](providers/cowork.md) on 2026-08-26, when the re-measurement gave it
enough to carry: the selector that moved, the timings, and a transport that is invisible to
all three hooks.

**No other exceptions.** `claude-code` was the last before that — it had a `verified` block but no file,
because the measurement lived in
[When tier 1 doesn't exist at all](#when-tier-1-doesnt-exist-at-all) above. The split was
made 2026-08-09 rather than moving the whole section:
[`providers/claude-code.md`](providers/claude-code.md) carries site facts — pattern order,
transport, selectors, measurements — and the section above keeps the mechanism, because that
is about SignalStack and not about claude.ai. That Copilot inherited that whole shape without
being the same site is the proof it sits in the right place.

## Build order

| Step | Contents | Status |
|---|---|---|
| 0 | Inspection script + verified Claude signals | done |
| 1 | Music control for web players (`media-tap` in MAIN world) | **done, verified against Spotify** |
| 5 | Sensor: webRequest detection for Claude | **done, the whole loop works** |
| — | DOM sensor for "sent" — removes the resume delay | done |
| 8 | Popup | done |
| 7 | Remote update of the registry | done |
| 2 | WASAPI: enumerate sessions, duck per process | **done, verified 2026-07-31** |
| 4 | WebSocket server + token handshake | built and verified 2026-07-31, **removed 2026-09-03** with the seam — its orchestration survives as `DuckOrchestrator.cs` |
| 3 | SMTC: play/pause and now-playing | **pause mode verified 2026-08-01 in both products** — desktop app via SMTC, tab via media-tap; now-playing readable via `vibly-probe smtc` |
| — | macOS: measure whether process taps suffice for per-application ducking | the tap can be created (measured 2026-08-04), but TCC and audio flow require hardware — see [Platform](#platform) |
| 6 | Full state machine in the app | planned 2026-09-18 — see [`desktop.md`](desktop.md#viblyy-desktop--the-plan) |
| 9 | Broaden the registry | |

The order is reversed from the original plan. Step 5 came before 2–4 because the developer's
own music turned out to be a Chrome-installed web app, not Spotify's desktop app — his whole
playback goes through the web layer. The desktop part is still needed as an option, but it
cannot be dogfooded here.

**Step 6 is written under the old product shape.** "Full state machine in the app" followed
from the app being the product. With the turn on 2026-08-12 the extension owns the state
machine, and the step needs deciding afresh before it is started — it is no longer obvious
that it should exist.

Decided afresh 2026-09-18: it exists, and it is the app's own. The app is for AI outside the
browser — the terminal and the AI's own program — where the extension sees nothing, so
there is no second state machine to disagree with. The plan, its signal sources and its own
build order (D1–D7) are in [`desktop.md`](desktop.md#viblyy-desktop--the-plan).

**Verified in a live run 2026-07-30:** claude.ai → service worker → MAIN world tap →
detached `<video>` in Spotify → dB ramp. The music is ducked when the answer has finished
streaming and comes back at the next message.

**Verified in a live run 2026-07-31:** the same thing all the way out to the desktop.
claude.ai → service worker → WebSocket on loopback → token handshake →
`IAudioSessionControl2.SimpleAudioVolume` → Spotify's desktop app. The ramp glides, it does
not jump, and the volume comes back to exactly the starting value.

Measured delay from the answer finishing to an audible duck: ~2 seconds. It is almost
entirely deliberate — 1200 ms of grace (rule 3), ~250 ms of peak measurement before the app
dares claim something is playing, and a 900 ms ramp meant to glide. Shorter would be easy to
set and worse to live with: the grace period exists because a turn with several streams
otherwise gives duck-and-resume in quick succession.

## Platform

Windows first, and that is not incidental. But the reason is more precise since
2026-08-04, and the phrasing "requires a virtual audio device, which is a project of
its own" no longer holds straight off.

### The floor requires no Mac

Web players are controlled by the extension, and the extension is the same JavaScript
on every platform. Viblyy on macOS *without* the desktop part therefore already works —
Spotify in a tab, YouTube, everything `media-tap` covers. It needs verifying in Chrome
on macOS, but it does not need building.

That is the part that is sellable today, and the argument that settled the product
shape on 2026-08-12: the extension is the only part that works on both platforms. See
[Distribution lives in the extension](#distribution-lives-in-the-extension).

The rest of this section is only about the ceiling — the desktop tier, the counterpart
to `AudioSessionController.cs`.

### What macOS lacks

There is no equivalent of `IAudioSessionControl2.SimpleAudioVolume`. No per-process
volume control, so nothing to call in the place where the Windows app calls WASAPI.
That part stands and will not be solved by a newer API.

### What macOS 14.4 added

CoreAudio got process taps: `AudioHardwareCreateProcessTap` with a `CATapDescription`,
and a process list via `kAudioHardwarePropertyProcessObjectList`. It is the first time
an app can reach another app's audio without installing a virtual audio device in the
system.

But **a tap captures audio, it does not regulate it.** There is no gain to set on the
tap. Per-application ducking is instead built as a redirection:

```
tap on the music process, in mute mode which silences the process's normal output
   ↓
aggregate device that has the tap in its channel set
   ↓
our own IO callback writing on to the real output — with gain
```

Viblyy therefore becomes the mixer for that process for as long as the duck lasts. It is
entirely possible, and cheaper than an installed virtual device because nothing is put
in `/Library` and no driver has to be approved. But it is a different kind of
construction from the Windows side's single call, and that must be counted into the
time estimate for step 6 on macOS.

### Three things that can lower the tier

None of them is settled. The first two require hardware, the third is reasoning.

**TCC consent.** A tap requires the user to approve audio recording. That is an
entirely different question of trust from "turn Spotify down", and it appears as a
system dialog about microphone-like access. The product has to be able to explain it
before it is shown, otherwise installations are lost right there. It also affects the
text in Product shape: on Windows, Viblyy asks for nothing that looks like eavesdropping.

**DRM-protected audio may come out as silence in a tap.** Apple Music is the obvious
target service where it matters. If that holds, that service cannot be ducked at all on
this route, and the fallback — pause via the SMTC equivalent — has to carry more on
macOS than on Windows. Measure it early; it decides how the tier may be described.

**Viblyy ends up in the audio path.** On Windows a crash mid-duck leaves the volume where
it stands: audibly wrong, but the music is playing and the user can raise it themselves.
On macOS the process's normal output is silenced for as long as the tap lives, and the
audio goes through Viblyy's own callback. If the app hangs there it goes silent, not
quiet. Rule 1 — the user always wins — must therefore have a way out that does not
assume Viblyy answers.

### What can be measured without a Mac, and what cannot

`tools/macos-probe/` is step 0 for macOS, the same role `tools/inspect-ai-provider.js`
has for providers: measure, never guess. It is built and run in CI
(`.github/workflows/macos-probe.yml`), because there is no Mac in the project — exactly
the same reason the Windows part is only compiled in CI.

### What the probe measured — 2026-08-04

The first run, on macOS 26.5.2 arm64 (SDK 26.5):

| | Outcome |
|---|---|
| `kAudioHardwarePropertyProcessObjectList` | exists, readable — 12 processes |
| `AudioHardwareCreateProcessTap`, global | **noErr** |
| `AudioHardwareCreateProcessTap`, per process | **noErr** |
| Default output | `Apple Virtual Sound Device` (UID `AVIODevice`) |
| `AudioHardwareCreateAggregateDevice` with the tap | **noErr** |
| The device's input channels | **2** |

The whole construction can therefore be built. The last row is the one that means
something: the device is not merely created, it gets **two input channels from the
tap** — stereo, exactly what the duck would render on with gain. Had the tap fallen out
of the list the device would have been just as green and just as empty, and there is now
a number that tells those cases apart.

That is the floor under the whole macOS tier, and it was not a given.

**But green is not yes, and that goes especially for TCC.** Two reasons not to read more
into the rows above than they carry:

A CI runner is not a representative TCC environment. The job runs without a logged-in
GUI session, and that no dialog appeared and nothing was denied says nothing about what
happens on a real user's machine. The TCC question is still entirely open.

The probe also only tests that the tap is *created*, never that audio comes out of it. A
tap that is created without error but delivers silence without permission looks exactly
the same from here. That is the measurement to make first on hardware, before anything
else — if it fails there is no tier to build.

And the aggregate is built against a **virtual** output. That it can be constructed says
nothing about how it sounds through real hardware — that the ramp glides rather than
stutters is still unmeasured.

Two side effects worth noting for step 6, both found in the probe's output rather than
looked for:

**Two of twelve processes had an empty bundle ID.** The Windows side matches music
sources on process name, and the macOS equivalent therefore cannot assume a bundle ID
exists. Identification needs a route via pid.

**The output's UID is not stable.** Over six runs the default output was alternately
called `AVIODevice` and `AVIODevice 2`. The aggregate is built against that exact UID, so
it has to be looked up on every duck and never cached. A cached UID against a device that
changed name — headphones in, headphones out — gives an aggregate built against something
that doesn't exist, and the duck fails silently. Silent is the worst outcome: rule 1
cannot save a user from something they don't notice.

The probe still does **not** answer: whether the ramp glides or stutters, whether
DRM-protected audio gives silence, and how TCC behaves towards a real user. What remains
is a short session on rented hardware, and the probe exists partly so that session can be
spent measuring instead of searching.

### The tool for the three that remain

`tools/macos-probe/live.swift` is written for that session specifically. Where `main.swift`
stops at creating the tap, this one starts an IO proc on the aggregate and reads what
actually comes out:

| Command | The question it closes |
|---|---|
| `flow --bundle com.spotify.client` | does audio flow through the tap, or do zeros arrive |
| `flow --bundle com.apple.Music` | does DRM-protected audio give silence — the difference from the row above is the answer |
| `ramp --bundle com.spotify.client` | does the ramp glide through a callback of its own, or does it step |

The order is not arbitrary: the first can lower the whole tier, and the last is the only
one that silences anything. The run is written up in
[`macos-measurement.md`](macos-measurement.md).

Two things the probe deliberately does **not** settle by itself. The TCC status it prints
comes from `AVCaptureDevice` and is a signal, not an answer — it is not shown that taps are
gated by the same service as the microphone, and what settles it is whether the frame
carries signal or zeros. And `GLIDER` in the ramp's output means the callback spacing and
gain steps stayed even, which is bookkeeping. Whether it *sounded* even exists only in the
ear of whoever ran it, and the outcome is both.

### What the live probe measured before it reached hardware — 2026-08-09

Two things fell out of merely getting it to run in CI, and both are measurements.

**The tap's format is 48 000 Hz, 2 channels, 32-bit float.** Read off the aggregate
device's input. That is the format the duck has to render on, and it confirms that the
sample reading may assume Float32 — but it is read against a virtual output, so it is not
shown that the format is the same against real hardware.

**`AudioDeviceStart` against an aggregate built on `Apple Virtual Sound Device` never
returns.** The tap is created, the aggregate is created, the format is read — and then the
call stands still until something kills the process. That makes the IO path impossible to
try in CI, and `rig` exists for it: build, read, tear down, without starting.

It says nothing about real hardware, where an output has a clock. But it says something
about what is worth suspecting first if `flow` hangs on a Mac: it is `AudioDeviceStart`,
and the probe prints the line before the call for exactly that reason.

**The watchdog was already there, and it was not enough.** It was armed after the start and
therefore assumed the start returns. In `ramp` mode the tap had already silenced the
target's audio when the call stuck, and then there was no way back at all — precisely what
rule 1 forbids, found in CI instead of on somebody's machine. The deadline now counts from
before the rig is built, and tears down even when CoreAudio never answers.

CI builds it and runs `list` and `rig --global`. That tries the tap, the aggregate, the
format read and the teardown. The IO proc, the sample reading and the report stand outside
and are verified first on hardware — which is worth knowing when something breaks there.
