# The Chrome Web Store listing

Everything that gets typed into the developer dashboard, written down here so the answers
are reviewed like code rather than composed in a text box at submission time. Google
treats a disagreement between these declarations, the privacy policy and the extension's
actual behaviour as a policy violation that can reach the publisher account — so each
claim below names the code that makes it true.

`tools/verify-listing-claims.mjs` holds the parts of this that a machine can hold: the
counts, the service names, and the short description against the manifest. It runs in the
gate with everything else. It cannot read prose, so the sentences around the numbers are
still yours to keep true.

Assets — the screenshots and the two generated tiles — are tracked separately. See
[Assets](#assets).

---

## Store listing

| Field | Value |
|---|---|
| **Name** | Viblyy — Turn music down while AI answers |
| **Short description** | Never touch the volume again. Music drops when an answer lands, back when you send. |
| **Category** | Productivity |
| **Language** | English (the extension ships no `_locales`; it is single-locale by construction) |

The name is the `name` field in `extension/manifest.json`, 41 characters against the 45
the store shows before it cuts. It was the bare word "Viblyy" until 2026-09-17, which is
the right name and the wrong listing: the store's own search weights the name field above
everything else, and nobody searches for a word they have not heard yet. What follows the
name is a description of what the extension does, which is what the field is for, and not
a run of brands — that is the list the store refused 1.0.4 for, and the name is the most
visible place it could have been repeated.

"Turn down" and not "mute", because Viblyy does not mute. The default leaves the music
playing at a share of its volume, and a name promising silence would be a claim the
product does not keep.

`short_name` is "Viblyy", six characters against Chrome's limit of twelve. Chrome falls
back to it wherever the full name will not fit, so the descriptor stays in the store and
out of the toolbar. `action.default_title` is the same word, for the same reason.

The short description is the `description` field in `extension/manifest.json`, 83
characters against a limit of 132. Keep the two identical — the manifest one is what
Chrome shows in the extensions page, and a user who reads both should not find two
products.

### Detailed description

The field is plain text — no bold, no italics — so the headings are typed in capitals.
This is the text for 1.0.4, rewritten on 2026-09-14. The first line is not the short
description again: the store prints that directly above this field, and the panel's copy
of 2026-09-11 opened by repeating it. "No server" went with the registry's move to
viblyy.com, and "how fast it fades" because no setting changes the fade.

**The description names no services.** Submitting 1.0.4 on 2026-09-14 was refused for
exactly the two lines that listed them — "AI: Claude, Claude Code, …" and "Music: Spotify,
YouTube Music, …" — which the store's keyword-spam policy reads as a list of brands. The
list lives on viblyy.com and on the settings page instead, and
`tools/verify-listing-claims.mjs` fails if the description starts listing names again.

> If you use AI in your browser with music on, you know the routine: send a prompt, reach
> for the volume, read the answer, turn it back up. Dozens of times a day.
>
> Viblyy does it for you. Quiet while you read, music back the moment you send. You don't
> touch anything.
>
> HEAR WHEN THE ANSWER IS READY
>
> On speakers, the drop doubles as a notification. Start a long prompt, go make coffee,
> and you'll hear when it's done — no need to watch the screen.
>
> WHERE IT WORKS
>
> The most popular AI assistants and music streaming services, with both playing in
> Chrome tabs. The full list is on viblyy.com and on the extension's settings page.
>
> It is made for music, but a video playing on a supported site is turned down the
> same way.
>
> Nothing to set up. Install it and it works.
>
> MAKE IT YOURS
>
> - When: as soon as the answer starts arriving, or when it's done (the default).
> - How: turn the music down, or pause it.
> - How far: choose how low the music goes.
> - If you paused the music yourself, Viblyy leaves it paused.
>
> PRIVATE BY DESIGN
>
> No account. No analytics. No ads. Viblyy looks at the AI page only to tell when an
> answer starts and ends, and keeps none of what you read or type. It reaches fourteen
> named origins — the supported services, nothing wider. The privacy policy lists every
> signal it uses.
>
> GOOD TO KNOW
>
> Viblyy controls music playing in browser tabs. It can't reach desktop apps, such as a
> desktop music player or a desktop AI assistant. That's a limit of Chrome, not a setting.

The "What it does not do" paragraph used to say "none of it is ever collected" and "never
the text itself". Both went before submission: the data declaration ticks four categories,
Google counts on-device handling as collection, and `composerText` does read the message
box. A reviewer reads the description beside the ticks, so it may not claim less than they
do.

---

## Privacy tab

### Single purpose

> Viblyy lowers the volume of music playing in the browser while an AI assistant's answer
> is on screen, and restores it when the user sends the next message.

### Permission justifications

Paste one per field. Each is what the code actually does.

**`storage`**
> Stores the user's own settings, a small local log of what the extension did, and a
> cached copy of the site-definition file. Turn state is also kept here because a
> Manifest V3 service worker sleeps and would otherwise forget an in-progress duck.

**`scripting`**
> Places two small scripts into tabs the user has allowed: one that reads and sets the
> volume of audio and video elements in a music tab, and one that watches an AI page for
> the signal that an answer has finished. Also used to re-inject them after an extension
> update, which otherwise leaves already-open tabs unresponsive.

**`alarms`**
> Schedules the twice-daily check for an updated site-definition file. A Manifest V3
> service worker is stopped after about thirty seconds, so `setTimeout` cannot survive
> long enough to do this.

**`webRequest`**
> Observation only, and the extension is the passive kind: four listeners are registered,
> none with a blocking option, and `webRequestBlocking` is not requested. No request is
> ever cancelled, redirected or modified, and no request or response body or header is
> read — only that a request to a known AI endpoint started and finished.
>
> It is needed because it is the earliest reliable signal that an answer is over. The
> visible page lags the network by between 0.5 and 8.9 seconds depending on the service,
> and a volume control that acts seconds late is one the user turns off.
>
> The observed surface is narrow twice over: Chrome filters to `xmlhttprequest` and
> `other` request types on the granted hosts only, and the extension then matches against
> a handful of specific completion endpoints and ignores everything else.

**`favicon`**
> Reads a music tab's site icon from Chrome's own favicon cache, so Viblyy Desktop can show
> it beside the name of what was turned down ("YouTube"). Nothing is fetched from the site.
> Used only when the extension is linked with the app; without the link it is never read.

**`nativeMessaging` (optional, requested only from the switch in Settings)**
> Lets the extension talk to Viblyy Desktop, the companion Windows app on the same
> computer, and to nothing else. The extension tells the app when it turned the music in
> the browser down or back up, so the app can do the same for music playing in other
> programs such as the Spotify app: only fixed words are sent — duck, restore, release —
> with the name of the AI site, and, when a tab the extension may turn down starts or stops
> playing, the names of the sites playing ("YouTube") with the first one's icon. For a site
> the user allowed that is not in the list, the name is the one the site gives itself in its
> page's metadata (`og:site_name`, "SVT Play"), or else its domain. No address and no title
> is read or sent, and nothing of what plays there. The app tells
> the extension what it is doing (Claude Code or the Claude desktop app; working, waiting
> or finished) and its three music settings, so the popup can show that the music is set
> up in the app; no folder names, conversation ids or text. The popup's "Open Viblyy
> Desktop" button asks the app to open its window. It is not requested at install and is
> off until the user turns it on.

**Host permissions (the listed AI and music services)**
> Fourteen named origins, no wildcards over the web. The five AI hosts are needed to see
> when an answer starts and finishes. The music hosts are needed to find which tab is
> playing and to change its volume. `<all_urls>` is deliberately not requested — the
> extension has rights to named domains and asks to see no more than those at install.

**`activeTab`**
> When the user clicks the Viblyy button, lets the popup read which site the current tab is
> on, so that a tab playing music on a site outside the list can be offered by name
> ("Allow on svtplay.se"). Only the tab the button was clicked on, only its site's name, and
> nothing is stored or sent.

**Optional host permissions (`*://*/*`, requested one site at a time, since 1.1.0)**
> Nothing is granted at install. When music plays on a site outside the list, the popup
> offers that one site, and only a click on "Allow on <site>" asks Chrome for it: Chrome
> then shows its own prompt for exactly that site (for example `*://*.svtplay.se/*`, the
> site the button names, with and without www).
> The extension never requests the whole pattern and never asks without that click; the
> pattern is declared wide only because the sites people play music on cannot be listed in
> advance. Once allowed, the site is treated like the listed music services — the
> extension finds the playing tab and changes its volume — and the settings page lists it
> under "Added by you" with a button that removes it. Sites for calls (Meet, Teams, Zoom,
> Discord and others) are never offered.

### Remote code

> **No remote code.** The extension fetches one JSON file every twelve hours containing
> site match patterns and CSS selectors. It is parsed as data with `JSON.parse` and is
> never evaluated, injected, or executed in any form. It is validated against a fixed
> shape before use, and a rule in the code prevents it from ever naming a site the user
> has not already granted, so the file cannot widen what the extension can reach.

### Data use

What the extension holds, all of it on the user's own machine:

| Data | Where | Leaves the machine? |
|---|---|---|
| Settings | `chrome.storage.local` | No |
| Cached site definitions | `chrome.storage.local` | No |
| Duck counters and per-service last-seen timestamps | `chrome.storage.local` | No |
| Event log — max 20 entries, bare hostnames and fixed phrases, truncated to 60 characters | `chrome.storage.local` | No |
| Live turn state (tab ids, request ids) | `chrome.storage.session`, cleared on restart | No |

**Outbound network traffic:** exactly one request — a parameterless GET for
`https://viblyy.com/providers.json`. No query string, no body, no identifier, nothing about
the user. It moved there from GitHub Pages on 2026-09-14; the address is now Viblyy's own,
which the privacy policy states rather than glosses over, because "no server belonging to
the developer" was a sentence in it and stopped being true.

**The support report** is the only path by which anything can leave, and it is entirely
manual: the user presses a button, a plain-text report is written to their clipboard, and
they choose whether to paste it into an email. Nothing is uploaded. The payload is
assembled in the service worker specifically so tab titles and URLs are stripped before
the settings page can see them.

**The data declaration: four categories ticked.** Submitted with 1.0.2 on 2026-09-11. The
form asks what data is collected "now or in the future", and Google's FAQ counts data
handled only on the device as collected — so each box was read against its own definition
in the dashboard, and ticked where anything in the code meets it:

| Category | Dashboard's example | What in Viblyy meets it |
|---|---|---|
| **Personal communications** | "emails, texts, or chat messages" | on Enter, `composerText` in `ai-sensor.js` reads the message box to check whether it is empty, and keeps nothing |
| **Web history** | "page title and time of visit" | the popup lists AI tabs by title (`listAiTabs` in `ai-detector.js`); the event log keeps domain and time, and each AI service's last-seen time |
| **User activity** | "network monitoring … keystroke logging" | `webRequest` on the AI endpoints; the Enter listener in the message box |
| **Website content** | "text, images, sounds, videos or hyperlinks" | the length of the answer and working-status areas; the label of a clicked button |

Left unticked: personally identifiable information, health, financial and payment,
authentication, and location — nothing in the code reads any of them, and no IP address
reaches anyone because no request carries user data.

Ticking too many costs nothing and ticking too few is a policy violation, which settled the
one borderline box, personal communications. The ticks are shown publicly on the listing,
and the privacy policy describes each of them, so a reader holding the two side by side
finds the same list. **A new signal in the sensor means re-reading this table**, not only
the policy.

### Certifications — all three hold

The dashboard asks for three: no selling or transfer to third parties, no use unrelated to
the single purpose, no use for creditworthiness or lending. All three were certified,
because no data reaches any server. The privacy policy states this and links from the
settings page.

**Privacy policy URL:** `https://viblyy.com/privacy` — `tools/check-published-privacy.mjs`
holds what that address serves against `docs/privacy.html`. **It is a dashboard field, so it
does not move with a release**: changing the link in `options.html` without changing this
leaves a reviewer opening the old one, and the old one is on a domain that will eventually
stop being renewed.

---

## Distribution tab

**Free**, permanently. The paid product is the Windows desktop app, distributed separately
and not through the Web Store — Chrome Web Store Payments shut down in 2021, so any future
charging happens outside the store entirely.

**Trader status: Non-Trader.** Decided 2026-09-07. Google defines a Trader as acting for
purposes relating to a trade, business or profession. The extension is free and there is
nothing to sell alongside it: the paid desktop app is not built, so the connection that
would make this a trade does not exist today. The declaration matters concretely — a
**Trader listing publishes legal name, address, email and phone number**, and Non-Trader
publishes none of them.

**It is a declaration about the present, and it has to be revisited when the desktop app
ships.** At that point the extension becomes the route to a paid product, which is
exactly the connection Google's definition is written to catch. The declaration is
self-certified, it can be changed in the dashboard, and being wrong about it is a policy
violation rather than a form error — so the trigger to re-read the trader-verification FAQ
is the first day the desktop app is sold, not a review of this document.

**Support email: register on the personal Google account, change the published address
before marketing.** Decided 2026-09-07, and the two halves are separate fields with
different rules, which is the whole reason this plan works.

The **developer account** is bound to the Google account that registers it and cannot be
swapped afterwards — moving a published extension to another account is a transfer, not
an edit. That is the sticky half, and it is deliberately being accepted: the account
address is not what users see.

The **published address** is what users see, and it can be changed whenever — but not
where an earlier version of this section implied. There is no support-email field on the
item. Store listing has no such box, which is why looking for one there wastes an
afternoon. What a listing shows is the account's **Contact email**, on the dashboard's
Account page, and it is account-wide: every item published from this account shows the
same address. It has to be verified before it takes effect, and for `support@viblyy.com`
that means the Email Routing rule has to be live first — the verification link arrives
through it.

What *is* a field on the item is the **Support URL**, under Store listing → Additional
fields. `https://viblyy.com/support` answers "where do I get help" better than an address
alone, and carries the address anyway. Official URL and Homepage URL sit beside it and
both take `https://viblyy.com`.

The four places the address is written into the product itself move on their own
schedule: `extension/src/ui/options.html` and `options.js` (the Contact button and the
support report's `mailto:`), `docs/privacy.html` twice, and `LICENSE`. Those four ship in
a version, so changing them is a release rather than a dashboard edit — worth doing in
the same pass as the account field so the two never disagree. The website carries it
too — the mail links in `site/support.html` and `site/windows.html`, and the policy copy
in `site/privacy.html` — but ships in no version, so it changes whenever the account
field does. The policy copy has to follow `docs/privacy.html` rather than the dashboard;
`tools/verify-site-privacy.mjs` fails the gate until it does.

That pass was made 2026-09-17. `support@viblyy.com` is the published address in all
seven places. It is a Cloudflare Email Routing address on the zone: a routing rule for
`support@viblyy.com` forwards to the personal Google account, which stays the developer
account. Receiving is the whole of what Cloudflare does here — replies are sent from
Gmail under *Send mail as*, relayed through `smtp.gmail.com`.

That relay is why **`_dmarc.viblyy.com` must stay unpublished, or stay at `p=none`.**
The SPF record on the zone is Cloudflare's own, `v=spf1 include:_spf.mx.cloudflare.net
~all`, and it does not cover Gmail's outbound servers. Under `p=quarantine` or
`p=reject` the support replies would be the mail that gets caught. A DMARC policy is
worth having eventually; the prerequisite is a sending path that aligns, not a record
added on its own.

The Chrome Web Store listing's support-email field is the one place outside this
repository, and has to be changed in the dashboard by hand.

---

## Access tab — test instructions

Username and password are left **empty**: they are for an extension with its own sign-in,
and Viblyy has none. Never put a personal Claude or ChatGPT login there. The instructions
field, 402 of 500 characters:

> No account or setup is needed for Viblyy itself.
> 1. Open www.youtube.com in a tab and play any video with sound.
> 2. In another tab, open chatgpt.com or claude.ai and send a question.
> 3. When the answer has finished, the video's volume fades down. Send another message and it comes back up.
> The toolbar popup shows what Viblyy is doing at each moment. Settings are under right-click on the icon → Options.

YouTube is the music service because it needs no account. Whether ChatGPT signed out
triggers the sensor has not been measured; if it does, "(works without an account)" after
chatgpt.com fits in the remaining characters.

---

## Assets

| Asset | Requirement | Status |
|---|---|---|
| Screenshots | 1280×800 (or 640×400), minimum 1, maximum 5 | **Done** — five at 1280×800 in `store/screenshots/`, numbered in upload order. 01, 04 and 05 retaken 2026-10-10 and **not uploaded yet** |
| Small promotional tile | 440×280, no alpha channel | **Done** — `store/promo-tile-440x280.png` |
| Store listing icon | 128×128, artwork 96×96 with 16px transparent padding | **Done** — `store/listing-icon-128.png` |
| Marquee tile | 1400×560, no alpha channel | **Done** — `store/marquee-tile-1400x560.png` |

`tools/build-icons.mjs` rasterises everything but the screenshots from
`tools/vibly.svg` — one vector, four crops, and no artwork that exists only as a PNG
somebody has to remember to redraw.

**The screenshots that show the product are taken, not drawn**, since 2026-10-10:
`node tools/store-screenshots.mjs` writes 01 and 04 (the popup, music up and music down)
and 05 (Settings, on Music). Each is the listing's headline over the extension's real page
— its own markup, `theme.css` and script, run with a stubbed `chrome` that answers as the
worker does — pictured at 1280×800 by a headless Edge or Chrome. Until then all five were
drawn once, by hand, and the three with an interface in them had stayed behind two
redesigns: chips naming Spotify and Claude, which the card dropped on 2026-09-16, and a row
called "Quiet the music". They are not captures of Chrome with the extension loaded, and
the tool's header says what that means. 02 and 03 are illustrations with no interface, and
are the files of 2026-09-05.

One headline to look at again before uploading: 01 says "Knows what you're listening to",
over a card that now says "Music" and names no service.

The vector sits beside the tool rather than in `extension/icons/`, for the same reason the
tiles sit in `store/`: the packager copies that directory whole, so a file nothing in the
manifest names ships to every installation as dead weight. It did until 2026-09-09.
`verify-icons.mjs` now enforces the rule generally — only manifest-named files may live
there — so this cannot come back quietly.

The four toolbar icons stay full-bleed, which is right for a slot Chrome has already
sized. The listing icon is the same vector inset to 96 px, because the listing grid draws
its own frame and a full-bleed square collides with it.

The two promotional tiles are the icon unfolded: the plate becomes the whole field and
the volume curve is drawn across it. Neither carries a wordmark — the store sets the name
beside the tile in every placement that uses it, and a second lettering of "Viblyy" would
be one more copy of the brand to keep in step with the rest.

They are deliberately not the same picture at two scales, because they cannot be. The
small tile is 1.57:1 and the marquee is 2.5:1, while the curve's own painted extent is
about 2.15:1 — matching one proportion breaks the other. So the mark takes 60% of the
small tile's width and 45% of the marquee's, and the marquee carries more empty field
around it. That is the right way round: the marquee is the one Google crops and overlays
text on, so the margin is doing work rather than going to waste.

Both tiles are written without an alpha channel, as PNG colour type 2 rather than 6. The
store refuses a promotional tile that carries transparency, and it refuses it days into a
review rather than at upload.

All three store assets live in `store/` and not in `extension/icons/` for a reason worth
keeping: `build-store-package.mjs` copies that directory whole, so a marketing asset
nothing in the manifest names would ride into every installation as dead weight.
`verify-icons.mjs` holds every file against the vector byte for byte, measures the
listing icon's 16 px border, reads each tile's colour type out of its PNG header, bounds
how much of each field the curve may take, and fails if any of them ever turns up inside
`extension/icons/`.

---

## Before you submit

1. `node tools/check-published-privacy.mjs` — the published policy must match
   `docs/privacy.html`. It reaches the network and is not part of the offline gate.
2. `node tools/check-published-registry.mjs` — the published registry must agree with the
   bundled one, or be a valid version ahead of it. Also reaches the network, and runs in
   CI after the artifact upload rather than in the offline gate. Exit 2 means the file
   could not be reached, which is unknown rather than wrong.
3. `node tools/verify-store-package.mjs` — no `key`, no wildcard permissions, manifest at
   the archive root.
4. Download the `vibly-extension` artifact, load `vibly-store-<version>.zip` unpacked on a
   **clean Chrome profile**, and confirm the install prompt lists only the named sites.
5. One duck-and-restore per AI surface against one music service.
6. Follow the privacy link from the settings page and confirm it resolves to the Viblyy copy.
7. When the version is through review and in the store, add it to
   [`site/changelog.html`](../site/changelog.html), under "Viblyy for Chrome".

Expect review to take days to weeks. It is explicitly slower for a new developer with a
new extension, which is what this is.
