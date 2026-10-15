# The Windows app

Viblyy Desktop, `viblyy.exe` — the half of Viblyy that reaches what the browser cannot:
Claude Code, the Claude desktop app, and music in any program. It is in the Microsoft Store
(ID 9MZ572TK9D35, 1.0.1.0 live). The extension is the other half; each works alone, and
since 2026-09-23 they are linked through Chrome's Native Messaging when both are installed
and the extension's "Link with Viblyy Desktop" is on — see
[The browser, through the extension](#the-browser-through-the-extension) and
[And back](#and-back-the-tabs-follow-the-app). Why the link has the shape it has, and the
one that was removed on 2026-09-03, is in
[`architecture.md`](architecture.md#two-products-one-boundary).

`vibly-probe.exe` is the measurement tool the app grew out of, and still the one the
measurements below were taken with. This document began as what survived of `protocol.md`,
the WebSocket the extension spoke until 2026-09-03; the app's own behaviour was kept, and
the app was built on it.

## What it can do today

`viblyy.exe` is the app. Started with no arguments — a double-click, or Windows at login —
it sits in the notification area:

```
viblyy               The app, in the notification area (the same as `viblyy tray`)
viblyy settings      The same, opening on Settings
viblyy flyout        The same, opening the flyout by the clock
viblyy quit          Quits the running app, putting the music back first — never kill it
viblyy run           The same app in a console, printing every signal and decision
viblyy signal <event> --source <name>   What a hook calls
viblyy hooks         The Claude Code hooks, with this exe's path in them
viblyy hooks install Writes them into ~/.claude/settings.json, as Connect in the window does
```

Started by Chrome with the extension's origin as its argument, the same exe is the Native
Messaging relay instead (`NativeHost`); nobody starts it that way by hand.

The icon says what the music is doing without a click: the mark while it plays, the curve
dropped and low while it is down, the mark on a muted plate while Viblyy is paused. While
Claude writes an answer and the music still plays, the mark carries a dot in Claude's colour
in its bottom right corner (2026-09-26): the drop that follows is then expected, and a person
who does not hear it still sees the answer coming. The ring around the dot is cleared to
transparent, not painted, so it takes the taskbar's own colour, light or dark. Only a session
that moves the music counts — with one chosen under *Follow*, the others working say nothing.
Paused wins over down, and down over working (`TrayText.State`). Like the other states it is
static: no flashing and no animation, as Windows' guidelines ask of notification-area icons.

The tooltip says the state first and "Viblyy" after it — "Music playing — vibly is
answering", "Paused until 22:14 — the music stays up" — so a tooltip cut at Windows' 127
characters loses the name, not the news. It is read again with the icon on the pause
clock, so the end of a pause shows without a signal.

A left click opens the flyout by the clock; a double click opens the window.

The tray's menu opens the window (*Open Viblyy*, first and bold), says whether the music is
down and for which folder, brings it back up by hand, pauses Viblyy for an hour, until
tomorrow or until resumed, chooses which sessions move the music (every one, or one — see
[Several sessions at once](#several-sessions-at-once)), turns *Start with Windows* on and
off, copies the hooks, and quits. Quitting puts the music back first.

### The window

A double click on the icon, *Open Viblyy* at the top of the menu, *Open Viblyy* in the
flyout, or starting the app again from the Start menu opens the window (D8). A start by hand opens it; a start with Windows
does not — the icon, nothing more. It has two pages:

- **Now** — on the left, one card: what is playing, with its cover; how loud it is;
  whether the music is down, for how long and who answered; *Music back up now*; the
  music's level over the last fifteen minutes, one dip per answer, named after the session;
  and three numbers as its foot — answers today, minutes of quiet reading today, days in a
  row. On the right, two cards: the sessions it follows, each with *Follow only this* on
  hover, and today's answers as a list, the latest first. One suggested next step stands
  over both. Until the setup is done or skipped it is the setup instead (below).
- **Settings** — three pages named down the left, each with a line that says how it
  stands: **Music** (*What to do*, when the music goes down, *Turn down to*, which sessions
  move the music), **Connections** (the hooks, WSL, Claude Desktop, music in Chrome, and
  *Before you uninstall*) and **General** (*Start with Windows*, *Theme*, the account, the
  log, the privacy policy). Quit is at the foot of that column.

**Across the window, never down it** (2026-10-09, Elliot's choice, worked out in a preview
before any of it was built). The window was 840 wide and as tall as Now needed, close to a
square, and Settings was one column of fourteen rows to scroll. It opens at **1120 × 630**
now, the proportion of a screen, and goes no narrower than **960 × 540**, the least at which
both pages still stand side by side; on a screen smaller than that the page scrolls instead
of stacking (`StatusWindow.Least`, `LayoutNow`, `LayoutSettings`). A size nobody dragged to
is no longer fitted to the page: the page is fitted to the window.

- **Now is two columns with one top and one bottom.** The music's card on the left is as
  tall as the page; the sessions' card takes up to four rows (then "and 2 more") and
  today's list takes what is left, with as many rows as fit before "and 12 earlier".
- **The card moves with the music** (`HeroCard`). A duck and a restore are fades, so the
  level, the dot at the end of the curve and the card's colour take the same 0.8 s: green
  while the music plays, lavender while it is down. The bars on the cover move only while
  something is heard playing. With Windows' animations off nothing moves.
- **The track and its cover** come from Windows' media controls
  (`MediaControls.TrackAsync`, through the same WASAPI/SMTC bridge as Pause), asked every
  three seconds while the window or the flyout is open. They are drawn and forgotten: not
  in the log, not in a file. A player that gives no cover gets a box in the brand's colours
  with its own icon; so do the tabs, whose music is the extension's to name.
- **The sentence under the title says who, and nothing else** (`WindowText.WhyShort`).
  "The music comes back when you send your next message" stood there at every answer and
  said the same thing each time. It is still whole while no session has been seen.
- **Settings' tiles share the page**, the way the setup's do: three to a row, four as two
  rows of two, and a row that is not full is shared out. Music has a picture over its
  tiles — one answer, from the send to the next send, and the music's level through it —
  which moves when a choice under it changes (`HowView`). The names are new: *Behaviour*
  became Music, *Where Viblyy listens* Connections, and *Appearance*, *Account* and
  *About* are General. *Start with Windows* moved there from Behaviour.

**Not built or run when this was written.** The machine it was written on has no .NET SDK,
and no CI run was spent on it; the first build is the first proof. The flyout keeps its
shape (it shows the track and the cover, and the short sentence); an acrylic backdrop for
it was left out, because WinForms' opaque painting fights it and it cannot be judged blind.
The Mac's window has the same layout since the same day, written the same way; what
differs there is in [`macos.md`](macos.md).

**The first start is a setup that ends with the music going down** (2026-09-26, from a
review of Wispr Flow's first run, whose team found that people who only tried it inside the
app never met it where they work). The welcome — what Viblyy does, and the curve — leads
into four or five steps on the Now page (`Setup`, `SetupCard`):

1. **Where do you use Claude?** Claude Code, Claude Desktop, Claude in Chrome, as tiles to
   tick. The answer decides what the later steps set up, and is kept as `Uses`.
2. **When should the music go down?** *When it's done* or *As it arrives*, each with a small
   picture of where the drop falls in the answer. Shown only with Claude Code or Chrome
   ticked: the chat is only known once the answer is done. Before, the choice sat under
   Settings → Behaviour, which few open.
3. **What should happen to the music?** *Turn down* or *Pause*.
4. **Connect what you use**: *Connect* for Claude Code, the extension's link for Chrome,
   nothing for Claude Desktop, and *Start with Windows*.
5. **Try it**: what to do on the left, as a numbered list — *Play music*, *Send Claude a
   message* — and what Viblyy has seen of it on the right, in a panel: one line that names
   what is still missing, over the welcome's curve, lit as far as things have come. A number
   becomes a tick when Viblyy knows it was done: the music as soon as it plays, by the
   player's name, and the message when Claude is seen. The music going down
   (`Setup.Tried`: a dip that began during the step) ends it: "It works", and where the icon
   hides by the clock. After 45 s without a dip it says what usually stands in the way.

**Every step is as tall as the tallest** (2026-10-08). The window is fitted to the page once,
when the setup opens (`FitToNow`), and that was on the welcome, the shortest: 440 px, where
the steps after it need 466 to 605, so eleven of the fifteen step-and-answer combinations
had to be scrolled. `SetupCard.HeightFor` is now the tallest any step can be, whatever was
answered — every row of *Connect*, the longest sentence a step can open with, the last
step's hint — so the window opened at 840 × 605 and no step scrolled, at 720 wide and 1200
too. (Since 2026-10-09 the window is 1120 × 630 and the setup stands in its middle, at
most 776 wide, the width it was drawn for.) *Back*, *Next* and *Skip setup* stay in one place from step to step; the tiles of the
first three steps take the room they are given, drawn a size up with their names on one
line across the row; the welcome stands in the middle.

**The last step was two rings that ticked themselves, and they read as boxes to tick**
(Elliot, 2026-10-08). Hence the two halves above: numbers for what the person does, a
panel for what Viblyy shows, and a sentence that says there is nothing to click. Tried the
same day, the first row stayed a number until the answer, which read as if nothing had
heard the music. What is playing is known before any answer from the watchdog's list
(`AudioSessionController.Warmed`, through `AppHost.Playing`): the loudest of what could be
turned down, never a call, and a browser only while the extension is linked. It costs
nothing to read, and is as old as one watchdog cycle, 1.3 s measured on the development
machine. The tick is the moment's: music stopped before the answer is a number again,
since there is then nothing to turn down. The Mac's setup has all three since the same day,
in its own way ([`macos.md`](macos.md)): there the players are asked, not the audio.

**The setup is laid out across** (2026-10-11), and so is the sign-in before it. Both were
still a card 776 wide in the middle of a window whose pages had been laid out across it
for two days, and the sign-in and the welcome were words on a plain card: nothing on
either happened. What the steps ask and in what order is unchanged, and everything said of
them above still holds, except where they stand.

- *The sign-in and the welcome* are Now's two columns (`Cover`). On the left the mark and
  the name (`Mark`, drawn from the icon's own stroke), the words and the buttons, over the
  brand's colour fading out of one corner. On the right viblyy.com's demo, running
  (`DemoStage`): a window with Claude in it over a player; a question is typed and sent
  and the music comes up, the answer is written a word at a time, it is done and the music
  steps back. A first try drew the answer as bars and the level as a curve, and was asked
  what it was (Elliot, 2026-10-11); the site's demo needs no asking. What it shows at a
  moment is a matter of the time alone (`DemoLoop` in Viblyy.Core, which both apps draw
  from): the site's two questions and answers word for word, at the site's pace, with its
  lots drawn the same every time. `tools/verify-demo-turns.mjs` holds the apps to the
  site, so a word or a pause changed there fails here. Three things differ from the site,
  on purpose: the player stands under the chat, the card being tall where the site is
  wide; it says "Spotify" where the site says another tab, since the app turns a program
  down; and the window keeps to its one face where the site sets two readouts in a second.
  With Windows' animations turned off it stands still at one moment, as the site does for
  `prefers-reduced-motion`.
- *A cover's heading and its one button stand out* (Elliot, 2026-10-11: "basic font and
  boring buttons"). The heading is the one place the window is bold: 40, the ramp's Title
  large, in the display face's bold, as the site's is in its heaviest; and the welcome's
  second line is in Georgia's italic, a face Windows and a Mac both have, so the two apps
  are alike without a font carried in either. Chosen among four faces for that line, the
  others a monospace, the light of the window's own, and a condensed. Both lines are in
  the text's colour: the second in the music's two colours, green into lavender, and a
  word underlined with the mark's stroke were both drawn and turned down the same day.
  The heading is drawn as shapes (`Cover.Heading`), since GDI+ does not give the variable
  face's weights by name and TextRenderer gives no second face on one baseline. The
  button (`ButtonKind.Cover`) is taller, in the text's colour with the page's for its
  ink, as the site's button is when pointed at, with an arrow that leans when pointed at.
  Skip and Paste code stay as they were beside it.
- *Every step after the welcome* is Settings: the steps named down the left (`StepItem`),
  each with what was answered under it once it has been open and a tick that goes back to
  it, *Skip setup* at that column's foot where Settings has Quit, and the open step on the
  right with *Back* and *Next* at the bottom. The page is as tall as the window whatever it
  shows, so `SetupCard.HeightFor` is gone, and "Step 2 of 5" with it: the column says it.
  "When" and "What" are drawn by the picture over Settings' Music page (`HowView`), which
  moves as a tile is chosen, in the place of a small picture in each tile; "Connect" is
  the tiles of Settings' Connections page, each with its state in the corner; the last
  step is the curve over the two things to do, as tiles and no longer a list beside it.
- *The way to the extension.* Music in Chrome has a button, *Get the extension*, in the
  setup's Connect step and on Settings' Connections page, while no browser is linked; and
  the Now page's tip about Chrome has it for its button, where it said "Got it". It opens
  the extension's page in the Chrome Web Store (`WindowText.ExtensionUrl`, the address the
  site links to). The app cannot tell an extension that is not installed from one whose
  link is off, so the link is what the button follows. The tip is not closed by it: it
  goes by itself once a browser is linked.

`desktop/Viblyy.Snap` draws the window to PNG files — the sign-in, every step, Now and
Settings' Connections, in both themes — without bringing it up on the screen:
`dotnet run --project desktop/Viblyy.Snap -- <folder>`, and `--film` for ten pictures a
second of the demo's first turn. It is what the Mac's `Viblyy.Mac.Snap` is, and how this
change was looked at: **as pictures at 100 %, never in the running app**, so the demo has
been seen moment by moment and not moving, and nothing in the new setup has been clicked.

Every choice is saved as it is made, so a setup left halfway still counts; *Skip setup* is
on every step. It is kept as `SetupDone` in `HKCU\Software\Viblyy`. Someone who met Viblyy
before — the old welcome closed (`WelcomeClosed`), Claude Code's hooks in, or any setting
chosen — is not sent through it. `VIBLYY_SETUP=show` opens it anyway and writes none of its
flags, for screenshots.

**Start with Windows is turned on at the very first start**, as Wispr Flow does: a
notification-area app that is gone after a restart looks broken. Once only
(`AutostartOffered`), never for someone who met Viblyy before — an update must not turn on
what they may have turned off — and never from a `bin` folder, where a developer's start
would point Windows at a build. The setup shows the switch. **The first close says the app
is still running** (`HiddenOnce`), since to someone new a closed window is a quit app.

*Turn down to* is the extension's slider (2026-09-23): 1–60 % of what is playing, 15 by
default, kept in `HKCU\Software\Viblyy\DuckLevel` and read at every duck. As in the popup, the
level is heard while it is dragged — a proportion is only understood by ear
(`DuckOrchestrator.PreviewAsync`). Music a turn holds down moves to the new level and stays
there (`AudioSessionController.RelevelAsync`: same baseline, new proportion, the target moved
first so the restore does not read it as a hand); music that plays is turned down for the
preview alone and comes back at the release. A duck or a restore in between takes over what
the preview held. The release lets the last preview land before the music is let go — the
extension measured the other order leaving the music down (`verify-preview-restore.mjs`).

*What to do* — **Turn down** or **Pause** — is the extension's popup choice (2026-09-25, on
Elliot's request: the app could only turn down). Kept as `duck` or `pause` in
`HKCU\Software\Viblyy\Mode`, the extension's words, and read at every duck. Pause goes through
SMTC like the player's own button (`DuckOrchestrator.PauseOrDuckAsync`): every player that
plays and can be paused is paused, browsers excepted (their tabs are the extension's), and
what has no media controls is turned down instead, so nothing plays at full volume while
the window says the music is paused. The restore is the one it always was — it plays again
only what Viblyy paused (`MediaControls._pausedByUs`), so a pause of one's own stays, the
extension's `respect-manual`, and brings up the rest. Switching mode while an answer holds
the music changes nothing until the next answer; the restore takes back both kinds. In
Pause, *Turn down to* is hidden, as the popup hides its slider, and the window, the flyout
and the tray say "Music paused" and "Paused" where they said "Music down" and a level.

The tabs follow the same choice for the app's turns. The first live test (Spotify in a
Chrome tab, Pause chosen in the app) only turned the tab down: the app's duck reached the
extension, and the extension did what its own popup said. So a duck on the outbox carries
`"mode": "pause"` or `"duck"` (`NativeHost.ForExtension`), and the extension's `duck()` takes
it over its setting for that one duck; its restore already takes back whatever the state
says was done. An answer on claude.ai in Chrome still follows the popup.

It is Windows 11 in WinForms, drawn by hand: Segoe UI Variable on the Windows type ramp,
4 px grid, 8 px cards and 4 px controls, the title bar drawn by Windows in the page's own
colour, dark unless Light is chosen under *Theme*, sharp at any scale. The colours are the
extension's tokens, so the two products look like one. Every word is in `WindowText`, tested
without a desktop like `TrayText`; the curve's history (`LevelHistory`) is built from the
tracker's views and kept in memory only.

**The glyphs are Viblyy's own** (2026-10-09, Elliot's choice, approved in a preview before
any of it was built). Until then the window typed them from Segoe Fluent Icons, Windows'
icon font. Now each is path data on a square of 16 — a line of 1.4 with round ends, like
the curve in the mark, and after a bar what is filled — in `Glyph` (`Ui/Theme.cs`), read by
`PathData` and drawn by `Shapes.Glyph` (`Ui/Controls.cs`). No icon font and no library.
A glyph on a row or a tile is 20 px and one in a button or a tick's disc 14, where the
font's were 16 and 12: the font's glyphs filled their square with a thin line, and these
keep air round a thicker one. *Settings* is two sliders and not a cog, and *Theme* a disc
half filled. The Mac window (`Viblyy.Mac/Ui/Icons.cs`) and the extension's two pages hold
the same paths, and `tools/verify-glyphs.mjs` holds the three together, holds every path to
what `PathData` can read, and fails if the Windows app names an icon font again.
**Not built and not run**: written on a machine with no .NET SDK, so the Windows drawing
has been seen only as the same paths in a browser.

**Today's numbers are kept on disk** (2026-09-26, from the review of Wispr Flow's home,
whose total words, words a minute and day streak lead its first page). `DailyTotals` counts
an answer when the music comes back up, on the day it went down, with the seconds it stayed
down, in `stats.json` beside the log — one line a day, about a year of them, and nothing
else: no folder, no time of day, no conversation. The answer still holding the music is
added to today on the page, not in the file. *Days in a row* runs back to the first day
without an answer, and a day without one yet does not break it until it is over. The privacy
policy says what the file holds. The list under the sessions is the curve's history, so it
starts when Viblyy did and says so ("Since Viblyy started at 09:14"); six rows, then
"and 12 earlier".

**One next step at a time** (`Tips`), in a card above the numbers, the first of these that
applies and has not been closed: connect Claude Code (if it was ticked in the setup and is
not connected; it replaced the old "isn't connected yet" bar), link Chrome (if ticked and not
linked), try *As it arrives* (after 20 answers under *When it's done*), and drag the icon
onto the taskbar (after the first answer). Its button does the step; its cross closes it for
good, in `HKCU\Software\Viblyy\TipsClosed`.

*Theme* under Settings → Appearance (2026-09-26, Elliot's choice) is **Light** or **Dark**,
and **Dark is the default for everyone** until they pick Light. It no longer follows Windows'
own setting for apps: a System choice was built and taken out again the same day, since one
look everyone starts from is cleaner than a third option. Kept as `light` or `dark` in
`HKCU\Software\Viblyy\Theme` (`Prefs.ReadTheme`); nothing there, or anything else, is
Dark. The window switches at once, title bar and scroll bars included, and the flyout takes
it at its next opening. `VIBLYY_THEME=dark` or `light` overrides it, for screenshots.

The flyout is the two-second version: the state, a mini curve with the player and its level,
*Music back up now* (or *Resume* while paused), up to four sessions, *Pause for 1 hour* and
*Open Viblyy*. It closes when it loses focus, like Windows' own flyouts.

**Ctrl+Alt+Shift+M**, anywhere in Windows, is *Music back up now* without opening anything
(2026-09-28, Elliot's choice; fixed, not a setting). It is a global hotkey (`Hotkey.cs`,
`RegisterHotKey`). Ctrl+Alt+M was tried first, but another app on Elliot's PC already held
it (error 1409) and it is Word's Insert Comment too. Pressed while paused it changes
nothing: the music is already up and the pause stays.
If another app already holds the keys, the log says so and the menu shows no keys beside
the command.

The window names the keys in two places (2026-10-13; until then only the menu by the clock
did, and Elliot found them nowhere). Under *Music back up now* on the Now page, while that
button shows and is not *Resume*; the card keeps the line's height whether or not it shows,
so the curve does not move at every answer. And as a tile of its own in Settings → Music,
which is read, not set, and says *Not available* when another app holds the keys
(`WindowState.Hotkey`).

A pause brings the music back up and keeps answers from moving it until it runs out.
Sessions are still followed while paused, so the window stays true.

Closing the window hides it. The app still lives in the notification area, as it did
before the window existed.

### The Microsoft Store screenshots

`store/msstore-screenshots/`, 1920×1080, in upload order. Each is a short headline over a
capture of the real app — not a mock-up — made with `tools/msstore-screenshots/`:

1. `snap.ps1` captures the window (or the flyout) with `PrintWindow`, cropped to the frame
   Windows draws. `-Height` sets the window's height first, as dragging its edge would.
2. `stage.sh` sends eight and a half minutes of real signals — three sessions, four answers — to the
   running app, so the curve has its dips. Music must be playing for the player to show.
   Run it in the foreground, and end with `viblyy quit`: a killed app leaves the music down.
3. `compose.sh` puts the headline over the capture, centred, or beside it for the flyout.

`VIBLYY_THEME=dark` or `light` picks the look without changing Windows' own setting.

The four, taken 2026-10-15 for 1.0.4 at 125 % scale with Spotify playing, all dark, the
window at its own size:

```
compose.sh 1-now.png      now-dark.png      dark  "Music drops when Claude answers." "And comes back the moment you send." 1300 236
compose.sh 2-flyout.png   flyout-dark.png   dark  "One click from the clock." "See why the music is down, and bring it back up yourself." 460 282 side
compose.sh 3-welcome.png  setup0-dark.png   dark  "Ready in a minute." "Claude Code, the Claude app or Chrome. Viblyy sets up only the ones you use." 1300 236
compose.sh 4-settings.png settings-dark.png dark  "Set it once." "How far down, when, and for which sessions. Your account is just your email address." 1300 236
```

1, 2 and 4 after `stage.sh`: 1 by a second start (`viblyy tray`), 4 by `viblyy settings`, and
2 by `viblyy flyout` right after an Alt key press. Without the key press Windows keeps the
focus where it was, the flyout loses it at once and hides, so the next `viblyy flyout` opens
it again: try until a window of the flyout's width shows. Two windows are titled Viblyy then;
capture the smaller. 3 is the welcome, started as `VIBLYY_SETUP=show`.

Taken from inside Claude Desktop, three things get into the picture. Viblyy started there
leaves the container through Explorer and loses its environment, so start it with a `.cmd`
that sets `VIBLYY_THEME`/`VIBLYY_SETUP`, through `explorer.exe`. The Code tab running the
session is followed as a session of its own, so minimise Claude first. And the session's own
hooks add a row, so restart, stage and capture in one command, with no tool call between.

Microsoft's guidance asks for no text on screenshots; it is guidance, not a certification
rule, and Wispr Flow's listing is all marketing composites. The middle kept here: every
headline is true of the app as shipped, and what is under it is the app itself.

`vibly-probe` is the measurement tool beside it:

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

**No installer outside the Store.** Users get the app from the Microsoft Store, as an MSIX
package the Store signs when it certifies it — so no certificate of our own, and no
SmartScreen. The loose `viblyy.exe` from CI is for development: copied by hand, needs the
.NET 10 runtime, unsigned, and meets SmartScreen. That is D7b in
[the build order](#build-order).

The button on viblyy.com/windows is not an exception. Since 2026-10-06 it downloads
Microsoft's web installer for the listing,
`https://get.microsoft.com/installer/download/9MZ572TK9D35`: `Viblyy Installer.exe`, 813 kB,
served by Microsoft, which installs the same Store package without opening the Store page.
The package, its signature and its updates are the Store's as before.

**Two kinds of AI.** Claude Code, in any of its surfaces, is followed through its hooks.
Claude Desktop's chat is followed like this:
- **Window shown:** through its stop button (D6a). A send followed by a quick minimise is caught by its send button.
- **Window minimised:** through the finished answer the chat saves to its cache on disk (D6b), with the CPU as a slow safety net.

The ChatGPT app and Copilot are not measured.

## Viblyy Desktop — the plan

Decided 2026-09-18. Everything in [the build order](#build-order) is built except D3b; the
first Store version, 1.0.1.0, was submitted 2026-09-22. The link with the extension was
added to the plan on 2026-09-23 and built the same week.

### Scope

The app is for AI that does **not** run in a browser tab:

| Where the AI runs | Examples | Signal | Status |
|---|---|---|---|
| a terminal | Claude Code | the agent's own hooks | first-party, deterministic — built first |
| its own program | Claude Desktop, the ChatGPT app, Copilot | UI Automation and the chat's cache on disk | Claude Desktop built (D6a, D6b), measured in [`desktop-measurement.md`](desktop-measurement.md); the ChatGPT app and Copilot not measured |
| a browser tab | claude.ai, chatgpt.com | the extension, through Native Messaging | built 2026-09-23, and the way back 2026-09-24 |

The browser row was left to the extension until 2026-09-23, when Elliot asked for the app
to follow the browser too. See "The browser, through the extension" below.

### The browser, through the extension

The extension already knows when an answer starts and ends on every AI site it supports,
in background tabs too, and far better than anything the app could read from outside the
browser. So it passes on what it *decided*, and the app carries it out:

| extension (`desktop.js`) | pipe word | the tracker |
|---|---|---|
| `duck` | `answer` | ducks at once, under either `DuckAt` — the extension's duckAt and grace chose the moment |
| `restore` | `turn-start` | restores, as any send |
| `release` (switched off, AI tab closed) | `session-end` | restores and forgets the tab |
| `music` (when what plays in the tabs changes; after every duck until 2026-10-13) | `music`, the names in `cwd` | nothing: the window's player only |

**What the tabs held, by name (2026-09-28, extension 1.0.8).** The app never ducks a
browser's own audio, so its player card could only name the programs it turned down
itself. With YouTube playing in Chrome it showed no card at all, or went on naming the
last program it had ever ducked ("Spotify · 15 %") for music it never touched. Now the
extension says after every duck which tabs it moved, by the registry's label (`YouTube`)
or the host, never a title or a URL, with the first tab's favicon as a `data:image` URL
from Chrome's own cache (`_favicon`, the `favicon` permission; at most 12 KB, so the
pipe's line limit went from 4 to 16 KB). The card draws it where a program's own icon
would be. An empty list means the tabs held nothing. The word
never reaches the tracker (`AppHost`), and the window picks between the two sides with
`NowPlaying`: a name from either side is shown, and a duck that named nothing clears only
what the same side named. An extension older than 1.0.8 sends no names, and the window
then shows the programs only, with no stale name left behind.

Chrome starts `viblyy.exe chrome-extension://<id>/` (`NativeHost.IsLaunch`), hands it
length-prefixed JSON on stdin, and the relay puts one line on the pipe and replies
`{"ok":…}`. Measured 80–220 ms a message. The session is the provider (`browser/claude`),
named by its host (`claude.ai`). The tray registers the host at every start: a manifest in
`%LOCALAPPDATA%\Viblyy\com.viblyy.desktop.json` and
`HKCU\Software\Google\Chrome\NativeMessagingHosts\com.viblyy.desktop`, which Edge and
Brave read too. Both extension ids are allowed: the store's, and the one an unpacked copy
gets from the manifest's `key`.

**Turning the switch on reloads the extension once (2026-09-23).** The first live test
needed a reload by hand before anything reached the app, and the reason is in Chromium,
not in Viblyy: `chrome.runtime` is built once per context, the first time it is touched,
without the methods the context lacks permission for, and the object is cached
(`GetAPIHelper`, `api_object`). A permission granted later re-arms the accessor, which
then returns the same cached object — so a worker started before the grant has no
`sendNativeMessage` until it is started again. An offscreen document cannot stand in (the
method is for privileged contexts only), and a worker cannot restart itself. So `send`
answers `needs-reload`, Settings reloads the extension (at most once a minute), and the
new worker opens Settings again. The reload is safe for the tabs: the boot sweep brings
back music left down, and the sensor is injected again into open AI tabs.

**The packaged app (MSIX), 2026-09-23.** A package's writes to HKCU land in its private
hive, where Chrome does not look, so `AppxManifest.xml` turns registry write
virtualization off (`desktop6:RegistryWriteVirtualization`, with the restricted capability
`unvirtualizedResources`). Two more things differ when packaged: the manifest goes in the package's LocalState (a real folder Chrome can
read; `%LOCALAPPDATA%\Viblyy` would be redirected), and its `path` is the execution alias
`%LOCALAPPDATA%\Microsoft\WindowsApps\viblyy.exe`, since the package's own folder moves
at every update. The key is not removed on uninstall, and then points at a manifest that
is gone: Chrome answers "host not found", which Settings shows as not found.

*Changed 2026-09-25:* until then only the one key was excluded (`virtualization:ExcludedKey`).
Excluded keys are Windows 11 and later, and on Windows 10 the key went into the package's
hive — the link was simply not there, and the extension said the app was not found while it
ran. `desktop6` is Windows 10 1903 and later. The price is that the rest of HKCU is real
too: the preferences under `Software\Viblyy` stayed after an uninstall, like the key.

*Changed 2026-10-01, when the Store turned `unvirtualizedResources` down* and asked why less
is not enough, how its scope is kept small, and what happens to what it writes at an
uninstall. Less is not enough: Chrome finds a native host only through that registry key,
and with no virtualization flag at all the key lands in the package's hive on every Windows.
So the scope was made as small as the flag allows. The packaged app keeps its choices in
`settings.json` in LocalState (`PackagedSettings`, copied once from `Software\Viblyy` if an
earlier build left them there), and the Chrome key is the only thing it writes outside its
package — one string, the path of a manifest in LocalState, written only when it differs.
File-system writes stay virtualized. And Settings > About has **Before you uninstall** on the
packaged app (`TrayApp.PrepareUninstall`): it takes out Claude Code's hooks, those in WSL,
and Chrome's key with its manifest (`WindowsNativeHost.Unregister`, only while the key still
names this app's manifest), then quits. Left in place after an uninstall without it, the key
names a file that the uninstall deleted, so Chrome starts nothing and the extension says the
app is not found; installing again writes the same key over it. The text given to the Store
is `docs/store-unvirtualized-resources.md`.

*Minimum raised 2026-09-25:* the package said Windows 10 1809 (build 17763), the WinRT
API's own floor, but `desktop6` needs 1903. On 1809 it installed and the link with Chrome
quietly never worked. `MinVersion` in `AppxManifest.xml` and `SupportedOSPlatformVersion`
in `Directory.Build.props` are now 10.0.18362.0, so the Store does not offer it there.

**Started from inside another app, 2026-09-25.** The loose exe has the same problem when a
packaged app starts it: it runs in that app's container, and its key goes into that app's
hive. Claude Desktop is one — ask Claude Code in it to start Viblyy, and Chrome cannot find
the host, while from inside everything checks out (`reg query`, the manifest, a ping). There
is no package identity to ask for there (`GetCurrentPackageFullName` says none), so
`Container` asks the file system: a file opened in `%LOCALAPPDATA%\Viblyy` has its final
path in `Packages\<app>\LocalCache`. Then the tray starts itself again through
`explorer.exe`, which hands the start to the shell, outside every container, and exits —
measured from Claude Code: a file written by a start through Explorer was the real one. A
marker in the container's copy stops a start that is still inside from going round; that
one runs, and its window says what to do instead. `DeleteOnClose` does not delete inside a
container, so the probe file is deleted by hand.

**What the person sees when it is missing.** The window has a row for music in Chrome,
Linked when a relay listens on the outbox. The extension's settings give steps for each way
the link can be missing, with Check again and a link to viblyy.com/support#desktop-link.

Verified with the dev package (`pack-msix.ps1 -Register`): the key read from outside the
package named the LocalState manifest, and a `cmd.exe /c "alias" chrome-extension://…/ <in
>out` — how Chrome starts a host — answered a ping and put `duck` and `release` on the pipe
(`browser/claude`, the tray's log, 1 ms). The Store has to approve `unvirtualizedResources`
at submission; the reason to give is in `docs/store-unvirtualized-resources.md`. **Check from here:** `reg query`
run inside the Claude app sees the Claude package's merged view — the real key shows, but a
key written only to another package's hive never does, which is what makes it a fair test.

### Calls are left alone

**2026-09-27, found by Elliot in a Discord call:** everything playing outside a browser was
turned down, so the friends on the call went quiet whenever Claude answered. A call
program's session is now never ducked, and pause mode never pauses its media session
(`AudioSessionController.IsVoiceProcess`, `MediaSession.IsVoiceId`): Discord and its test
builds, Teams (new and classic), Zoom, Skype, Slack, WhatsApp, Telegram, Signal, Webex,
TeamSpeak, Mumble, Element, Guilded, RingCentral, GoTo and Phone Link. By process name, so
anything Discord plays besides the call is left alone too; one session carries both, and a
voice turned down is worse than a video left up. The extension does the same for tabs
(`extension/src/background/calls.js`, `tools/verify-call-tabs.mjs`): no call site is in the
manifest, but one granted on the options page, or every site granted in Chrome, made an
audible Discord or Meet tab a tab like any other.

### And back: the tabs follow the app

**Built 2026-09-24, on Elliot's request:** someone without the Spotify app plays music in a
Chrome tab and works in Claude Desktop. The app does not touch a browser's audio (one
session for every tab, calls included), and the extension cannot see Claude Desktop, so
nobody moved that music. Pausing it through SMTC from the app, or ducking all of Chrome,
were weighed and turned down: the extension already turns a single tab down softly.

The app cannot start anything in Chrome, so the extension keeps a port open
(`connectNative`, `desktop.js` → `listenToDesktop`) and sends `listen`. The relay behind
the port then stays: it connects to the app's second pipe, `viblyy-<SID>-out`
(`Outbox`, current user only, like the inbox), and passes each line on to the extension:

| the tracker | line (`NativeHost.ForExtension`) | the extension |
|---|---|---|
| Duck | `{"event":"duck","from":"claude-desktop"}` | `act('duck')` → `duck('desktop')` |
| Restore | `{"event":"restore","from":"claude-code"}` | `act('restore')` → `restore()` |
| (pipe closed: app quit or crashed) | `{"event":"gone"}`, from the relay | restores only if `duckedBy` is `desktop` |
| any change in what the app is doing | `{"event":"state","surface":"claude-code","phase":"working","ducked":false,"paused":false}` (`NativeHost.StateForExtension`) | kept in `storage.session` for the popup; moves no music |

**The popup's switch goes the other way** (2026-10-14). The port is the link's switch in
Settings; the popup's on/off switch is another, and an extension switched off ignores every
duck. The window still said "Linked". So after `listen`, and at every save of its settings,
the extension sends `{"event":"switch","on":false}` on the port. The relay passes it to the
inbox as `switch`, with its own process id as the session, and says it again when it
reaches an app started later. `BrowserSwitches` counts the relays switched off, and forgets
one whose process is gone. A link whose extensions are all off reads "Off in Chrome".

**The state is for the popup** (2026-09-25). Someone working in Claude Code who opened the
popup read "No AI tab is open yet": true of the browser, and not what Viblyy was doing for
them. With the app linked, the popup's header shows "Viblyy Desktop", and the status card
says what the app's turn is doing in the tabs' own phase words ("Working on the answer.").
The card names neither the service, by the rule `tools/verify-status-names.mjs` holds, nor
the app, which the header and the hand-off panel name already.

- The session is the one the window's own sentence names: the one that put the music down,
  else one working, else the latest. By surface and phase only; the folder and session id
  stay in the app. A browser tab is left out, since the extension knows its own tabs.
- `Outbox.Publish` sends it only when it differs, and again to each relay as it connects,
  so a popup opened at any moment has it. `gone` or a closed port clears it.

**The app sets the music up while linked** (2026-09-25). The state also carries the app's
Settings in the extension's words: `"mode":"duck"|"pause"`, `"level":1..60` and
`"duckAt":"on-response-start"|"on-response-end"`. While linked:

- The worker's `getSettings()` lays them over the extension's own, so every duck in the
  tabs, the AI tabs' included, uses the app's choice.
- **The music is set up once for both products.** The app's "Turn down to", Turn down /
  Pause and "When the music goes down" are also kept as the extension's own
  (`onSettings`), so they hold in Chrome after the app closes. From the app to the
  extension only: a choice made in the extension with the app closed holds until the app
  links again, and then the app's wins.
- The popup's "What to do", "Turn down to" and "Watch this AI tab" step aside for one
  panel, "Working in Viblyy Desktop": what the app has chosen, an "Open Viblyy Desktop"
  button (`{"event":"open"}`, which the relay turns into `OpenRequest.Page.Now`), and the
  way back — close the app and the controls return. The options page shows "When the
  music goes down" (the app's own label and order since 2026-09-25) with the app's value, disabled, and "Set in Viblyy Desktop while it is linked."
- The worker refuses a save of `mode`, `duckVolume` or `duckAt` (`APP_OWNED`), so the rule
  does not rest on a greyed-out control. The on/off switch and "Resume music I paused
  myself" stay the extension's.
- Changing them in the app sends the state again at once (`AppHost.Retell`). An older app
  that sends no settings leaves the extension's own in force.

- **Nothing goes round.** A command caused by the browser (`TurnCommand.Cause` starting
  `browser/`) is not sent, and a decision from the app is not told back (`act`'s
  `fromDesktop`). `tools/verify-desktop-listen.mjs` fails if either is undone.
- **The most recent send owns the music**, wherever it was sent: a send in Claude Desktop
  after claude.ai put the tabs down brings them up, and the other way.
- **The app not running is normal.** The relay waits for the app (every 3 s) instead of
  exiting, so the port stays open and nothing needs to wake the worker. An open port keeps
  the worker alive (Chrome 105+), which is what lets a duck reach the tabs at once. An
  alarm opens the port again once a minute if it closed (host not installed).
- **One relay per browser profile** with the switch on; the outbox writes to all of them.
  A relay that stops reading for 1 s is dropped. The pipe has a 16 KB buffer: with none,
  one slow reader held the line back from the rest (`OutboxTests`).

The switch is one for both directions, "Link with Viblyy Desktop".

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

Every source says the same five words — `turn-start`, `turn-end`, `waiting`, `resumed`,
`session-end` — and
knows nothing about audio. Everything after the inbox knows nothing about where the words
came from. That is what lets the terminal source be built and dogfooded before the harder
one is even measured.

### The inbox — a named pipe, not a socket

`\\.\pipe\viblyy-<user SID>`, opened with `PipeOptions.CurrentUserOnly` on both ends.

The WebSocket was removed because any web page can open a connection to `127.0.0.1`; the
token existed to stop exactly that. A named pipe cannot be reached from a browser at all,
and the ACL keeps other accounts on the machine out, so there is no token and no pairing.

`CurrentUserOnly` does both halves. On the server it sets the pipe's ACL to the current
user. On the client it checks that the pipe's owner is the current user, so another account
cannot create the pipe first and collect what the hooks say. The plan named
`NamedPipeServerStreamAcl.Create` until D2; that gives the server half only.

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

**Its start-up time decides the packaging.** The client starts once per prompt, once per
answer, and — through `PostToolUse` — once per tool call. The target is under 150 ms. If it
misses, the client becomes its own small executable (NativeAOT); the pipe protocol is what
makes that swap free.

Measured in CI on 2026-09-18 by `tools/measure-signal.ps1`, which runs on every build and
writes its table to the run's summary. The published, framework-dependent `viblyy.exe`,
wall time per call with the hook's JSON on stdin, 20 calls per case, two runs:

| Case | Median | Max |
|---|---|---|
| app running, signal delivered | 126 / 160 ms | 182 / 315 ms |
| app closed | 101 ms | 159 ms |
| the very first start | 114 ms | — |

The first version of the client waited out its 200 ms connect timeout when the app was
closed — 287 ms per call, paid on every tool call. It then listed `\\.\pipe\` first and
gave up at once when the name was not there, but the listing skips names while pipes
come and go, and missed a running app 24–38 % of the time when two hooks fired together
(#78). It now asks `WaitNamedPipe` with a 1 ms timeout, and asks a "no" once more after
10 ms. Not `File.Exists`: opening a pipe path is a connection, and it would take an
instance the app then reads nothing from.

**On a real machine it is under the target.** Measured 2026-09-19 on a Windows 11 laptop
with Defender on, same script, 20 calls per case:

| Case | Median | Max |
|---|---|---|
| app running, signal delivered | 94 ms | 106 ms |
| app closed | 74 ms | 77 ms |
| the very first start | 90 ms | — |

Faster than the runner, antivirus included. NativeAOT is not needed for now. One laptop is
still one laptop, so the script keeps running in CI, and the question comes back if a
customer's machine says otherwise. The Windows-program build of D7 measured the same: 98 ms.

### TurnTracker — step 6

The state machine the extension already has, rebuilt for sessions instead of tabs. Same
rules, same numbers, so the two products behave alike to someone who has both:

- **Turn-start restores at once** under `duckAt: on-response-end`, the default.
- **Turn-end ducks after a 1200 ms grace** (rule 3), and a turn-start inside the grace
  cancels it. An agent that ends a turn and starts a tool call immediately is one turn, not
  two.
- **Which session owns the music is a setting**, see
  [Several sessions at once](#several-sessions-at-once).
- **The hand wins** (rule 1), and not in the state machine. A volume change the app did
  not make, on a source it has ducked, moves the baseline rather than ending the duck — see
  [The hand moves the baseline](architecture.md#the-hand-moves-the-baseline-not-the-duck).
  `AudioSessionController` already does this, during the re-duck and again at the restore.
  The state machine decides *whether* the music is down, never *how loud* it is.

`on-response-start` ("As it arrives", in Settings and the tray menu) reaches Claude Code
only, added 2026-09-22. No hook fires at the first byte of an answer — `UserPromptSubmit` is
the send and `Stop` is the end. The first version ducked on the first `PostToolUse` of the
turn, and that was minutes early: in an agent turn the answer is the last 5–10 s.

So the answer is read from Claude Code's transcript (`TranscriptWatcher`, rules in
`TranscriptAnswers`, 2026-09-23). Claude Code writes each assistant message to the
session's JSONL as it completes, with its `stop_reason`: the answer is the text that ends
the turn (`end_turn`), an aside is text before a tool (`tool_use`). Measured over nine
turns: the answer line lands 0.25–1.64 s (median 1.13 s) before the `Stop` hook. It ducks at
once, no grace. `TranscriptWatcher` follows a session from the hooks' `turn-start` (which
carries `transcript_path`) to its answer, reading only what is appended, four times a
second; a line is parsed only if it holds `"end_turn"`, and only its type, `isSidechain`,
`stop_reason` and block kinds are looked at — never the text. It follows nothing unless
`DuckAt` is `on-response-start`, and the tracker takes an answer only for a session whose
send it heard. The end takes one last look before it reaches the tracker: the answer line
lands 0.13 s after its timestamp and `Stop` can follow 0.2 s later, a race a 250 ms look
loses about half the time (measured 2026-09-23 with a probe on the file's growth). Verified live with a made-up session: `turn-start` → line appended →
`answer written` → duck. It works with the window in front, behind another one or
minimised, in a terminal and in an editor.

**The Code tab through UI Automation, 2026-09-22 → 23, removed.** The first reader looked
at Claude Desktop's Code tab: the tab does not stream, the final answer appeared whole
0.08–1.1 s before `Stop`, and the answer was told from an aside by height (asides measured
23–73 px, threshold 120) or by holding a list, a table or a code block. It had three faults
the transcript does not: a window *behind another one* is as still to UIA as a minimised
one, so the answer was missed and `Stop` + 1.2 s ducked; a redraw that briefly showed fewer
tool rows read as a new turn and announced the answer again, five times in one turn; and a
tall aside passed for the answer 3 s early. Compared over 14 turns logged by both, the
transcript was earlier in 12 (by 0.15–0.63 s), level in one, and "later" only in the turn
where the tab had taken an aside for the answer. Elliot chose to remove it rather than mend
the heuristic; `working` (a tool after what looked like the answer) went with it, since an
`end_turn` line is never taken back.

`Stop` stays the fallback, with the usual grace: a hook payload without `transcript_path`,
and a transcript that cannot be read. The send restores, as under `on-response-end`. Claude Desktop's
chat keeps ducking at the end. The choice
is kept in `HKCU\Software\Viblyy\DuckAt`, in the extension's words.

**A task still running in the background, 2026-10-12.** Claude Code ends its turn when it
has started something in the background (a build, a watch, a subagent) and is woken when
that is done: `Stop` fires at once, and the turn that follows starts with a
`UserPromptSubmit` of Claude Code's own. So "started, I will be back" ducked as a finished
answer. Elliot asked for a choice, and Settings has it: **While a background task runs**,
*Go down* (the default, and what the app always did) or *Stay up*
(`HKCU\Software\Viblyy\WhileTasksRun`, `go-down` or `stay-up`).

`Stop`'s input carries `background_tasks`, one entry for each task in flight and an empty
list for none. Claude Code's hooks reference gives it as the way to tell "done" from
"paused waiting for background work to wake it back up". `viblyy signal` counts the entries
and sends the number as `tasks` on the `turn-end` (`SignalCommand.ParseHookInput`); an
entry's description and command line are never looked at. Under *Stay up* an end whose
`tasks` is above 0 is not an end: the session stays `Working`, no duck is scheduled, and
the end that says 0 ducks after the usual grace.

- **As it arrives** has the answer before `Stop` has said anything. So `PostToolUse` for a
  tool call that started a task (`run_in_background` in its input, `async_launched` or a
  `backgroundTaskId` in its result) sends `tasks: 1` on its `resumed`, and an answer written
  while the session is thought to have a task waits for its end. The number is kept from
  the last end and never taken down in between, because a send can be a task reporting back
  or a person typing, and the hook does not say which. The last answer therefore ducks at
  `Stop` plus the grace, not as it is written. An answer that did duck before any hook told
  of a task comes back up at its end.
- A permission prompt ducks as ever, and other sessions are not touched.
- The Code tab's button stays unheard while its local session waits: that session is
  `Working`, which is what `TwinHeld` asks.
- **The price:** a task that never ends, such as a server left running, keeps its
  session's answers from moving the music for as long as it runs.
- **Not covered:** what has no hooks. A cloud session in the Code tab, claude.ai in the
  browser and Codex duck at each end as before. `session_crons`, the scheduled wake-ups in
  the same input, is not counted.

Tried live on Elliot's PC the same day, each case read off the log, with Bash commands
put in the background from a session in Claude Desktop's Code tab:

- *Stay up*, both `DuckAt` choices: no duck at the end that left a task running, and a duck
  1.2 s after the end that left none. That end is what proves `Stop` sends
  `background_tasks`: without it the first end would have ducked.
- *Stay up* and *As it arrives*: the answer written after a task had started moved nothing,
  so the `PostToolUse` count arrived before the answer did.
- Two tasks of 20 s and 50 s: up through the end after the first, down after the second.
- A message typed while a task ran: its answer moved nothing.
- Claude Desktop minimised throughout: the session file's "the turn was counted as
  finished" (`CodeSessionFiles`) moved nothing while the task ran.
- A task that failed (exit code 1) woke Claude Code like one that succeeded, and its end ducked.
- A background subagent, which itself put its wait in the background: both counted, and
  the music stayed up until the second was done.
- *Go down*, both `DuckAt` choices: a duck at the end or the answer, the task running, as before.
- Claude Code in a terminal (the binary Claude Desktop ships, run from PowerShell): the
  same, start to end.

Not tried: a permission prompt while a task runs (Elliot's sessions run in auto mode, so
none was asked), and the Mac.

Before that, the hooks on that PC named the exe of an older build, which sent no count, and
the first end ducked. The hooks have to be connected again from the build being tried.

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

Five hooks in `~/.claude/settings.json` — two for the turn, two for
[the permission prompt](#the-permission-prompt), and one that releases a
[lock](#several-sessions-at-once) when its session ends:

```json
{
  "hooks": {
    "UserPromptSubmit": [{ "hooks": [{ "type": "command", "command": "viblyy signal turn-start --source claude-code" }] }],
    "Stop":             [{ "hooks": [{ "type": "command", "command": "viblyy signal turn-end --source claude-code" }] }],
    "Notification":     [{ "matcher": "permission_prompt",
                           "hooks": [{ "type": "command", "command": "viblyy signal waiting --source claude-code" }] }],
    "PostToolUse":      [{ "hooks": [{ "type": "command", "command": "viblyy signal resumed --source claude-code" }] }],
    "SessionEnd":       [{ "hooks": [{ "type": "command", "command": "viblyy signal session-end --source claude-code" }] }]
  }
}
```

`waiting` and `resumed` are their own words rather than a second `turn-end` and
`turn-start`: `resumed` arrives after every tool call, and only the state machine knows
whether this session was waiting. The matcher value is unverified.

The hook gets the session id as JSON on stdin; `viblyy signal` reads it from there rather
than from an argument.

The same settings file is read by Claude Code in the terminal, in the IDE extensions and in
the desktop app's Code tab. If the hooks fire in all three, one source covers all three.
The Code tab is verified (2026-09-19): the hooks fired without a restart, and the first
real duck — Spotify to 15 % 1.2 s after `Stop`, back at `UserPromptSubmit` — came from
there. The terminal and the IDE extensions are expected to work too, but not yet verified.

**Installation started as a snippet, and is a button since 2026-09-25.** Writing into
someone's `settings.json` means merging with hooks they already have, and a merge that goes
wrong breaks their agent rather than our app, so at first `viblyy hooks` only printed the
block. Pasting JSON by hand was then the step a new person got stuck on. "Connect Claude
Code" in the window, and `viblyy hooks install`, write the six hooks in
(`ClaudeCodeHooks.Merge`): everything else stays in its order, Viblyy's own commands are
taken out first so a second connect after a move replaces them, and a file that is not
plain JSON (comments, trailing commas) is left alone rather than written back without them.
The first version of the file is kept as `settings.json.before-viblyy` and never
overwritten. Claude Code picks the hooks up from its next message, as measured in Claude
Desktop's Code tab the same day.

**And a button to take them out** (2026-09-25, from the launch review). A Store package runs
no code on its way out, so an uninstall left the hooks in `settings.json`, calling an exe
that was gone on every message. Once connected, the button in Settings reads *Disconnect*
(`ClaudeCodeHooks.Remove`): Viblyy's commands go under any event, an event or `hooks` itself
goes only if the removal emptied it, and a file with none of ours comes back byte for byte.
The privacy policy and the support page say to disconnect before uninstalling. *Connect
again* went with it: the packaged hooks call the execution alias, which does not move.

Other terminal agents are later, one at a time, and each is measured before it is listed —
the same rule as the provider registry. Some only signal the end of a turn; then the send
has no source and the music would stay down, so an agent with only one hook is not
supported until something stands in for the other.


**Claude Code in WSL, 2026-09-27.** Found in the launch review: Claude Code run in WSL reads
the Linux home's `~/.claude/settings.json`, not the Windows one "Connect" writes, so it called
nothing and Viblyy heard nothing. Before native Windows support, WSL was the only way to run
Claude Code on Windows, so it is not a corner.

A program in WSL can start a Windows exe through WSL's interop, and the exe runs as the
Windows user, so `viblyy signal` reaches the same pipe. `Wsl` finds the distributions in the
registry (`HKCU\...\Lxss`, which starts nothing) and leaves out Docker's and Rancher's.
Settings shows **Claude Code in WSL** where there is one, and Connect writes the same six
hooks into each distribution's settings through `\\wsl$`:
- The exe by its Linux path, `/mnt/c/.../viblyy.exe`, under the mount root wsl.conf gives.
- `--wsl <distro>`, so the transcript's Linux path is read from Windows under `\\wsl$`.
  Only "As it arrives" needs it.
- `|| true`, because Windows' uninstall cannot reach these either, and a Linux shell would
  say "not found" after every message.

The home is the default user's: `[user] default` in `/etc/wsl.conf`, or else `DefaultUid`
in the registry, looked up in `/etc/passwd`. Reaching those files starts the distribution,
so it happens only on Connect and Disconnect. Which distributions are connected is kept in
`HKCU\Software\Viblyy\WslHooks` rather than read back every few seconds.

CI proves the trip on a real distribution (`tools/verify-wsl-signal.ps1`, the `wsl` job, on main and on manual runs):
the path `wslpath` gives, every signal from a Linux shell arriving, and a hook whose exe has
gone exiting 0. The runner has WSL 1, and a laptop mostly has WSL 2. What it costs per hook
there is not measured.

Claude Code over SSH or in a dev container runs on another machine as far as the pipe is
concerned. It stays out of reach, like a session in the cloud outside Claude Desktop.
### Source 2 — AI in its own program

**Measured 2026-09-19 for Claude Desktop.** The full result is in
[`architecture.md`](architecture.md#claude-desktops-chat-read-from-outside--measured-2026-09-19).
In short:
- The stop button ("Stop response") gives the start and the end while the window is focused
  or covered.
- While it is minimised, the tree stands still until the window is shown again, so UIA alone
  cannot serve the walk-away case.
- Claude Desktop did not send a Windows notification for any chat answer; with its
  notifications on, it went to the phone instead (D6b, same night). A minimised chat has
  no end signal yet.

Decided 2026-09-19: both. **D6a**, the stop button, is built. `ClaudeDesktopWatcher` looks
for "Stop response" in Claude Desktop's window every half second and posts turn-start and
turn-end as the session `claude-desktop/chat`. Nothing counts while the window is minimised,
and a button that goes away within 2 s of a restore is the tree catching up, not an answer
ending (`StopButtonTurns`). The Code tab's button is called "Stop" and was left to the hooks
until 2026-09-27. Since then it is read too, as `claude-desktop/code`, for sessions in the
cloud, and a local session's hooks win over it (see
[`architecture.md`](architecture.md#claude-desktops-code-tab-with-a-cloud-session--measured-2026-09-27)).
Verified the same night: three chat turns ducked 1.2 s after the answer, and a minimised one
left the music where it was. **D6b**, the notification, was measured and does not carry the
signal. The listener works, but the answer is announced on the phone, not on Windows (see
[`architecture.md`](architecture.md#claude-desktops-chat-read-from-outside--measured-2026-09-19)).
Neither does the taskbar or the title: four turns, no flash and no change.

What moved was Claude Desktop's CPU, and D6b reads the end of a minimised answer from it
(`MinimisedAnswer`). A steady 0.3–0.9 % means the answer is streaming, and 0.0–0.1 %
before and after it. The end is five seconds in the streaming band, then three at or below
0.15 %. It is counted only after the stop button was seen in the turn, and only while the
window is minimised. Replayed over the four measured turns, it ended each of them once,
2–5 s after the answer did (`MinimisedAnswerTests`). Every end taken this way is logged.

Not measured, and the way it will go wrong:
- An answer that pauses mid-stream for a search looks like an end.
- A Code session working in the same window holds the plateau up.
- A send followed by a minimise within half a second is never seen as a turn.

The questions the run was built on:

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

**Not built yet; said instead, 2026-09-27.** Found in the launch review: in any language but
English the watcher finds no button, the chat and the Code tab's cloud sessions are never
followed, and nothing said so. Claude Desktop 2.9939 ships eleven languages (`*.json` next
to its exe: de-DE, en-US, es-419, es-ES, fr-FR, hi-IN, id-ID, it-IT, ja-JP, ko-KR, pt-BR).
Its code keeps the choice as `locale` in `%APPDATA%\Claude\config.json`, and without one
takes the first of Windows' preferred languages it has, by the whole tag and then by the
language alone, else en-US. `ClaudeLanguage` works it out the same way, reading only that
key. Not English, and Viblyy says "You need to use Claude in English": once as a
notification per start, as a bar on Now until the language changes or it is hidden (for that
language only), and in the setup's Claude Desktop row. The Where step says "set to English"
from the start. The labels as data per language are still the real fix.

The ChatGPT app and Copilot follow the same run, after Claude, one at a time.

### Build order

| Step | Contents | Depends on |
|---|---|---|
| D1 | Split `desktop/` into a library (`AudioSessionController`, `MediaControls`, `DuckOrchestrator`) and two programs: `vibly-probe` stays the measurement tool, `viblyy` becomes the app | — |
| D2 | The inbox and `viblyy signal`; verified by hand, a terminal sending lines to a running app | D1 |
| D3 | TurnTracker with its tests, wired to `DuckOrchestrator` | D2 |
| D3b | Rule 1 through the event-context GUID, replacing the value comparison | D3, and hardware to verify it on |
| D4 | Claude Code hooks, dogfooded for real | D3 |
| D5 | The Claude Desktop measurement run, questions 0–3 — run 2026-09-19; 0, 1a and 2 answered, 1b, 1c and 3 open | — (can run in parallel) |
| D6a | The UIA watcher: the stop button while the window is visible — built | D3, D5 |
| D6b | A signal for a minimised window. The notification, the taskbar flash, the title and the network all fall. The chat's own cache on disk carries it, exact to half a second, with the CPU behind it as a safety net. Built and measured live 2026-09-21 | D6a |
| D7 | Tray icon, autostart (`HKCU\…\Run`, no admin; a startup task when packaged), the session setting in the tray's menu — built | D4 |
| D7b | An MSIX package for the Microsoft Store, self-contained, packed by `tools/pack-msix.ps1` in CI; the Store signs it — built, 1.0.1.0 submitted 2026-09-22 | D7 |
| D8 | [The window](#the-window): Now and Settings, light and dark, the curve and today's line, the music back up by hand, a second start opening the running app — the flyout by the clock, pausing, and the icon's states — built | D7 |

Code signing was last in the order and first in importance for selling it: an unsigned exe
meets SmartScreen on every machine, and on a managed one it may not run at all. The Store
settled it — it signs the package it certifies — so no certificate of our own was needed.
Only a copy distributed outside the Store would need one.

### Several sessions at once

Decided 2026-09-18. Rule 5 — the most recent send owns the music — fits tabs, where you
look at one at a time. Three Claude Code sessions in parallel is common, and under rule 5
two of them would finish unheard. So it is a setting with two values:

| `sessions` | duck | restore |
|---|---|---|
| `any` (default) | when any session ends a turn | when you send in any session |
| `locked` | when the locked session ends a turn; the others are ignored | when you send in the locked session |

`locked` is the desktop counterpart of the extension's
[locked tab](architecture.md#a-locked-tab--when-rule-5-isnt-enough). You choose the session
from the tray menu, which lists the live ones by folder — the hook's stdin carries `cwd`
next to `session_id`, so the app knows both without asking. When the locked session ends
(Claude Code's `SessionEnd` hook) the setting falls back to `any` and says so; a lock on a
session that no longer exists would be a Viblyy that has silently stopped working.

Under `any`, a turn-end while another session still works ducks anyway. The one that
finished is waiting for you, and that is what the duck says.

### The permission prompt

Decided 2026-09-18: it ducks. Claude Code waiting for your approval is a turn that has
stopped on you, the same as a finished answer.

- **Duck** on the `PermissionRequest` hook, which runs the moment the dialog shows, after a
  grace of 5 s rather than rule 3's 1.2 s. `Notification` stays behind it: in the Code tab
  it came 6.4 s after the dialog, and not at all for one approved within 15 s.
- The `Notification` hook, the first way:
  Only the notification for a permission prompt, not the one for sitting idle: the idle
  one follows a `Stop` that has already ducked. The `permission_prompt` matcher was
  verified live on 2026-09-21, in Claude Desktop's Code tab. The prompt arrived about 3 s
  after it showed, and with the old grace the music went down and came back 2.8 s later,
  when the prompt was approved while being looked at. An approval inside the 5 s now
  moves nothing, and someone who is away still hears the music go down. An answer ending
  in another session meanwhile ducks on its own 1.2 s.
- **Restore** on `PostToolUse` in the same session — the tool has run, so you approved it.
  Approving is not a prompt, so `UserPromptSubmit` never fires, and without this the music
  would stay down through the rest of the turn.

`PostToolUse` fires after every tool call, not only approved ones. The app ignores it
unless that session is waiting for approval, but the client still starts once per tool
call. That makes the start-up time above a harder requirement, and the NativeAOT client
more likely than not.

A denied tool has no `PostToolUse`. The music then stays down until the session's next
`Stop` or your next prompt — acceptable, since a denial usually means you are about to
write something anyway.

### Music that starts while ducked

Decided 2026-09-18: it plays at full volume, as in the extension. Starting a player is the
hand (rule 1), and the extension reads `play` exactly that way (`media-tap.js`, the
`pause`/`play` listeners). The new source is ducked at the next turn-end, not the current
one — the app and the extension behave alike, and a play button that seems not to work is
worse than music that is briefly too loud.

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

## A duck outlives a crash

Found in the launch review, 2026-09-25. Windows keeps each program's volume between runs, so
a duck standing when Viblyy crashed, was ended in Task Manager, or lost the machine's power
brought the player back at 15 % — and the tables that said it was ours were memory, gone
with the process. Rule 1 then made sure no later run touched it.

Each duck is now also written to `ducks.json` beside the log (`DuckJournal`), under the
session's identifier: the device and the exe's path, which is what Windows keeps the volume
under, where the process id is gone with the process. The file is rewritten at every duck,
rebase, relevel and restore, through a temporary file and a move, and deleted when nothing
stands — a clean run leaves nothing.

The next start reads it, and the watchdog settles each record when its player is seen
(`Recovery.Judge`):

| The player now | What happens |
|---|---|
| at the level we left (± 0.02) | put back to the volume before the duck |
| anywhere else | left alone: a hand moved it, or Windows did not keep it |
| not running | waited for, up to 30 days |
| a new duck in this run | the recorded volume is its baseline, not the 15 % it came back at |

Only the volume is recovered. A player paused under *Pause* stays paused after a crash: it
says so on its own button, and starting music by itself at the next login would be worse.

`DuckJournalTests` holds the rule and the file.

## Building it

CI builds and tests every pull request touching `desktop/`
(`.github/workflows/desktop.yml`), and its artifact is the one tested by hand. Since
2026-09-19 one development machine also has the .NET SDK (10 since 2026-09-29), so
`dotnet test desktop/Viblyy.Tests` runs locally as well.

Three projects since 2026-09-18, sharing their settings through
`desktop/Directory.Build.props`:

| Project | Output | What it is |
|---|---|---|
| `Viblyy.Audio` | library | WASAPI, SMTC and `DuckOrchestrator` — the hands |
| `Vibly.Probe` | `vibly-probe.exe` | the measurement tool above; the published artifact |
| `Viblyy` | `viblyy.exe` | the app, a Windows program with a tray icon; published as the `viblyy` artifact, framework-dependent (6.9 MB zipped, needs the .NET 10 runtime) |
| `Viblyy.Tests` | — | xUnit, run by CI on every pull request; everything that can be tested without a desktop |

The Store build is the same app, self-contained, packed as MSIX by `tools/pack-msix.ps1` on
every run — so a broken manifest fails the pull request — twice: with the Store identity,
which is the file uploaded to Partner Center, and with a development identity to install by
hand. Both are the `viblyy-msix` artifact, uploaded only when the workflow is run by hand
(at 147 MB a copy is a third of the storage quota) and kept for a day. `-Version` sets the number, which must end in
`.0` and be higher than the last one uploaded; it is bumped right before an upload, not
before.
