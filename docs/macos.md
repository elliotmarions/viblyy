# Viblyy Desktop for macOS

The Windows app, cloned for the Mac. Decided 2026-09-28: built in .NET with Avalonia on the
same shared code as the Windows app, music turned down through AppleScript first, and
distributed as a download from viblyy.com rather than through the Mac App Store. Everything
is built from Windows and in CI; the only Mac in the project is an old one.

Why the tier looks the way it does — no per-app volume on macOS, what process taps can and
cannot do — is in [`architecture.md`](architecture.md#platform). This file is the plan and the
state of the build.

## Shape

```
desktop/Viblyy.Core   net10.0, shared   TurnTracker, TurnLoop, transcripts, Codex, hooks,
                                        Signal, account, texts, settings, the duck journal
desktop/Viblyy        net10.0-windows   WASAPI + SMTC, UIA watchers, named pipes, the tray
desktop/Viblyy.Mac    net10.0, Avalonia AppleScript players, Unix socket, the menu bar
```

What the shared code needs from the system it runs on is given to it by each app's Program
before anything is read:

| | Windows | macOS |
|---|---|---|
| Choices (`SettingsStore`) | `HKCU\Software\Viblyy` | `~/Library/Application Support/Viblyy/settings.json` |
| Files (`AppPlatform.DataFolder`) | `%LOCALAPPDATA%\Viblyy`, or the package's LocalState | `~/Library/Application Support/Viblyy` |
| The account's tokens (`AppPlatform.Secrets`) | DPAPI | a key in the login Keychain, AES-CBC + HMAC on disk |
| Hooks to app | named pipe `viblyy-<SID>` | Unix socket `inbox.sock` in the folder above, 0700 |

## What the first version does

- **Claude Code**, through the same hooks as on Windows (`viblyy hooks install`, or Connect
  Claude Code in Settings), and its transcript for "As it arrives".
- **Codex** and the ChatGPT app's Work mode, through `~/.codex/sessions`, as on Windows.
- **Spotify and Apple Music** (iTunes before macOS 10.15) are turned down to the chosen share
  of their own volume over 900 ms, or paused, and brought back when you send. The same rules
  as on Windows: a volume moved by hand while down is left where the hand put it, only what
  Viblyy paused is played again, and a duck a crash left is put back at the next start
  (`DuckJournal`, `Recovery`).
- **Claude Desktop**, its chat and its Code tab, through the Accessibility API, once macOS
  allows it. Measured on a Mac on 2026-10-04, shown, behind another app and minimised: see
  [Claude Desktop on the Mac](#claude-desktop-on-the-mac).
- **The ChatGPT app's Chat mode is not followed on a Mac** at the launch. Its watcher is
  written, and on the first Mac with the app (2026-10-05, in English) none of the Windows
  app's button names was found: Settings said to use the app in English or Swedish. The
  watcher is not started (`MacHost.FollowChatGptChat`) until the Mac app's names are
  measured with `viblyy look buttons` ([The ChatGPT app on the Mac](#the-chatgpt-app-on-the-mac)).
  Its Work mode is followed all the same, through Codex's files.
- **Music in Chrome** follows through the extension, as it does without the app today, and
  with "Link with Viblyy Desktop" on, both ways, as on Windows: the extension's ducks move
  Spotify and Music, and the app's move the tabs. The relay is the same code as on Windows
  (`NativeHost` in Core); it reaches the app through the inbox socket and a second one,
  `outbox.sock`, beside it. At every start the app writes `com.viblyy.desktop.json` into
  `NativeMessagingHosts` of each Chromium browser that is installed (Chrome and its channels,
  Chromium, Edge, Brave, Vivaldi, Arc), since each reads only its own folder on the Mac.
- The menu bar, since 2026-10-05: the Windows flyout's things as the icon's menu
  (`MenuBarMenu`) — what the music is doing and who answered, the player and its level,
  Music back up now, Pause Viblyy (an hour, until tomorrow, until resumed), up to four
  sessions and Follow, then Open Viblyy, Settings and Quit. A menu rather than a panel:
  Avalonia gives a Mac's status item a menu and no click of its own
  (`native/Avalonia.Native/src/OSX/trayicon.mm` sets the menu and nothing else), so a panel
  under the icon would need an NSStatusItem of Viblyy's own. No Dock icon.
- **Run from the disk image**, or from a copy macOS has translocated, the app writes its own
  path nowhere — not the browsers' manifests, not Claude Code's hooks, not the login item —
  and Settings is one card, Move Viblyy to Applications (`RunsFrom`). Both happened within
  minutes on the first Mac, 2026-10-04: opened in the image's window the app ran from
  `/Volumes/Viblyy/Viblyy.app`, and a quarantined copy that Finder had not moved ran from
  `/private/var/folders/…/AppTranslocation/<id>/d/Viblyy.app`; each wrote that path into
  Chrome's manifest.
- **Open at login names the app.** The LaunchAgent carries `AssociatedBundleIdentifiers` with
  the app's bundle id. Without it System Settings → General → Login Items, and the "Background
  Items Added" notice at the first start, show the name in the Developer ID certificate — a
  person's name — where "Viblyy" belongs (told of a friend's Mac, 2026-10-11). An agent written
  by an earlier build is written again at the next start (`LoginItem.Refresh`). **Not yet seen
  on a Mac**: Apple's forums say macOS can keep the old name for an agent it has already
  listed, so check both a Mac that never had Viblyy and one that had 0.1.0.
- **Updates, told and not installed.** The app is a download, so nothing updates it. Once at
  the start and once a day it reads `https://viblyy.com/mac/latest.json`
  ([`site/mac/latest.json`](../site/mac/latest.json): a version and a link on viblyy.com,
  `Updates` in Core). A newer version shows in the menu and in Settings with a button to the
  download page. The request carries no id, cookie or version; "Check for updates once a
  day" in Settings turns it off. **At each release, raise the version in that file after the
  new .dmg is on the page, never before** — `tools/verify-mac-update-feed.mjs` refuses a
  version newer than `Viblyy.Mac.csproj` builds.
- **Since 2026-10-09 the window is laid out across, as the Windows one is**
  ([`desktop.md`](desktop.md), "Across the window, never down it"): 1120 × 630 under the
  title bar, no narrower than 960 × 540, and never fitted to its page (`FitToNow` is gone).
  **Now** is the music's card on the left (`HeroCard`: the player or its track, the level,
  the state, the curve as tall as the card has room for, today's three numbers as its
  foot) and two cards on the right, the sessions (as many as the menu lists, then "and 2
  more") and today's answers (as many as fit, then "and 12 earlier"). The level, the
  curve's dot and their colour take a fade's 0.8 s; one clock in the window steps them
  (`ViblyyWindow.Move`) and stops when nothing moves. **Settings** is three pages named
  down the left, each with a line that says how it stands, and the open page's tiles:
  Music (a picture of one answer over the four choices, `HowView`), Connections, General.
  What differs from Windows, on purpose:
  - **The title and the artist, not the cover.** A Mac's players answer a script with both
    (`OsascriptPlayers.TrackAsync`, one `osascript` every three seconds while the window
    is open, to the player Viblyy last turned down, which macOS has therefore already been
    asked about). The cover would be a download from the player's own server, and the app
    fetches nothing about the music. The box holds the player's icon, and bars that move
    while the player says it is playing.
  - **No picture is drawn with a gradient**, and nothing checks whether macOS has motion
    reduced: both are left until the window has been seen on a Mac.
  - **Not built and not run**: written on a machine with no .NET SDK. `Viblyy.Mac.Snap`'s
    pictures are of the window before this until it is run again; its three tall shots are
    now the window's own 658.
  What follows describes the window as it was built from 2026-10-05, and still holds for
  its colours, its words and the setup.
- The window, since 2026-10-05, is the Windows window (`desktop.md`, "The window") under a
  Mac's title bar: the same palette, light and dark, the same type sizes, cards and words,
  and Viblyy's own glyphs, the ones the Windows window and the extension draw
  (`Viblyy.Mac/Ui`; `desktop.md`, "The glyphs are Viblyy's own"). **Now** has what the Windows page has: the headline, "Music back up
  now", the player card with the app's own icon (its `.icns`, made a PNG by `sips` once,
  under `icons` beside the log) or a tab's favicon, the one next step (`Tips`, less the
  taskbar's), today's three numbers (`DailyTotals`, kept in `stats.json`), the curve of the
  last fifteen minutes (`LevelHistory`), the sessions with Follow only this, and today's
  answers. The first start shows the **setup** there, the Windows one's five steps with a
  Mac's words (`MacText`): the Claude app for Mac, Accessibility on the Connect step, Open at
  login (turned on at the very first start, as Start with Windows is), Spotify, Apple Music
  and macOS's question in the last step. `VIBLYY_SETUP=show` opens it again on a Mac that has
  done it. Since 2026-10-08 it has the Windows setup's three changes of that day
  ([`desktop.md`](desktop.md), "Every step is as tall as the tallest"): one height for
  every step, a last step that does not read as boxes to tick, and *Play music* ticked
  before any message: while that step is open and the music has not gone
  down, the window asks every other second (`MacHost.LookForMusic`,
  `PlayerHands.PlayingAsync`) whether Spotify or Apple Music is playing, one `osascript`
  for each that is running, and at no other time. That first script is also what makes
  macOS ask whether Viblyy may control the player, so the question now comes when the step
  opens with a player running and not at the first answer. A tab's music is not known
  before an answer, so with the extension linked the panel does not call the music missing.
  **None of the three has run on a Mac**: the pictures are `Viblyy.Mac.Snap`'s, drawn on
  Windows, and the look at the players is tried only against players in memory
  (`PlayerHandsTests`).

  **Since 2026-10-11 the sign-in and the setup are laid out across the window**, as Now and
  Settings have been since 2026-10-09, and no longer a card 776 wide in its middle. The
  Windows window has the same since the same day, written the same way, and the reasons
  are in [`desktop.md`](desktop.md), "The setup is laid out across".
  - *The sign-in and the welcome* are Now's two columns (`SetupCard.Cover`). On the left
    the mark and the name (`Mark`, drawn from the icon's own stroke), the words and the
    buttons, over the brand's colour fading out of one corner. On the right viblyy.com's
    demo, running (`DemoStage`): a window with Claude in it over a player; a question is
    typed and sent and the music comes up, the answer is written a word at a time, it is
    done and the music steps back. What it shows at a moment is `DemoLoop`'s (Viblyy.Core),
    which the Windows window draws from too: the site's two questions and answers word for
    word and at its pace, held to the site by `tools/verify-demo-turns.mjs`. The player
    stands under the chat, the card being tall where the site is wide, and it says
    "Spotify" where the site says another tab, since the app turns a player down.
    `Viblyy.Mac.Snap` draws a moment of it (`DemoStage.Still`, and `--film` for ten
    pictures a second of its first turn).
    It does not yet stand still for someone who has asked macOS to reduce motion, as the
    site does for `prefers-reduced-motion`.
  - *A cover's heading and its one button stand out*, as on Windows since the same day
    and for the same reasons ([`desktop.md`](desktop.md)): the heading 40 and bold, the
    welcome's second line in Georgia's italic, both in the text's colour
    (`SetupCard.Heading`), and the one button taller, in the text's colour with an arrow
    (`ButtonKind.Cover`).
  - *Every step after the welcome* is Settings: the steps named down the left
    (`StepItem`), each with what was answered under it once it has been open and a tick
    that goes back to it, *Skip setup* at that column's foot where Settings has Quit, and
    the open step on the right with *Back* and *Next* at the bottom. The page is as tall
    as the window whatever it shows, so `SetupCard.Tallest` is gone. "When" and "What" are
    drawn by the picture over Settings' Music page (`HowView`), which moves as a tile is
    chosen; "Connect" is the tiles of Settings' Connections page, each with its state in
    the corner; the last step is the curve over the two things to do.
  - *Music in Chrome has a button, Get the extension*, in the setup's Connect step and on
    Settings' Connections page, while no browser is linked, and the Now page's tip about
    Chrome has it for its button: it opens the extension's page in the Chrome Web Store
    (`WindowText.ExtensionUrl`). The app cannot tell an extension that is not installed
    from one whose link is off, so the link is what the button follows.

  **None of this has run on a Mac either**: the pictures are `Viblyy.Mac.Snap`'s, and the
  demo has been seen as pictures of its moments, never moving in a window.

  **Settings** has every row the Windows one has that
  means something on a Mac — Claude Code's hooks, Claude Desktop (whether macOS allows
  it, and the button that asks), the ChatGPT app, Music in Chrome, what to do, when, how
  far down, Open at login (a LaunchAgent), the theme, the account, updates, the log —
  and one of its own, Spotify and Apple Music. `desktop/Viblyy.Mac.Snap` draws both pages
  and every step of the setup in both themes to PNG files with no screen: `dotnet run --project desktop/Viblyy.Mac.Snap
  -- <folder>`. With `--scale 2` they are drawn at twice the size; the picture on the site's
  Mac page (`site/img/mac-now.webp`) is `now-dark.png` drawn that way.
- The same CLI as on Windows: `viblyy`, `settings`, `quit`, `run`, `signal`, `hooks`, and
  `look`, which says what Viblyy sees of Claude Desktop's window right now.
- **The account**, as on Windows ([`accounts.md`](accounts.md)): nothing moves the music until
  someone is signed in. Sign in via browser opens AuthKit; viblyy.com/signin hands the code
  back through `viblyy://signin` (`CFBundleURLTypes` in Info.plist), which macOS delivers to the
  running app as an event (Avalonia's `IActivatableLifetime`), or the code is pasted. The
  account is confirmed every twelve hours, and signing out with the music down brings it back
  up. Sign out and Delete account are in Settings; the tokens are sealed with the Keychain key.

## What it does not do yet

In the order they are needed for the launch:

1. **Developer ID and notarization.** Apple Developer Program (99 USD a year). Without it a
   downloaded copy is opened with right-click → Open the first time, and macOS 15 hides even
   that behind System Settings → Privacy & Security → Open Anyway. The certificate is made
   (2026-10-02, valid until 2031-09-17) and in the repository's secrets: `MACOS_CERT_P12`
   (the Developer ID Application certificate as base64 .p12), `MACOS_CERT_PASSWORD`,
   `APPLE_ID`, `APPLE_TEAM_ID` and `APPLE_APP_PASSWORD` (an app-specific password from
   account.apple.com). With them `desktop-macos.yml` signs the app with the Developer ID, the
   hardened runtime and [`Viblyy.entitlements`](../desktop/Viblyy.Mac/Viblyy.entitlements),
   starts it, and on a manual run notarizes it. That start is not the test of the entitlements it was meant
   to be: GitHub's runners have system integrity protection off, and then the hardened
   runtime is enforced for no program, whoever signed it (a plain C program signed the same
   way took a library through `DYLD_INSERT_LIBRARIES`, 2026-10-02). Whether the JIT needs
   more than the two entitlements was seen on a Mac on 2026-10-04, with system integrity
   protection on: a plain program took the inserted library and Viblyy refused it, so the
   hardened runtime is enforced there, and the notarized app started, drew Settings and
   followed Claude Desktop for an evening. The two entitlements are enough.
   The certificate is made from Windows: see [Signing and notarizing](#signing-and-notarizing).
2. ~~**A .dmg**~~ — done 2026-09-29: [`tools/make-dmg.sh`](../tools/make-dmg.sh) puts the
   app and an Applications link on an image per chip, signed and notarized with the app
   once there is a Developer ID. The window it opens in — the app, an arrow,
   Applications — is written by dmgbuild from [`tools/dmg-settings.py`](../tools/dmg-settings.py)
   rather than arranged in Finder, and CI keeps a screenshot of it as `dmg-window`.
3. **Claude Desktop, measured, and the ChatGPT app's Chat mode.** Decided 2026-10-01: the Mac
   app is not released until it follows Claude Desktop the way the Windows app does. The
   watcher is written and, since 2026-10-04, measured
   ([Measured on a Mac](#measured-on-a-mac-2026-10-04)); what is left of it is in that
   section's last list. The ChatGPT app was not on that Mac, and is not measured.
   The ChatGPT app's Chat mode is written too, 2026-10-01, and waits for the same session
   ([The ChatGPT app on the Mac](#the-chatgpt-app-on-the-mac)).
   The measurement is ready to run: [`tools/macos-probe/ax.swift`](../tools/macos-probe/ax.swift)
   (built in CI by `macos-probe.yml`). On the Mac, with Xcode's command line tools:
   `swiftc -O tools/macos-probe/ax.swift -o viblyy-ax-probe`, allow the terminal under
   Accessibility, then `./viblyy-ax-probe dump` once and `./viblyy-ax-probe watch` through a
   few answers — focused, covered, on another Space, minimised. It prints only controls whose
   labels look like stop, send or cancel, the windows, the frontmost app, the walk's cost, the
   app's CPU and new files in the chat's cache; never chat text. `watch com.openai.chat` does
   the same for the ChatGPT app. Write the log's answer here before building the watcher.
4. ~~**The extension link**~~ — done 2026-09-29 (see What the first version does). The
   extension shows the switch on the Mac from 1.1.1. Not tried in a real browser yet: step 9
   below.
5. **Every other player**, through process taps (macOS 14.4+), after the measurements in
   [`macos-measurement.md`](macos-measurement.md). Until then they are not touched. **Not
   before the launch** (Elliot, 2026-10-01): Spotify, Apple Music and the browser are what
   the Mac app moves, and the page says so. SoundCloud has no Mac app of its own to ask — its
   old one is long gone, and what is called one now is a web page in a frame or someone
   else's program, none of them scriptable — so on a Mac it is followed in Chrome through
   the extension, where soundcloud.com is already on the list.
6. ~~**.NET 10.**~~ — done 2026-09-29, with Avalonia 12.1: .NET 8 is supported until 10
   November 2026 and .NET 9 no longer, so the whole desktop side moved. **What it means for
   Macs:** Microsoft supports .NET 10 on macOS 15, 26 and 27 only, while its binaries ask for
   macOS 12 (read from them on 2026-09-29; `pack-macos.sh` writes that into
   `LSMinimumSystemVersion`). So the app starts on macOS 12 and later, and is *promised* for
   macOS 15 and later — that is what the download page says (Elliot's choice, 2026-09-29).
   On Windows, .NET 10 supports Windows 11 and the Windows 10 editions still in support.

## Claude Desktop on the Mac

Built 2026-10-01, ahead of its measurement, so that the first session with a Mac is spent
reading a log rather than writing code. Everything below that is not marked measured is the
Windows answer taken over.

**How it is read.** `ClaudeDesktopWatcher` in `Viblyy.Mac` is the Windows watcher with the
Accessibility API where that one has UI Automation. The app is found by where it runs from
(`…/Claude.app/Contents/MacOS/Claude`; Claude Code is a `claude` too). `AXManualAccessibility`
is set on it, since Electron builds its tree only for a client that asks. Every half second
(0.15 s while someone types) the windows that are up are walked for four buttons, by the
names measured on Windows (`ClaudeDesktopLabels` in Core): "Stop response" and "Send message"
in the chat, "Stop" and "Send" in the Code tab. What is seen goes to the same
`StopButtonTurns` as on Windows.

**What is never read.** Of every element only its role; a label only of buttons
(`AxButtons`, and its test "Only a button is asked what it is called"). No `AXValue`
anywhere. The conversation is static text in the same tree and is passed over.

**No window on screen** — minimised, hidden with Cmd+H, or closed with the app still
running — is one state, the Mac's "minimised". The end of an answer then comes from the
chat's cache on disk, the same files as on Windows under
`~/Library/Application Support/Claude/IndexedDB/https_claude.ai_0.indexeddb.blob`
(`ChatCacheFiles` in Core, shared by both apps), and from Claude Desktop's CPU behind it.

**The permission.** System Settings → Privacy & Security → Accessibility. macOS never asks
by itself: Settings → Claude Desktop → Allow in System Settings makes it ask once and opens
the list. Until it is allowed the watcher waits and says so in the log, and everything else
works. The permission is kept per signature, so an ad hoc build has to be allowed again
after every build; a Developer ID build keeps it. No entitlement is needed: the app is not
sandboxed.

**What was not measured when it was written, in the order the probe answers them**
(`tools/macos-probe/ax.swift`, and `viblyy look` for the app's own reading of the same
window). The answers of 2026-10-04 are in [Measured on a Mac](#measured-on-a-mac-2026-10-04):

1. The buttons' names and roles in the Mac's tree, and whether `AXDescription` or `AXTitle`
   carries them. The watcher reads the first and then the second, of `AXButton`,
   `AXMenuButton` and `AXPopUpButton`.
2. What the tree does behind another window, on another Space and in full screen. On
   Windows it stood still only while minimised; the ChatGPT app's stood still when covered
   too. The watcher treats covered as shown. The other reading is built and off: with
   `Covered` tuned to `still`, a Claude Desktop that is not the app in front has its button
   read as usual and its CPU may end the turn, as for the ChatGPT app on Windows.
3. What a walk costs. The log says the first one ("a look is N elements in M ms") and every
   slow one; a look is never made more often than it takes, and a tree over 20 000 elements
   is given up on. If a long conversation makes it slow, the walk has to start nearer the
   composer rather than at the window.
4. Whether the cache gets its file when an answer ends with no window shown.
5. The CPU's shape. `MinimisedAnswer`'s numbers are from one Windows machine with 12 cores;
   on Apple silicon the streaming band is likely elsewhere.
6. Claude Desktop in another language than English: the names are English, as on Windows.
   Viblyy says so there and here (`ClaudeLanguage`, in Core): Settings' Claude Desktop row
   and the log. What is taken over from Windows is where the choice is kept
   (`~/Library/Application Support/Claude/config.json`, `locale`) and the list of
   translations; the system's languages are read from `defaults read -g AppleLanguages`.

**Trying another answer without a build.** Every name and number above can be set in
`settings.json` beside the log, under `ClaudeDesktop.*` (`WindowTuning.cs` lists
them: the four buttons' names, the roles, the two intervals, the CPU's shape, `Covered`,
`Minimised`; the ChatGPT app's are the same under `ChatGpt.*`).
They are read when the app starts, and the log says which were taken from the file.
`tools/mac-session.sh tune <key> <json>` writes one and restarts the app; `untune` takes
them all out. What a measurement settles goes into the code, and the file is emptied.

**The session itself** is run through [`tools/mac-session.sh`](../tools/mac-session.sh):
`check` says what is on the Mac and what Viblyy sees; `record <name>` writes down the
players' volume at each change, Viblyy's log and the probe's view of the window, with
notes typed as it runs, since nobody hears the music over a remote screen; `pack` makes one
file of it to take home. CI runs it on the runner at every run.

**What CI shows.** `viblyy look` runs on both chips on every run: the calls load and
answer. On a manual run Claude Desktop is installed on the runner and started signed out,
and looked at through the app and through the probe — the real tree through the real
calls, with no chat in it.

**Measured there, 2026-10-01** (macos-latest, Apple silicon, Claude Desktop 1.46388.4,
signed out): the runner is allowed Accessibility; the app is found by its path;
`AXManualAccessibility` is accepted; the sign-in window is 37 elements, walked in 29 ms,
with none of the four buttons in it, as it should be. The first try stood still for ten
minutes, on `open` waiting for Gatekeeper and not on the look; the look got its two-second
limit all the same, and a look given up on counts as no look. That is all a signed-out
window can say: the list above stands until a Mac with a chat in it.

### Measured on a Mac, 2026-10-04

One Mac: Apple silicon with 8 cores, macOS 26.6.2 (25G83), system integrity protection on,
Claude Desktop 2.19675.0 in English on a system in Swedish, Spotify, and the notarized
Viblyy 0.1.0 of run 37199405133, dragged to Applications. The session was a Code tab
session in Claude Desktop itself, so every answer in it was a turn to follow. Times are the
Mac's own clock, from `viblyy.log` and `tools/mac-session.sh record`.

**The names are the Windows names.** `AXButton` with `AXDescription`: "Stop response" and
"Send message" in the chat, "Stop" and "Send" in the Code tab; a send button with nothing
to send is there and disabled. Nothing had to be tuned.

**A look** is 320–500 elements in 37–73 ms (the probe, which reads more, 630–750 nodes in
40–80 ms). The first look after `AXManualAccessibility` is set sees 15 elements: the tree
is built a moment later, as `Describe` already waits for.

| | Sent | Answer done | Music down | By |
|---|---|---|---|---|
| Code tab, shown | — | 22:26:47.5 | 22:26:49.9 | hook, and the button 0.16 s after it |
| Chat, shown | 22:30:14.9 | 22:30:31.7 | 22:30:34.1 | button |
| Chat, behind Spotify's window | 22:31:01.6 | 22:31:12.3 | 22:31:14.7 | button |
| Chat, minimised | 22:37:50.1 | 22:38:12.5 | 22:38:14.9 | CPU |
| Chat, minimised | 22:38:56.8 | 22:39:20.7 | 22:39:23.0 | CPU |
| Code tab, minimised | — | 22:47:48.7 | 22:47:51.6 | hook; the session's file said so at 22:47:51.9 |

- **Behind another app's window the tree goes on moving**: the stop button went 10.7 s
  after the send, with Spotify in front. Covered is shown, the Windows answer, and
  `Covered` stays as it is.
- **Minimised, the tree stands still**, as on Windows: the probe had "Stop response"
  standing from 22:31:37 until the window came back at 22:32:24, and it went in that same
  look.
- **The CPU, minimised**, in percent of the whole machine, a second at a time: up to 1.3 for
  the first seconds after the minimise, 0.15–0.50 while the answer streamed, one
  second at 7.6 and at 1.1 at its end, then 0.05–0.15. `MinimisedAnswer`'s Windows numbers
  ended both answers, 22 s and 24 s after the send. The margins are thin: streaming read
  0.15–0.17 for single seconds, which is the quiet level. Two answers of four hundred
  words on one Mac; a long one, one with a web search, and an Intel Mac are not measured.
- **The probe hides that step.** With `viblyy-ax-probe watch` running beside Viblyy the
  same answer read about 1 % throughout (0.7–1.6), before and after its end, and was never ended:
  serving the probe's walks is Claude Desktop's own CPU. A minimised answer is measured
  with `VIBLYY_NO_PROBE=1 tools/mac-session.sh record`.
- **There was no chat cache.** `IndexedDB/https_claude.ai_0.indexeddb.blob` did not exist,
  before or after five chat answers; `https_claude.ai_0.indexeddb.leveldb` beside it did.
  Chromium writes a value as a file of its own only when it is large, so on a Mac where
  the chat has hardly been used the cache is inside the database, and the CPU is all there
  is. `ChatCacheFiles` looks for the folder once, at the start: one that appears later is
  not read until Viblyy is started again.
- **The Code tab's session files are there**: `claude-code-sessions` under Claude Desktop's
  folder, and `completedTurns` went up 3.2 s after the hook's turn-end, minimised. The Mac
  watcher reads them since that day (`CodeSessionFiles`, as on Windows since #150).
- **Claude Code's hooks fire for a local session in the Code tab**, within half a second of
  the button either way and nearly always before it. The tracker took the two for one turn
  each time.

**The players.** Spotify went 41 → 6 over the ramp and back within 1.1 s of the send.
macOS asked once whether Viblyy may control Spotify, and the first duck waited 3.8 s on
that question. Spotify reads one lower than it is given at most levels (given 48–52 it
read 47–51; given 40, 60 or 100, what it was given), and three answers took it 52 → 51 →
50 → 49: the restore now gives one more when the level reads one short (`LandAsync`), and
three answers with that build read 48, 6, 48 each time. With the same build, through
`viblyy signal`: a volume moved by hand to 30 while down was left at 30; `quit` with the
music down put it back to 48 first; under Pause, Spotify was paused and played again; and
after `kill -9` with the music at 6, the next start put it back to 48 from the journal.

**The day after, 2026-10-05**, with the notarized build of `main` at b0e8867 (run
37296509329), which has what the first day changed:

- **Opened in the image's window**, it ran from `/Volumes/Viblyy/Viblyy.app`, logged
  "running from a disk image", left Chrome's manifest byte for byte as it was, and its
  window held one button, Quit Viblyy, and three texts — read through the probe
  (`viblyy-ax-probe dump com.viblyy.desktop`), not seen by a person.
- **Replacing the app in Applications kept the Accessibility permission**: the new build
  said "allowed to read Claude Desktop's window" at its first start, with nothing turned on
  again. The permission follows the Developer ID, as written above.
- **Hidden is "no window shown".** Claude Desktop hidden as Cmd+H hides it (`AXHidden` set
  from outside) at 12:33:15 and shown again at 12:33:21: the watcher said "no window
  shown" and "window shown" at those two looks. No answer ended while it was hidden.
- **A hook from a terminal reaches the app.** Claude Code 2.1.286 started with `-p` in a
  terminal sent turn-start and session-end. It was not signed in there, so no answer and
  no turn-end came of it. A whole turn in a terminal was tried the day after.

- **The screen locked is "no window shown" too**, since that day. Locked, Claude Desktop
  answers a question about what is under it with itself, and that with itself again, each
  time beside its whole menu bar: one dump at 12:46 was 81 applications deep, 18 374 menu
  items, 20 558 elements, 1.2 s to walk; it was there at the first look after the screen
  locked and gone at the first after it opened. Viblyy's look stopped at its 20 000 every time and waited
  five seconds for the next. It cost Claude Desktop little — a median of 1.5 % of a core
  over three minutes locked, with Viblyy and one more look every five seconds — so the
  80–100 % of the first day, with the probe walking beside it, was the probe's. Now the app is not asked while the session says the screen is locked
  (`CGSSessionScreenIsLocked`, absent with the screen open and 1 with it locked), and the
  walk does not go into an `AXApplication`. Tried locked, both builds side by side: the
  old one "20000 elements in 844 ms, given up on", the new one "no window shown", and 358
  elements in 68 ms once the screen was open again. An answer that ends while locked then
  ends as a minimised one does; none was tried.

- **The extension's link, both ways** (step 10), with the extension 1.1.1 of `main` loaded
  unpacked in Chrome and "Link with Viblyy Desktop" on: the log said "a browser is
  listening (1)". An answer in the Code tab ended at 12:56:07, the app decided the duck at
  12:56:08.308, the browser answered "tabs YouTube music" at 12:56:08.386, and Spotify
  went 40 → 6 a second later; the person at the Mac heard both go down. The other way, an
  answer on claude.ai in Chrome at 13:33:50 took Spotify 53 → 8 within 1.2 s, the next send
  brought it back to 53, and so again at 13:34:14. Once more with Spotify paused, so that
  only the tab was heard: down at the duck of 13:37:30 ("tabs YouTube music" 84 ms after
  it), and up again at the send of 13:37:40, to where it had been. The extension says
  nothing back at a restore, so that half is a person's ear and not the log. After the app was replaced in
  Applications by the next notarized build, the browser was listening again three seconds
  after its start, with nothing done in Chrome.

- **Apple Music**, playing at 100 with Spotify paused: 100 → 15 at 13:43:20, 1.4 s after
  the duck was decided, and back to 100 at 13:43:52.8, 1.3 s after the send. Music reads
  what it is given, so nothing had to be given one more. macOS did not ask then whether
  Viblyy may control Music. The likely reason is that it had asked the day before: a duck
  reads every listed player that is running, playing or not, Music was running and
  stopped at the first duck of 2026-10-04, and that duck waited 3.8 s. Nobody wrote down
  how many questions there were.
- **"As it arrives", for Claude Code.** Chosen in Settings at 13:44:30 ("duck at:
  on-response-start" in the log). An aside before a tool call, and fifteen seconds of the
  tool, moved nothing. The answer that ended the turn was written to the transcript at
  13:45:32.143, the duck was decided in the same millisecond, Music read 15 at 13:45:33.6,
  and the hook's turn-end came at 13:45:33.694: 1.55 s after the answer, inside what
  Windows measured (0.25–1.64 s). One turn, in the Code tab.

- **The Code tab's window in five states**, the same day, macOS 26.6.2, Claude Desktop
  2.19675.0, a local session with its hooks, Spotify at 53. Each turn ended in the state:

  | The window | Viblyy's look | The hook's end | Spotify at 8 | The watcher's own end |
  |---|---|---|---|---|
  | On another Space | no window shown | 14:10:11.705 | 14:10:14.072 | the session's file, 3.3 s after the hook |
  | Full screen | shown, 953 elements | 14:13:32.088 | 14:13:34.449 | the button, 0.3 s after |
  | Closed, the red button | no window shown | 14:18:54.751 | 14:18:57.104 | the session's file, 3.4 s after |
  | Hidden, Cmd+H | no window shown | 14:23:56.242 | 14:23:58.564 | the session's file, 3.5 s after |
  | The screen locked | no window shown | 14:26:32.555 | 14:26:34.956 | the session's file, 3.3 s after |

  So another Space is one more "no window shown", and full screen is a window like any
  other (`AXFullScreen` true, 1710 × 1073 under a strip 34 high that is a window of its
  own). The person at the Mac heard the music go down all five times, and the next send
  brought it back to 53 in 1.5 s. Coming back to the window moved nothing: "stop button
  gone" in the catch-up after "window shown", each time. The hook ended every one of
  these; what the last column says is when a session with no hook would have ended.
  Asked for Cmd+W, the window stayed up, without either button for seventeen seconds (the
  next point), so closed was done with the red button. What Cmd+W does in the Code tab
  was not looked at.
- **The button goes mid-turn, and that was taken for an end.** In a turn that ran from
  14:13:46 to 14:17:12 the Code tab's stop button went at 14:14:36 and showed at 14:14:53
  (611 elements, neither button: the session was not the view), and went again at 14:14:58
  and showed at 14:15:19, with "Send" in its place while the next message was typed. Spotify
  went 53 → 8 both times and came back when the button did, under the hands of the person
  typing. The first time the button goes in a local session's turn the tracker knows it for
  the hook's twin; the next time it showed it was a cloud session's turn, and its going an
  answer. Since that day the tab gives way for the whole of its twin's turn
  (`TurnTracker.TwinHeld`). A session in the cloud has no hook to say otherwise, and is
  not tried: typing mid-turn there most likely still ducks.
- **The same, with the change in the app.** Build 81 (run 37310769729, notarized, from
  `test/mac-staging-signin-do-not-merge`: `main` with Staging's client id), put over the
  one in Applications and started at 14:49:24. Accessibility was still allowed, and the
  browser was listening half a second after the start. In a turn from 14:49:46 to 14:53:33
  the button went at 14:52:37.8 with "Send" in its place, showed at 14:52:54.9, went at
  14:53:01.1 and showed at 14:53:04.0, as text was typed and taken out again. Spotify
  stayed at 53, heard and in the log, and went to 8 at the hook's end as usual.
- **The sign-in** (step 3), with that build, since `main`'s has the account off. Sign-in
  opened in the browser at 14:49:27.3, Google was chosen, the browser asked whether to open
  Viblyy and was allowed, and the app said "signed in as …" at 14:49:38.1: 10.8 s, with no
  code copied. macOS hands `viblyy://signin` to the app in Applications. Once more
  afterwards the same way, 14:55:00.7 to 14:55:17.1. This is WorkOS's Staging; Production
  does not exist yet (`accounts.md`).
- **Signed out while the music was down** (step 7). Down at 14:53:35 after an answer,
  53 → 8. "Sign out" at 14:54:27.135: the restore was decided the next millisecond and
  Spotify was at 53 again at 14:54:28.6; `account.dat` was gone. The next turn, 14:54:39
  to 14:54:50.9, began with "not signed in: the music stays where it is", and Spotify
  stayed at 53 through its end, heard and in the log. Signed in again, the next send said
  "signed in: the music follows the answers again".
- **A whole Claude Code turn in a terminal**, with the Claude Code 2.1.286 that comes with
  Claude Desktop, started by its path in Terminal and signed in with `/login`. The music
  was down from the last answer. The send's hook came at 15:00:46.721 and Spotify was back
  at 53 at 15:00:48.9; the answer was short, and the turn-end came at 15:00:47.748, so the
  duck was decided at 15:00:48.948 and Spotify was at 8 at 15:00:50.1. The person at the
  Mac heard it go down. The session was a new one (`047d27db`, in the home folder) beside
  the Code tab's, and each was followed on its own.
- **The chat in the same five states**, the same day and build. That Mac has no chat
  cache, so with no window shown the end is the CPU's (`MinimisedAnswer`), with the Windows
  numbers. A story of 600 words each time; "ended" is the last second of work in Claude
  Desktop's CPU, a second of 1.2–1.9 % and then idle, since nothing else there says it.

  | The window | Sent | Ended | "looks done" | Spotify at 8 |
  |---|---|---|---|---|
  | On another Space | 15:12:53.4 | not known | 15:13:36.8 | 15:13:39.1 |
  | Full screen | 15:15:06.3 | 15:15:34.8, the button | — | 15:15:37.2 |
  | Closed, the red button | 15:16:38.6 | 15:17:09 | 15:17:14.9 | 15:17:17.3 |
  | Hidden, Cmd+H | 15:18:10.5 | 15:18:40 | 15:18:43.7 | 15:18:46.1 |
  | The screen locked | 15:19:29.2 | 15:20:01 | 15:20:11.6 | 15:20:14.0 |

  The music went down all five times, heard, and the answer was whole each time the window
  came back. Closed, hidden and locked, the CPU has the Windows shape: 0.23–1.15 % while
  it streams, for about as long as the same story took on screen (28.5 s), and 0.03–0.19 %
  after.
  On another Space it did not: 26 s at about 0.1 %, then 0.33–1.21 % for eleven, and the
  end 43 s after the send. Whether that end was late is not known. Hidden and locked, the
  window went before the stop button showed, and the send was taken from the send button
  going ("sent, then the window went before the stop button showed"), each of the four
  times that day.
- **Two quiet seconds, not three.** Locked, the idle after the answer read 0.25, 0.07,
  0.12, 0.25, 0.04, 0.27, 0.25, 0.04, 0.03, 0.05: the run of three was broken twice, and
  the music went down 13 s after the answer — "a little longer than the notice on the
  phone", said the person there. With `ClaudeDesktop.Cpu` = `0.2,3,0.15,5,2` in
  settings.json, locked again:

  | The answer | Sent | Ended | "looks done" | Spotify at 8 |
  |---|---|---|---|---|
  | 600 words | 15:22:57.4 | 15:23:28 | 15:23:30.4 | 15:23:32.8 |
  | 1500 words | 15:25:58.2 | 15:27:18 | 15:27:23.0 | 15:27:25.4 |

  The phone's notice came first and the music about four seconds after it, the second
  time. These two streamed lower than the first three, 0.14–0.97 %, with single seconds
  at or under the quiet level and pairs just over it (0.16 and 0.18): two in a row under
  it and the music goes down mid-answer. It did not happen in 58 s of streaming, nor in
  the other turns replayed (`ClaudeCpuTests`). The Mac's shape is now that
  (`WindowTuning.ClaudeCpu`); Windows keeps three. Hidden and closed were not tried
  again with two.
- **A session in the cloud in the Code tab**, where no hook runs and the button is all
  there is. Shown and left alone: the button showed at 15:31:20.1 and went at
  15:32:04.6, and Spotify was at 8 at 15:32:06.9. Typed at: sent at 15:34:13.7, the
  button gone at 15:34:15.5 with the first word in the box, and Spotify at 8 two seconds
  later; back at 15:34:30.9 when the text was taken out, and the music with it; gone for
  good at 15:34:54.3. "The music went down when I wrote, which it should not." So what
  `TwinHeld` does for a local session is still wrong for one in the cloud, and the Code
  tab's reader now takes a stop button that goes with "Send" on in its place for a draft
  hiding it (`StopButtonTurns.DraftHidesStop`), on Windows too, where the tab is the same
  page but this was not measured.
- **The same session with the draft rule in the app**, build 86 from `main` (run
  37318964788). Sent at 15:52:56.1; the button gone at 15:52:59.2 with words in the box and
  back at 15:53:13.4 when they were taken out, and nothing said of either; gone at
  15:54:02.9 with the answer, and Spotify at 8 at 15:54:05.2. "Wrote, and the music was
  not turned down. It was only when the answer was done."
- **A session in the cloud, minimised, is not followed.** Sent at 15:55:48.9 and minimised
  a second later; the window back at 15:57:19.4 with the answer whole and the button
  gone in the catch-up. The music stayed at 53 throughout, and nothing was said of an
  end. A local session ends minimised on its hook, and without one on the count in
  `claude-code-sessions/…/local_<id>.json`; a session in the cloud has neither, and no
  file of Claude Desktop's was seen to change at its end. The CPU is not read for the
  Code tab, and what it looks like there, with tools running between the words, is not
  measured. It is the same on Windows (architecture.md, "Not measured: a cloud session").
- **The probe is not built on that Mac.** `swiftc` there is the command line tools' 6.3.3 and
  the SDK beside it is built with 6.4, so nothing compiles; the day's looks are Viblyy's
  own (`viblyy look`), System Events for the windows, and the log.

- **The chat, typed at mid-answer**, 2026-10-05 evening, with build 37329788819: a long
  answer in the chat, a word typed in the box while it was written, and the music went
  down under the typing. The chat's stop button gives its place to Send for a draft, as
  the Code tab's does, so the chat's reader takes the same rule since that day
  (`StopButtonTurns.DraftHidesStop`, `ChatDraftTests`), on Windows too, where the chat is
  the same page but this was not measured.
- **Claude Desktop in French**, the same evening: Claude takes the language only after
  ⌘Q and a new start, and then `config.json` says it; Now showed the notice and Settings'
  Claude Desktop row said the same.

- **A session in the cloud in the Code tab, minimised**, the same evening, Claude's CPU
  summed once a second with `ps`: sent at 17:26:40 ("read the repo and sum up each
  folder") and minimised at once; 0.1–0.5 % from 17:26:41, one rise of 20–22 % at
  17:29:48–49 and quiet again; the window back at 17:30:00 with the answer done. The work is
  on the server, so nothing streams on the Mac, and the one rise is most likely the end
  arriving. One turn with no tool steps is too little to end a turn on: a rise like it may
  come at each step of a longer one. Not followed, as before; measured again after the launch.

- **The paste-a-code way in, and deleting the account**, the same evening, with build
  37334391759 (`main` with Staging's client id, `test/mac-staging-signin-do-not-merge`):
  signed out, Sign in, Google, and the browser's question to open Viblyy answered Cancel;
  the page's code pasted in the card signed in, with the address under Settings → Account.
  Delete account, then Delete for good: the sign-in card came back, and with Spotify
  playing and an answer from Claude the music stayed up.

- **Build 129 from `main` (fe0a30e), 2026-10-19**, the same Mac (M3, arm64, macOS 26.6.2),
  installed from the notarized arm64 image with no earlier settings:
  - **Sign-in through the browser**, after the security review of 2026-10-13: the browser
    asked to open Viblyy, allowed, and signed in 11 s after the page opened
    (16:55:39.988 → 16:55:50.768).
  - **Chrome installed after Viblyy started is not linked until Viblyy starts again.** The
    start said "no Chromium browser found to register with", and nothing reached the app
    until it was quit and opened again ("registered with Google/Chrome", 17:03:16). Nothing
    in the window says so. Since that day the app looks for a browser it has not registered
    with every ten seconds while it runs (`MacNativeHost.KeepRegisteredAsync`). Tried with
    build 131 (9b3e946) the same evening, Chrome's folder renamed while Viblyy started: "no
    Chromium browser found" at 17:55:42.599, the folder back at 17:55:48, and "registered
    with Google/Chrome" at 17:55:52.603, from the same process, the manifest written again.
  - **The extension's switch**, 1.1.2 from the Web Store: linked at 17:03:50, a YouTube tab
    named at 17:06:11; off in the popup at 17:06:49 gave "Off in Chrome", the tab gone from
    the list and the music restored; on at 17:07:30 and the tab back. A turn's end turned
    the tab down and the next message brought it up.
  - **Open at login**: the "Background Items Added" notice and Login Items both said Viblyy.
  - **The wide window, seen on a Mac for the first time**: as built. A Spotify tab shows
    "Spotify" and its icon and no track, as meant. Apple Music shows the title and the
    artist, and its icon in place of a cover, as meant. Music at 2 was turned down `2 -> 1`
    and brought back `0 -> 2`. The duck's line gives the level asked for and the restore's
    the level read, so Music given 1 read 0, one lower, as Spotify reads at most levels
    (`LandAsync`). 0 is within `Tolerance` of 1, so it was Viblyy's, and Music was back
    at 2.

**Not tried on that Mac**, and so still the Windows answers:

1. Why the chat's CPU on another Space does not look like it does closed or hidden, and
   a Mac that has the chat cache.
2. Claude Desktop's CPU through more Code tab turns in the cloud with no window shown,
   ones with tool steps between the words: one turn without any was measured the evening
   of 2026-10-05, above, and an end for a minimised session in the cloud would have to be
   read from it.
3. The ChatGPT app, and an Intel Mac.

## The ChatGPT app on the Mac

Built 2026-10-01, the same day and the same way as the Claude Desktop watcher, and further
from its measurement. `ChatGptWatcher` in `Viblyy.Mac` reads the app's stop and send
buttons through the Accessibility API, under the permission Claude Desktop's watcher
already asks for, and feeds `StopButtonTurns` as the Windows watcher does. Its Work mode is
Codex and was followed from the start, through `~/.codex/sessions`; the tracker keeps the
file's turn when both see one.

The Mac app is not the Windows app. That one is a web page in a Chromium frame; this one is
its own program, drawn by macOS (`/Applications/ChatGPT.app`, `com.openai.chat`). So nothing
taken over from Windows is likely to hold as it stands, and each is set under `ChatGpt.*`
in `settings.json` (`WindowTuning`):

1. **The buttons' names.** "Stop"/"Stoppa" and "Send"/"Skicka" are the Windows app's.
   `viblyy-ax-probe dump com.openai.chat` and `watch com.openai.chat` say what the Mac's
   are, and under which role. A minute of the window shown without one known button is
   said in the log and in Settings ("Use the ChatGPT app in English or Swedish").
2. **Minimised.** A Chromium window's tree stands still while minimised, which is why the
   CPU ends a hidden answer there. An app drawn by macOS may keep its tree moving; if the
   probe shows the stop button going at the end while minimised, `ChatGpt.Minimised` =
   `read` reads it as if it were shown, and the CPU is not needed.
3. **Behind another window, on another Space.** Taken for shown. `ChatGpt.Covered` = `still`
   if it is not.
4. **The CPU's shape**, for whichever of the two above still needs it. The numbers are the
   Windows app's minimised ones, in milliseconds a second, from a four-core machine.
5. **No `AXManualAccessibility`.** That is Chromium's switch; the watcher does not set it
   for this app. If the tree turns out empty, the app is a web frame after all.
6. **Whether the tree holds the conversation as buttons.** Only a button is asked its name,
   as for Claude Desktop; if a message's own controls are buttons with the message's text
   as their name, the walk has to start nearer the composer.

`tools/mac-session.sh record` runs the probe on the ChatGPT app too when it is up, into
`probe-chatgpt.log`.

**2026-10-05, the first Mac with the app**, in English: after a minute of the window shown,
Settings said to use the app in English or Swedish: none of the Windows names was found.
AppleScript's `entire contents` over the window gave no answer in minutes. So the watcher
is off for the launch (`MacHost.FollowChatGptChat`), and `viblyy look buttons [app]`
walks the tree as the watcher does and prints every button with its role, description,
title, identifier and help, the roles counted — run from a terminal that is allowed under
Accessibility, once with words in the box and once mid-answer. Its names go into
`ChatGptShapes` for the Mac, and the watcher back on.

**2026-10-19, the app is Chromium now.** ChatGPT 26.1013.40934 on the same Mac is an Electron
app (`app.asar`, Chromium 155, `Codex Framework.framework`, bundle id `com.openai.codex`):
it took Codex in, and is a web page in a frame as the Windows app is. `viblyy look buttons`
found twelve elements, the window, eight groups and its three title-bar buttons, with the box
empty, with a word in it and mid-answer: the tree Chromium gives before it is asked for one
(point 5 above). Since then the watcher, `viblyy look` and `viblyy look buttons` set
`AXManualAccessibility` as they do for Claude Desktop, and the watcher is on
(`MacHost.FollowChatGptChat`) with the Windows names, the likelier now. The app was in Swedish.

The same evening, with build 134 (bfa5c47): `AXManualAccessibility` is not one this Chromium
takes (-25205), and the watcher still saw twelve elements. `AXEnhancedUserInterface`,
VoiceOver's way, answered -25208 and woke the tree all the same: 515 elements in 41 ms, a web
area, 73 buttons, and the send button as `AXButton` named "Skicka" in both its description
and its title. The watcher said the buttons were known again at 18:29:25, by the Windows
names. Then two answers in the chat with Apple Music playing: the stop button showed at
18:33:21.860 and went at 18:33:28.621, and Music was turned down 13 -> 2 at 18:33:30.992.
The watcher and `viblyy look buttons` ask both ways since: with build 135 (f790ce4), the app
quit and started after Viblyy, the watcher asked at 18:47:23.809 (-25205 and -25208 again),
its first look was 11 elements, and the next answer was followed with nothing else asking:
the stop button at 18:47:47.757 and gone at 18:47:53.754, and Music turned down 13 -> 2 at
18:47:56.201.

Then the window away, the same evening and build: **none of the three ended.** Behind
another window the button went only when the window was in front again, 90 s after the
send: the tree stands still there, as Chromium's does, and the watcher read it as shown. On
another Space and minimised there was no window to read, and the CPU, read off the
`ChatGPT` process alone, was 0.05–0.6 % from the send to the return; the end the window
showed then was catch-up, quiet by design. With every process in the bundle sampled once a
second (`ps`), four answers of thirteen seconds, in front, minimised, covered and on another
Space: the work is in the `Codex (Renderer)` helpers, 20–300 ms a second while it streamed
in all three hidden states (mostly 30–60) and 0–10 once it was done, about 18:58:08, 18:59:08
and 19:00:57. `ChatGPT` itself stayed at 80–100 ms behind another window, nothing written.
So the watcher reads the renderers (`ChatGptWatcher.RendererName`), by their own shape
(`ChatGptShapes.MacRendererCpuFor`: above 15 ms a second for three seconds, then three at
12 or under), and covered as still (`CoveredAs.Still`). With build 136 (de79c90), late the
same day: minimised and on another Space the end was read off the renderers while away,
"the answer looks done" at 23:41:54 and 23:42:29, twelve and thirteen seconds after the
send, and Music turned down each time. Covered it was not: the window went to and fro
while the answer streamed (covered at 23:39:55, in front at :59, covered at 23:40:00), and
by the time it stayed covered the renderers were at 0.00–0.07 % and no stream had been
seen covered, so nothing could end it. Since then the renderers are read through the whole
turn, and a stream seen in front counts for a covered end (`MinimisedAnswer.SeenInFront`).
With build 137 (09da403) covered still did not end, and the log said why: `window in front`
throughout, with Chrome in front. Asked once a second side by side (`front-app.py`, a
terminal allowed under Accessibility), `AXFocusedApplication` named ChatGPT, Finder and
Terminal in front, and for Chrome answered -25212, no value, every time; a front app not
known is taken for the watched app, so the stale tree was read as shown. The window list
(`CGWindowListCopyWindowInfo`, layer 0, front to back) named all four, Chrome too. Since
then the window list answers when Accessibility does not (`Native.TopWindowOwner`). Covered
by Finder it had ended as meant the same evening: behind at 23:59:48, the renderers at
4.3–5.5 %, the end at 23:59:52.

With build 138 (18305ad), 2026-10-20, Chrome brought in front a second after the send, twice:
`window behind another app` at 00:15:24 and 00:16:00, "the answer looks done … behind
another app" at 00:15:41 and 00:16:12, and Music turned down 17 -> 3 at 00:15:44 and
00:16:15, with Chrome still in front. So the chat is followed in front, covered, minimised
and on another Space. Not measured: a long answer with a search in it, an Intel Mac, and
the CPU that reading the renderers once a second through a turn costs.

2026-10-20, with the published 0.1.1: the app set to English (per app, under Language &
Region), started again and running with `--lang=en-US`. The chat's stop button showed at
10:58:08 and went at 10:58:13, with no Codex file in the turn, and Music was turned down
11 -> 2; the same at 10:58:23. The Windows names cover the app in both languages.

The published x64 image the same morning, on this Mac through Rosetta 2, installed for it
(`/usr/libexec/rosetta/runtime` in the process): notarized, 0.1.1, started, registered with
Chrome, followed Claude Desktop (`AXManualAccessibility` accepted) and the ChatGPT app, and
turned Music down at the end of a Claude Code turn and of a ChatGPT answer in front
(11:04:34, 9 -> 1). Minimised, nothing ended: the renderers read 0.00–0.05 % from the
minimise to the return, where the arm64 build read 0.3–1.3 % for the same. Most likely the
timebase: a process under Rosetta turns the CPU times it reads into time by its own, 1/1,
while those of the native renderers are counted in Apple silicon's ticks, 125/3 ns each, so
they read about 42 times low. On an Intel Mac both are nanoseconds, so this is the x64 image
on Apple silicon, not Intel, which is still not measured. Someone on Apple silicon who
downloads the Intel image loses every end read off the CPU: minimised, covered, another Space.
A probe built for both chips showed it the same day, beside a native busy process:
`proc_pid_rusage` counts in the chip's ticks, 24,000,000 a second, for native and translated
processes alike, while `mach_timebase_info` tells a translated one 1/1; `hw.tbfrequency` is
not translated and says 24,000,000 to both. Since then the Intel build puts the times right
by it (`Rosetta.CpuScale`), says so in the log at start, and Settings → General names the
Apple silicon download. Tried with that build (desktop-macos run 144, 77bef48) through Rosetta
the same morning: the log said the times were read x41.67, and an answer sent and minimised
at 11:35:37 read 0.66–7.30 % while it streamed, 0.00–0.01 % from 11:35:49, ended at
11:35:51 off the CPU, and Music was turned down 9 -> 1 at 11:35:54, the window still away. A button's name in that tree is
also each chat's title in the sidebar: the watcher compares names with its two lists and
keeps none, and the dump prints them, so a dump is not to be pasted anywhere. Not measured
yet: whether VoiceOver's switch costs the app CPU or changes how its windows move.

## Building it

On Windows, to check that it compiles and to run its tests:

```
dotnet build desktop/Viblyy.Mac/Viblyy.Mac.csproj
dotnet test desktop/Viblyy.Mac.Tests/Viblyy.Mac.Tests.csproj
dotnet test desktop/Viblyy.Core.Tests/Viblyy.Core.Tests.csproj
```

A pull request that changes the Mac app or `Viblyy.Core` gets the same three commands on
Linux, from [`desktop-macos.yml`](../.github/workflows/desktop-macos.yml). That is all a pull
request starts: a minute on a Mac costs ten times a Linux one, and the Mac job was 74 % of
what Actions cost (2026-10-01 to 2026-10-06, $17.80 of $24.06), 28 of its 64 runs started by
a push to a pull request.

The app itself is packed on a Mac, which in practice is the macOS runner, and only when
someone asks: Actions → desktop-macos → Run workflow, on the branch. **Do that once before
merging a pull request that changes the Mac app, its packing or its signing**, when the
pushes are done, not after each one; a run is about $0.28. It runs both test projects, packs
an `.app` for Apple silicon and for Intel with [`tools/pack-macos.sh`](../tools/pack-macos.sh)
(self-contained and a single file, since `Contents/MacOS` may hold only code; icon from
`tools/build-icons.mjs`; signed inside out with the hardened runtime, ad hoc until there is
a Developer ID), and starts both chips, Intel under Rosetta: the CLI answers, the app
listens, a signal arrives, the menu bar app stays up with Settings open, `quit` takes it
down. [`tools/make-dmg.sh`](../tools/make-dmg.sh) then puts each app on a disk image with a
link to Applications, and checks the mounted image: the app still verifies, and nothing
else is on it.

The run uploads the disk images as `viblyy-macos`, for two days.

## Publishing a release

The download page, [`site/mac.html`](../site/mac.html), links to
`https://download.viblyy.com/mac/Viblyy-arm64.dmg` and `…/Viblyy-x64.dmg`. The images are too big
for the site itself (a Workers asset may be at most 25 MiB; an image is about 43 MB), so they live
in a Cloudflare R2 bucket behind that address, under names that stay the same from release to
release. Each release is also kept under its version (`Viblyy-0.1.0-arm64.dmg`).

**Once, before the first release** (in the Cloudflare dashboard, Elliot's account):
1. R2 → Create bucket `viblyy-downloads` (location automatic). The free tier is 10 GB of storage
   and free downloads; R2 asks for a payment method before it can be turned on.
2. The bucket → Settings → Custom Domains → Connect `download.viblyy.com` (the zone is already in
   the account, so the DNS record is made for you). Leave the r2.dev address off.
3. My Profile → API Tokens → Create Token, with the permission *Account · Workers R2 Storage ·
   Edit* for this account only. Add it to the repository's secrets as `CLOUDFLARE_API_TOKEN`, and
   the account id (on the dashboard's right-hand side) as `CLOUDFLARE_ACCOUNT_ID`.

**Each release:**
1. Raise `<Version>` in `desktop/Viblyy.Mac/Viblyy.Mac.csproj` and merge it.
2. Actions → desktop-macos → Run workflow on `main`, with *Publish* ticked. It packs, starts,
   notarizes and publishes; it refuses without a Developer ID or off `main`.
3. Check both links download, then raise `version` in `site/mac/latest.json` and merge it. The
   copies out there are told about the new version from that moment, and not before. In the
   same change, add the version to [`site/changelog.html`](../site/changelog.html), under
   "Viblyy for Mac".

## Signing and notarizing

Once, after the Apple Developer Program membership is active, and all of it from Windows. Apple's
own way to make the certificate is Keychain Access on a Mac, which only makes a key and a signing
request; [`tools/developer-id.sh`](../tools/developer-id.sh) does the same with openssl in Git Bash.
It keeps everything in `%USERPROFILE%\viblyy-signing`, never in the repository.

1. `tools/developer-id.sh csr <your Apple ID email> "<your name>"` makes the private key and
   `developer-id.certSigningRequest`.
2. developer.apple.com → Certificates, IDs & Profiles → Certificates → +, choose **Developer ID
   Application** and **G2 Sub-CA**, upload the request, and download the certificate. Only the
   account holder may make one, and there can be five at most; it is valid for five years.
3. `tools/developer-id.sh p12 <the downloaded .cer>` checks that it is a Developer ID
   Application certificate, made from that key, signed by Apple's G2 intermediate, and packs key,
   certificate and intermediate into `developer-id.p12` with a password of its own (3DES and
   SHA-1, which every macOS imports; CI's step "The .p12 from developer-id.sh imports" checks
   the shape on a Mac with a throwaway authority).
4. Make an app-specific password at account.apple.com → Sign-In and Security → App-Specific
   Passwords, and look up the team id (ten characters, developer.apple.com/account →
   Membership details).
5. `tools/developer-id.sh secrets` asks for the Apple ID, the team id and that password, and sets
   the five secrets with `gh`, each on stdin.
6. Actions → desktop-macos → Run workflow on `main`. That run signs with the Developer ID,
   starts both chips, and notarizes and staples both apps and both images. The runner does not
   enforce the hardened runtime (system integrity protection is off there, and the run says
   so), so a start that works there does not show that the entitlements are enough. If the
   notarized app crashes at start on a real Mac, the JIT needs an entitlement that
   `Viblyy.entitlements` leaves out: add the one the crash names, and only that one.
   "Invalid credentials" (401) from notarytool means the Apple ID or the app-specific password
   in the secrets is wrong: run `secrets` again.

**Back up the `viblyy-signing` folder** (a USB stick or a password manager's file store): the key
in it is what signs as you. Losing it means a new certificate; leaking it means revoking it at
developer.apple.com and signing a new release with a new one.

## Testing it on a Mac

1. Download `viblyy-macos`, open the `.dmg` for the Mac's chip (`arm64` for Apple silicon,
   `x64` for Intel; `uname -m` says which), and drag Viblyy onto Applications.
2. Right-click → Open, and Open again in the warning. Settings opens on Sign in to Viblyy,
   and the icon is in the menu bar.
3. Sign in via browser. After the web page, the browser asks whether to open Viblyy: allow it,
   and Settings shows the settings with "Signed in as …" at the bottom. If Viblyy does not open,
   Copy code on the page and Paste code in Viblyy. Either way is worth noting — whether macOS
   hands the link to the app is the part that cannot be checked in CI.
4. Connect Claude Code in Settings. `~/.claude/settings.json` gets the hooks with the app's
   path in them.
5. Play something in Spotify, send Claude Code a message, and wait for the answer. The first
   time, macOS asks whether Viblyy may control Spotify: allow it. The music goes down; send
   the next message and it comes back.
6. Try Apple Music, Pause, and As it arrives the same way. Move the volume by hand while the
   music is down: it must stay where you put it.
7. Sign out while the music is down: it comes back up, and the next answer moves nothing.
8. Quit from the menu bar while the music is down: it comes back first.
9. Claude Desktop. Run `tools/mac-session.sh check` in a terminal first (or
   `…/Viblyy.app/Contents/MacOS/viblyy look`): it says whether Accessibility is allowed,
   whether the chat cache is there, and what Viblyy sees. Run every step below inside
   `tools/mac-session.sh record <name>`, one name per step.
   Then Settings → Claude Desktop → Allow in System Settings, turn Viblyy on in the list, and
   look again with a chat open: `stop no, send no` with an empty box, `send yes` with text
   in it, `stop yes` while an answer streams. If the names differ, `viblyy-ax-probe dump`
   says what they are. Then with music playing: an answer with the window in front, behind
   another window, on another Space, minimised, hidden (Cmd+H) and closed (Cmd+W), and one
   with a web search in it, minimised. The log says which of button, cache and CPU ended
   each. The Code tab the same way, with a session in the cloud.
   Then the ChatGPT app's Chat mode through the same states, after
   `viblyy-ax-probe dump com.openai.chat` has said what its buttons are called.
10. In Chrome, turn on "Link with Viblyy Desktop" in the extension's settings: it says On,
   with nothing to do. Play Spotify, and let an answer finish on claude.ai: Spotify goes down.
   Then play something in a tab, and let Claude Code answer: the tab goes down. The log
   says `registered with Google/Chrome` at the start and `a browser is listening` when the
   switch is on.

Write what happened into this file, with the Mac, the macOS version and the chip, the way the
Windows measurements are written into `desktop.md`. The first time, 2026-10-04, is in
[Measured on a Mac](#measured-on-a-mac-2026-10-04): steps 1, 2, 4, 5, 8 and most of 9 were
done, and 6 and 10 the day after. Steps 3 and 7 were done that second day too, with a
build that has Staging's client id, since the account is off in `main`'s.
Step 1 went wrong before it went right — the app was opened in the image's window — which
is what `RunsFrom` is for. The log is in
`~/Library/Application Support/Viblyy/viblyy.log` (Settings → Open the log).
