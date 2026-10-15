# Viblyy

Turns the music down when an AI answer has finished streaming, and brings it back when
you send the next message.

Not at the first token — the music should play through the whole generation. It is
afterwards, when you are going to read and think, that the quiet is needed.

## What exists

| Part | Where | Status |
|---|---|---|
| Chrome extension (MV3) | `extension/` | in the Chrome Web Store (1.0.6 live; 1.0.7 is the next upload): the AI sites in the registry, web music players |
| Windows app, Viblyy Desktop | `desktop/` | in the Microsoft Store (1.0.1.0 live, ID 9MZ572TK9D35): Claude Code through its hooks, the Claude desktop app, any program playing sound — music first, and films and series in apps such as Netflix too |
| The provider registry | `extension/src/registry/providers.json` | works: remote updates from `https://viblyy.com/providers.json` |
| The website | `site/` | viblyy.com, served by Cloudflare Workers from this repository (`worker/`, `wrangler.jsonc`) |

Both stores are live, but nothing has been shown or marketed yet (2026-09-25). The next
uploads wait for the desktop design work, so the numbers above are bumped right before
they go up, not before.

**Each part is a whole product on its own, and together they are linked.** The extension
covers the browser: the AI it watches is in a tab, and the music it turns down is in a tab.
The Windows app reaches what the browser cannot — Claude Code, the Claude desktop app, and
music in any program. With both installed and "Link with Viblyy Desktop" turned on in the
extension's settings, they talk through Chrome's Native Messaging (since 2026-09-23): the
tabs and the players move for the same answers whichever side saw them, and the app is
where the music is set up — the popup hands its controls over to it while the two are
linked. The link that existed until 2026-09-03 was a different one, and the reasons it was
removed still decide the shape of this one; see
[Two products, one boundary](docs/architecture.md#two-products-one-boundary) and
[`docs/desktop.md`](docs/desktop.md), "The browser, through the extension".

**Viblyy Desktop asks for an account; the extension never does** (since 2026-09-27). The
account is an email address, signed in through the browser; nothing about the music or
Claude is sent with it. Free for now; a daily allowance and a subscription come later. The
plan, the flow and the setup of WorkOS AuthKit, which runs the sign-in, are in [`docs/accounts.md`](docs/accounts.md).

The architecture and the reasons behind it are in
[`docs/architecture.md`](docs/architecture.md). Verified measurements per service in
[`docs/providers/`](docs/providers/). The Windows app has its own document —
[`docs/desktop.md`](docs/desktop.md) — covering what it follows, the window, the link with
the extension, the SMTC fallback and the WASAPI/SMTC identity bridge. Everything that goes
into a store submission — listing copy, permission justifications, the data declarations —
is written down rather than composed in the dashboard:
[`docs/store-listing.md`](docs/store-listing.md) for Chrome,
[`docs/msstore-listing.md`](docs/msstore-listing.md) for Microsoft.

## Installation

The extension:

1. `chrome://extensions` → turn on **Developer mode**
2. **Load unpacked** → choose the `extension` folder
3. That is all. The supported services ship in the manifest and are granted on load, so
   Viblyy works without anyone opening its settings — the settings page is where you see
   what it reaches and change how it behaves, not where you switch it on.

**Without a clone.** On a machine where you cannot install git — a work laptop, no admin
rights — open the latest run of the `extension` workflow under **Actions**, download the
`vibly-extension` artefact and unpack it. The `vibly-extension` folder inside is the one to
point step 2 at. Nothing needs installing, and the suite has to be green for the artefact
to exist at all.

Unpack over the same folder every time and the reload button on the card is enough. A new
path each time gives you a second card and two installations fighting over the same tabs —
and the reload button on the old one will keep faithfully reloading the old code.

**Which code is loaded?** Read `SOURCE.txt` in the folder, or run
`console.log(await (await fetch(chrome.runtime.getURL('SOURCE.txt'))).text())` in the
service worker console — that one reads from wherever Chrome actually loaded, so it
answers even when you are not sure which folder that is. `version` in the manifest cannot
answer it precisely: it moves once per release, not once per build.

The extension asks for fourteen named origins at installation — the AI and music services
it supports — and for nothing wider than that. There is no wildcard over the web, so Viblyy
never sees addresses to sites outside the list, and the settings page shows exactly what
it can reach.

Fourteen origins is thirteen services: Bandcamp needs both `bandcamp.com` and
`*.bandcamp.com`, because albums play on artist subdomains. Thirteen is also the number
the settings page prints, and the reason the two are not the same as the count of names
in the store listing — Claude, Claude Code and Cowork are three products on one origin.

The Windows app is for AI outside the browser — Claude Code and the Claude desktop app —
and for music playing in an **application**: the Spotify desktop app, Tidal, foobar2000,
VLC. If both the AI and the music are in the browser, including Spotify installed as a web
app, the extension is all there is to install; with both, "Link with Viblyy Desktop" in
the extension's settings joins them.

For users it comes from the Microsoft Store. For development it is built in GitHub Actions
— the `desktop` workflow, which runs on every pull request touching `desktop/` and by hand
from **Actions** (`gh workflow run desktop --ref <branch>`). Its artefacts:

| Artefact | What it is | Kept |
|---|---|---|
| `viblyy` | the app, `viblyy.exe`, framework-dependent (needs the .NET 10 runtime) — copy it anywhere and run it | three days |
| `viblyy-msix` | the app as MSIX packages: the Store build uploaded to Partner Center, and a development build to install by hand — only from a run started by hand | one day |
| `vibly-probe` | the measurement tool, self-contained | three days |

**They are kept for days, not ninety.** The probe alone weighs about 89 MB, and ninety days
of those is what exhausted the shared storage quota on 2026-08-29 — which took down the
`vibly-extension` artefact with it, on a build that was otherwise green. If the run you
want is older than that, run the workflow by hand; it rebuilds from the same commit.
Running the app and its Store package is in [`docs/desktop.md`](docs/desktop.md).

## Adding a new service

All knowledge about individual sites lives in `providers.json`. No code should need
changing.

**Never guess endpoints or selectors.** Run the inspection script and measure: see
[`docs/inspection.md`](docs/inspection.md).

An AI service:

```json
{
  "id": "example",
  "label": "Example",
  "match": ["*://example.com/*"],
  "network": ["*://example.com/api/*/completion*"],
  "networkExclude": ["*://example.com/api/*/title*"],
  "abort": ["*://example.com/api/*/stop*"],
  "send": { "source": "dom", "confirmWithinMs": 10000 },
  "dom": {
    "stopButton": "button[aria-label=\"Stop\"]",
    "input": "div[data-testid=\"composer\"]"
  },
  "heuristic": { "enabled": false }
}
```

If the service has no usable network signal — the stream goes over WebSocket, which
`chrome.webRequest` doesn't see — the entry instead sets:

```json
{
  "completion": "dom",
  "send": { "source": "dom", "confirmWithinMs": 0 },
  "dom": { "stopButton": "button[aria-label=\"Stop\"]", "input": "div[aria-label=\"Prompt\"]" }
}
```

Then the stop button is the completion signal. `confirmWithinMs: 0` is not a detail:
without it Viblyy waits for a request that never comes and ducks the music mid-answer.
**The order in the `ai` list matters** — the first matching entry wins, so an entry with
a narrower `match` has to come before the broader one.

What makes or breaks the entry:

- **`network` has to be narrow.** Under the same prefix there is almost always title
  generation and abort commands, often as POST. If the pattern hits them, the music is
  ducked at the wrong moment. Use `networkExclude` when the prefix can't be told apart.
- **`abort` skips the grace period.** A user abort is unambiguous and should give quiet
  immediately, without the 1200 ms that protect against multi-stream turns.
- **`heuristic` should normally be off.** The silence heuristic reads a pause as the
  answer being over, and services with a reasoning mode are silent for several seconds
  mid-answer. Only turn it on for services without a usable network signal, and then
  with a threshold around 15 seconds.

A music service usually needs only this:

```json
{ "id": "example", "label": "Example", "match": ["*://example.com/*"], "strategy": "generic" }
```

The generic layer handles almost everything. An adjustment is only needed if the player
writes its own volume back, and that shows in the copied report.

If it writes back **its own saved value** instead of the value before the duck, the
generic guard is not enough — it looks for the wrong number and releases the duck
silently. Then `"reassertWhileDucked": true` is set on the entry, as for `youtube` and
`ytmusic`. The flag lets the tap take the volume back without looking at the value it
landed on, so it must never be set on a guess: measure first, and read
`player-restored-volume-late` in the copied report as proof that it really is the
player and not you raising it.

Also add the service to the catalogue at the top of `extension/src/ui/options.js` so it
appears in the Services list — as a pill in its group, and as one that can be pressed
to grant access if the origin is not in the manifest.

## How the registry is updated

Three sources, the highest version number wins:

1. **bundled** — `extension/src/registry/providers.json`, works offline
2. **cache** — the most recently fetched remote version, in `storage.local`
3. **remote** — fetched every twelve hours

To publish a change: raise `version`, copy the file over `site/providers.json`, and push to
main — Cloudflare deploys the site, and it is served at
`https://viblyy.com/providers.json`. Done, and still no store release, which is the whole
point. Users get it within twelve hours without reinstalling. Don't forget the version bump: a
remote file with the same or a lower version than the bundled one counts as already
known and is ignored without looking like an error.

### What a fetched registry has to satisfy

Four rules, checked before a fetched file replaces the one in use. Any of them failing
keeps the current registry, writes `registry-update-failed` to the event buffer, and
says nothing at all to the user — there is no failure here anyone can act on, and Viblyy
goes on working on the registry it has.

1. **It parses and has the shape the code reads** — `version` a number, `ai` and `music`
   lists, every provider with an id and at least one scheme-qualified pattern. A file
   that validates halfway is the dangerous one: it applies, and a pattern that isn't
   there turns off detection for a service that worked yesterday.
2. **Its version is higher than the active one.** Never a downgrade. An equal version is
   the ordinary outcome, twice a day forever, and is not recorded as a failure — twenty
   entries is the whole event buffer, and a line every twelve hours would push out what
   it exists to keep. A *lower* version is recorded: that is either a mistake at the
   source or an attempt to walk an installation back onto older patterns.
   **And at most a thousand ahead of the bundled one**, a whole number. The highest version
   wins, so the number is also a lock: a file served once with an enormous version would
   stay the active registry, and every real one after it would be "older". A registry that
   is wrong can sit at most a thousand ahead, and a release whose bundled version is past
   it takes its place. The cache is held to the same limit when it is read.
3. **Every domain in it is already granted.** A registry may never widen Viblyy's reach.
   Without this, whoever serves the file decides which sites the extension gets access
   to, and the answer the user gave once per service on the settings page would be worth
   nothing. A new service in the registry stays inert until the extension holds that
   domain — which in v1 means shipping it in the manifest, since the field that let a
   person add one is parked until the optional permission returns. The entry waits in the
   registry meanwhile and applies the moment the domain is there.
   The check reduces each pattern to its host, so a path or a query on a pattern is not
   a new domain.
4. **The bundled file is always the floor.** Whatever happens remotely, the version in
   `extension/src/registry/providers.json` is there to fall back on.

`tools/verify-registry-guard.mjs` measures all four against the real module.

**The registry contains data only, never code.** A remotely fetched file that could
execute something would be a back door into every installation.

The URL is a constant in `extension/src/background/registry.js`. It is deliberately not
a setting: there was a field for it and an "Update now" button beside it on the settings
page, and neither had a failure behind it a person could fix. As a constant the source
of every match pattern is in the diff and in git history, rather than in a storage key
whose value nobody can see after the fact.

The check runs on a `chrome.alarms` schedule every twelve hours, plus once at install
and once at browser start. No button, no indicator. The only place its state is visible
is the support report — `bundled v15 · active v17 · last check …` — where a check that
has stopped happening can actually be read.

## Troubleshooting

**Start with the report.** On the settings page, under **General**: *Something not working?*
→ **Copy diagnostic info**. It puts a plain-text summary in the clipboard — version,
browser, which services are open, when the music was last turned down, how many ducks
today, when each AI domain was last observed doing anything, and the last twenty things
that happened. That last list is a ring buffer in `chrome.storage.local`, so it survives
the browser being closed; it is also the only place an anomaly is written down now that
the diagnostics list is gone.

The report carries domains and never addresses — no path, no query, no tab titles,
nothing from any page or conversation. That is a promise with a test behind it, not a
convention: `tools/verify-support-info.mjs` feeds the worker tabs whose titles and URLs
read like private documents and fails if any of it reaches the payload.

For anything the report doesn't answer, the service worker console:
`chrome://extensions` → **service worker** on the Viblyy card.

**Nothing happens when an answer finishes.**
Check `(await viblyStatus()).detection.hasWebRequest`. If it is `false`, reload the
extension. Then check that the AI service is in `grantedOrigins` — without host
permission Chrome delivers no network events for the site, whatever the permission says.

**"Something is playing, but Viblyy can't reach the tab."**
The music tab isn't allowed. Open the settings and switch the service on. Viblyy cannot see
which site it is before you have done so — that is the intent.

**The music isn't ducked even though the answer is finished.**
Run `(await viblyStatus()).agents` and look at `elements`. If the list is empty the tap
finds no media element. Check that the page has been reloaded since the service was
allowed; content scripts are only injected at page load.

**The volume bounces back when Viblyy ducks.**
The player writes its own value back. The report shows `player-restored-volume`.
Viblyy takes the volume back three times and then gives up with `ducking-unsupported` —
then the service needs an adjustment.

**The duck slips after a few seconds, with nothing in the report about it.**
The player puts back its own saved value, which doesn't match what Viblyy is looking for,
so the event is recorded as you raising the volume. If the report carries
`player-restored-volume-late` it is confirmed, and the service needs
`"reassertWhileDucked": true` in the registry.

**The volume I raise myself goes back down.**
On a service with `reassertWhileDucked` the hand is only recognised once the value
climbs, i.e. at the second raise. Drag the slider and you win immediately; a single press
of the arrow key is pulled down once first.

**If I raise the volume mid AI turn, what happens?**
The baseline moves with it, and the proportion holds still. If you drag the ducked music
to twice the level you are saying the whole volume should be twice as high: the music
goes up there when the turn ends, and the next duck computes its percentage on the new
baseline. Viblyy never writes back the level you set — it is yours, the only thing that
changes is what Viblyy believes it means. Lowering works the same way.

Before 2026-08-14 Viblyy let go instead: the level you dragged to stayed as the new normal
volume, and the next duck computed its 15 % on the already ducked level. The music crept
downwards with every message. If you see that behaviour, the extension has not been
reloaded.

One deliberate exception: if you touch the volume while the music is already fading back
up, the hand wins outright — then the turn is over and there is no duck left to move.

To see what Viblyy believes about the baseline: `(await viblyStatus()).agents` shows
`volumeBeforeDuck` per element. That is the volume the music returns to, and the one the
next duck computes its percentage on.

**The music came back although I didn't send anything.**
The DOM sensor reads every Enter in the composer as a send, deliberately: waiting for
confirmation would cost the very seconds it exists to win. If no request follows within
ten seconds, Viblyy ducks again.

**The music is turned down although no AI turn is running.**
Enter in the composer is the only thing that should be able to cause that, via the undo
above — and the duck then comes ten seconds later, which is far enough after the
keystroke not to read as a consequence of it. If it happens without you having touched a
composer on an AI service, it is a bug: the sensor used to run on every allowed origin
and counted Enter in any text field — and a click on any button labelled "Cancel" — as AI
signals. Fixed 2026-08-14. The page console should say
`[Vibly/sensor] passive — no known AI service on this site` on a music site. If it
doesn't, the tab hasn't been reloaded since the update; content scripts are not
re-injected by Chrome.

**The "turn down to" slider won't go below 1 %.**

Deliberate. 0 % is not a duck but silence, and for silence there is pause mode — which
also does what the player expects instead of letting it play on for deaf ears. There is a
technical reason too: at exactly 0 Chrome stops counting the tab as audible, and then Viblyy
can't find it while you are still dragging. The music didn't follow back up until you
released. 1 % sits on the right side of that line.

**The music stays at a ducked level after you reload the extension.**
Should not happen since 2026-08-20: the worker takes the duck back itself at every load,
and the log then says `sweep after reload: N element(s) back in M tab(s)`. If it doesn't,
check in this order:

1. **Is the line in the worker's console?** If it is absent entirely the sweep never
   started — open `chrome://extensions`, click *service worker* and run `viblyRecover()`
   by hand.
2. **Does it say 0 elements?** Then the sweep arrived but the tap had nothing to hand
   back. Has the music tab been loaded since the tap last changed? Content scripts are
   not re-injected by Chrome, and a tap from before `duckedByTurn` doesn't recognise its
   own ownership.
3. **Is the tab not mentioned at all?** The sweep only touches tabs whose address Viblyy
   can see, i.e. origins you allowed in the settings — and never discarded tabs.

The last resort is the same as before: drag the player's own slider up, or reload the
music tab.

That the trap was allowed to stand cost dearly, and the reason is worth remembering: this
text used to explain the failure by saying the new tap was empty. It wasn't — the tap runs
in the page's own world and survives a reload with all its memory; it is the bridge to the
worker that dies. The explanation was reasoned, not measured, and it turned "the music
doesn't come back" into something you were supposed to put up with. The measurement is in
[architecture.md](docs/architecture.md#the-tap-survives-a-reload-the-bridge-does-not) and
can be repeated with `node tools/probe-extension-reload.mjs`.

**The log says "the music is left alone (rule 5)".**
The signal came from an AI tab other than the one in control. Background tabs may not
touch the music — neither duck it nor bring it back.

**With two AI tabs open the music jumps up and down.**
Rule 5 follows the tab you used last, so clicking over to the other tab moves control
there. Open the popup and choose a tab under **Which tab controls the music** — the
locked tab controls until you release the lock, and other AI tabs can finish writing
without it being heard. If the log says `(rule 5, locked)` it is the lock stopping a
signal, not focus.

**The "Which tab controls the music" picker isn't visible.**
It is only hidden when Viblyy sees no AI tab at all. Run `await viblyTabs()` in the service
worker console. Music does not have to be playing — the picker lists AI tabs and never
looks at audio.

- `viblyTabs is not defined` → the extension is running older code than this. Reload it at
  `chrome://extensions`, and the tabs after that.
- `tabs: []` → Viblyy sees no AI tabs. Either the service isn't allowed, or the tab is on an
  address that doesn't match the provider's pattern.
- a full list but no section in the popup → the popup is old, reload as above.

Don't run `chrome.runtime.sendMessage` from the worker's console to ask the same thing: a
message from the worker is never delivered to the worker's own listener, so it looks like
the extension is broken when it is only the wrong way to ask.

**The music is pushed to full volume when I send.**
Existed in `resumeMode: "always"` until 2026-08-14: `restore` went to volume 1.0 on
everything Viblyy hadn't ducked itself. Fixed — without a measured starting volume the
element isn't touched at all. If it still happens, the extension hasn't been reloaded.

**In "As it arrives" the music goes down once and never comes back.**
Existed from the moment the setting shipped until 2026-08-28, on every service except
Claude Code and Cowork. The send did not restore, it *scheduled* a restore
`RESTORE_DELAY_MS` out, and the answer cancelled it on the way past. Measured on chatgpt
over four turns: the response headers land 430–1183 ms after Enter, so a 2000 ms window
lost the race every time. The first answer of the session ducked correctly and the volume
stayed there.

The send now restores immediately, on every service. The cost is deliberate and audible
on a fast one: the first answer text was measured 914–1882 ms after the send, so the
volume rises and falls again inside about a second. A mode that never raises the volume
is worse than one that raises it briefly. If you would rather not hear that, "When it's
done" is the mode that suits a service which answers immediately — it holds the music up
from the send until the answer is finished.

A stray Enter in a composer was the same fault from the other side: it raised the volume
and the ten-second undo could not take it back. If you still see either, the extension
has not been reloaded.

**In "As it arrives" the music drops before any text appears.**
Known, and measured rather than guessed: on services without `dom.answerText` the duck
fires on the response headers, which land before the first character — 260–699 ms when
the turn runs no tools, and further out the more work it does. Closing that gap needs a
measured answer container for the service — see
[`docs/inspection.md`](docs/inspection.md). Claude, Claude Code, Cowork, ChatGPT and
Perplexity, Copilot and Gemini do not have the gap either. **Every provider now ducks on
the text itself.**

**In "As it arrives" the music drops while Gemini is still thinking.**
Fixed 2026-09-01, the last surface to get an answer container, and the longest wait of any
that is not agentic: Gemini thinks before every answer. Measured over four turns — the
request goes out within 41 ms of Enter, and the first character of the answer arrived at
7996, 13360 and 14607 ms. Eight to fifteen seconds of quiet before there was anything to
read.

The thinking text lives outside the answer container, so no length threshold is needed. The
selector names Gemini's own streaming marker — `.markdown-main-panel .pending` — because a
bare panel selector reaches the *previous* answer being re-rendered, which lands 64 ms after
the next send carrying 6368 characters.

**In "As it arrives" the music drops while Copilot is still searching.**
Fixed 2026-09-01. Copilot has no network signal at all — the answer comes over a WebSocket
that `chrome.webRequest` never sees — so the stop button was the response signal, and a
button says the turn began. Measured over four turns: the button appeared 672 ms after the
send and the first character of the answer at 3640 ms on a web search.

Copilot is the first surface since Cowork to need a length threshold. Its tool status row
sits *inside* the message body, so a signal firing on the first character would fire on
"searching the web" instead. The selector is also scoped to the live turn: Copilot moves a
finished answer into a `backstage` container when the next turn starts, and 3436 characters
arrived there 85 ms after a send.

**In "As it arrives" the music drops while Perplexity is still searching.**
Fixed 2026-09-01, and it was the widest gap on any surface here: Perplexity searches
before every answer, so no turn is a turn without tools. Measured over three turns — the
SSE headers landed 2131 ms after Enter and the first character of the answer at 30366 ms
on a multi-step search. Twenty-eight seconds, with the search taking 93 % of the turn.

The container is `.prose p` and **not** `.prose`, which would have been a regression.
KaTeX keeps hydrating into a finished turn's `.prose` for half a minute afterwards, and
one such arrival landed 101 ms after the next send — earlier than the headers it was
meant to replace. The maths is not in a paragraph, so a paragraph-scoped selector cannot
see it.

**In "As it arrives" the music drops while ChatGPT is still searching.**
Fixed 2026-09-01, and it is the same fault claude had two days earlier — the headers say
the turn began, not that the answer did. Measured over three turns: the response headers
landed 767 ms after Enter and the first character of the answer at 3227 ms on a turn that
searched the web and drew a chart. The two turns that ran no tools were 632 and 277 ms
early, which is the same shape at a tenth of the scale.

ChatGPT is the first surface whose answer container needs no length threshold. On Claude
and Cowork the narration and the answer are the same markup, so a signal firing on the
first character cannot tell them apart; here the working phase is a shimmer in a
different subtree and the search result is a chart widget that labels itself `not-prose`.
Nothing measured writes into `.streaming-animation` before the answer, so Viblyy ducks on
its first character.

A second capture the same day closed the one doubt left. On a reasoning turn — the
chain-of-thought interface rendered, and the reasoning quota fell — the headers landed at
794 ms and the answer at 11117 ms. **Ten seconds of thinking and searching, and not one
character of it inside the answer container.** The container is clean for narration, tools
and thinking alike.

**In "As it arrives" the music drops the moment Claude starts searching the web.**
Fixed 2026-08-29, reported from claude.ai. The duck fired on the response headers, which
land about 1.3 s after Enter whether the model is writing the answer or starting a search
— the search runs inside the same stream, so the network cannot tell them apart.
Measured on the reported turn: headers at 1293 ms, the tool row at 2844 ms, the first
character of the answer at 7297 ms. Six seconds of quiet for a search nobody was reading.

claude now carries a measured `dom.answerText`, and it is the first provider to have one
alongside a network pattern. That combination had no rule in the code — the headers fired
regardless — so the field alone would have changed nothing; the rule that the text
outranks the headers is in `ai-detector.js`. The scale of the fault follows how much work
the turn does: the other two turns in the same capture were 1.9 s and 0.2 s early, which
is why it looked like it only happened when Claude did something.

Re-measured 2026-09-01 on a turn that ran tools for half a minute before answering: the
headers landed at 863 ms and the first character of the answer at **37712 ms**. Thirty-
seven seconds, six times the worst reading behind the original fix. The container and the
working signal both held — the tools wrote four times and never once after the answer had
begun.

If the music now stays up through the answer as well, the class has been renamed. Viblyy
ducks at the end of the turn in that case rather than not at all, so what you hear is
"As it arrives" behaving like "When it's done" — say so, and the container needs
re-measuring.

**In "As it arrives" it ducks on some turns and not others.**
Fixed 2026-08-28, the same day the send was made to restore immediately — the two are
the same event. `restore` clears `duckedByUs` in its ramp's onDone, 800 ms after it
starts, and `duck` skips anything already ducked. So an answer that arrived inside that
fade ducked nothing at all and the music stayed up. On chatgpt the answer lands 430, 654,
730 and 1183 ms after the send; three of those four are inside the fade, which is what
"not every time" looked like. A duck may now interrupt a restore that is still ramping,
and it keeps the baseline the restore was heading for rather than reading the half-faded
value — without that second half the music stepped down on every turn, 0.30 to 0.007
across four.


**The music came back although I didn't send anything.**
An Enter on an EMPTY composer is ignored since 2026-08-28 — nothing is sent, so it is not
a send. Before that it was announced like any other Enter and the undo did not arrive for
ten seconds, which under "As it arrives" meant the volume rose and stayed up that whole
time. An Enter on a composer with text in it is still announced immediately and still
revoked after ten seconds if no request follows: that is the credulity the head start is
bought with, and it is unchanged. An attachment with no text is the one real send this
drops, and it restores on the request instead, tens of milliseconds later.


**In Claude Code the music stays down after I answer a question with options.**
The button that hands the answer back was invisible to Viblyy until 2026-08-28: measured on
claude.ai/code it carries `type="button"` and nothing else — no aria-label, no
data-testid, no title, only the text "Submit". Answering was therefore not a send, and
under "As it arrives" nothing brought the music back while Code went on working. A
button whose whole text is the label now counts. Whole text, not a word inside it: the
card the options sit in is a `[role="button"]` whose text runs to a paragraph.


**In "As it arrives" the music stays up when I press stop.**
Fixed 2026-08-28, reported from Claude Code. The mode holds the volume up through the whole
working phase and has exactly one event that takes it down again: the answer arriving. Press
stop before that and no answer ever arrives, so nothing lowered the music — and nothing
would until some later turn answered. On a surface where a turn is minutes of tool work,
that is the whole of the fault. A stop now ducks exactly as an answer arriving does: after
one you are reading the same screen the quiet exists for. A restore armed by the tools
resuming is cancelled first, otherwise the music went down on the stop and came back up a
second later. Under "When it's done" a stop has always ducked immediately, with no grace
period — the two modes now agree about the stop button.


**On claude.ai/code the console says the composer was not found.**
`div[data-testid="chat-input"]` belongs to `claude` and `cowork`; Code's composer is
`div[aria-label="Prompt"]`. Seeing the first one on a /code page means the sensor is
running as the wrong provider, not that the registry is stale. It fetches its identity
once at injection, with the right URL, and the worker pushes a new one when the tab
navigates client-side — and until 2026-08-28 that push looked the provider up from the
url of ONE navigation step. Several arrive per navigation, intermediate addresses like
`https://claude.ai/` among them, and the lookups race: whichever resolved last decided.
The push now reads the tab's settled address instead, so the answer does not depend on
which step is being handled. Reload the tab to recover an old one; the first line the
sensor logs names the provider it believes it is.


**In Cowork the music goes down seconds after the send, long before any answer.**
Fixed 2026-08-29, and it got worse the longer a session ran — which is the tell. Cowork's
transcript is virtualised, so an older turn's `.standard-markdown` is mounted into the
DOM again, whole, as the feed re-renders around a new turn. Viblyy counted that as the
answer arriving. Measured with a probe mirroring the sensor's own counting: 1043 and 44
characters arriving four times each inside one turn, byte-identical every time, the first
of them 27 seconds before the answer began. Text being written never grows by the same
amount twice. An arriving container now counts only when it is the newest one on the
page — the answer being written always is, a re-mounted older turn never is.


**In Cowork the music goes down while it says what it is about to do.**
Fixed 2026-08-29 by the same instrument Claude Code got the day before, and the entry
that used to say Cowork did not need it was simply wrong. Measured over one agentic turn:
149 characters of narration at 20.6 s, 9.75 seconds of tool work, then the answer at
31.0 s running to 462 characters. `answerMinChars` for Cowork is 320 — the geometric mean
of 225 (the narration, including the 76 characters it re-mounts of its own paragraph) and
462, so the headroom is the same 1.42x on both sides.

The headroom is thin, and much thinner than Code's factor of 23. Two consequences follow
and both are deliberate: an answer shorter than 320 characters never ducks, and a turn
that narrates twice as much as the measured one still ducks early. If you see the second,
that is the case for measuring a `workingText` handle here — the counter resets whenever
the tools speak, which would leave the narration as the only floor.


## Development

The Windows part is built and tested in GitHub Actions, and that is the build that counts
— see `.github/workflows/desktop.yml`. Not every development machine has the .NET 10 SDK;
where it is missing, run the workflow on the branch instead of building locally. The
extension's checks are the `tools/verify-*.mjs` scripts, run with Node.

Before every upload to either store, both products are also tested together by hand:
[`docs/release-test.md`](docs/release-test.md). It covers what the automatic tests cannot:
installing from the Store, the hooks, Claude Desktop, the link with Chrome, a crash, and
an uninstall.

### The extension's identity

The `key` field in `extension/manifest.json` locks the unpacked extension's ID to
`fkfinomohnahlbcnpfaehlhpmelkhdgo` wherever the folder sits. Without it the ID is derived
from the path and changes every time the project moves — which clears every granted
permission, **and breaks the link with Viblyy Desktop**: Chrome only lets the app's Native
Messaging host talk to the extension ids named in its manifest (`NativeHost.ExtensionIds`),
and this is one of the two. The app installed from the Microsoft Store leaves it out
(`Packaged.IsStore`): the development package and a loose exe are the ones an unpacked
extension links with.

The Chrome Web Store build has an ID of its own, `ckfbbkmfpemaclbkapkmkoofckfdklof` — the
store strips the `key` — which is the other one. Store updates are tied to the developer
account, not to a key file.

The ID comes from the public key in that `key` field, which is committed. Its private half
is `vibly-key.pem` in the repo root — gitignored, never committed — and it is only needed to
pack a `.crx` under the same ID. Keep a backup anyway; it cannot be recreated.

Put no comments in the manifest. JSON has no comment syntax, and Chrome flags every
unknown key — including tricks like `"//key"`.
