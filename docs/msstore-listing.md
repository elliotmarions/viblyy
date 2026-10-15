# The Microsoft Store listing

What goes into Partner Center for Viblyy Desktop (Store ID 9MZ572TK9D35), written down so
it is reviewed like code — the same reason as [the Chrome listing](store-listing.md). Every
claim is one the app keeps today; the privacy policy (`site/privacy.html`, "Windows app") is
the source for what it looks at, and the two must not disagree.

Written 2026-09-22 for 1.0.1.0, the first version submitted. The ChatGPT app and Codex were
added on 2026-09-28 for the next version. Revised 2026-10-15 for 1.0.4.0: the wide window,
the account, and new screenshots.

## The upload of 1.0.4.0 (prepared 2026-10-15)

1.0.3 is in the Store, so this is 1.0.4.0. Everything for it, and what is left:

- **The package:** `Viblyy_1.0.4.0_x64.msix` from the `viblyy-msix` artifact of the
  desktop workflow's manual run 38724502904 (branch `desktop-1.0.4`, `8d8dd03`), in
  `msix-store/` — not `msix-dev/`, which is the side-loaded package. Identity
  `Viblyy.Viblyy`. Artifacts expire: if it is gone, run the desktop workflow by hand on
  `main` (Actions → desktop → Run workflow) and take the same file.
- **The screenshots:** `store/msstore-screenshots/`, with the captions below.
- **In Partner Center, by hand:** the privacy declaration from "no personal information" to
  "collects the email address"; the Notes for certification below; the four screenshots
  and their captions; "What's new" below. The "What's new" says Viblyy now asks for an
  account: take that sentence out if the 1.0.3 in the Store already did.
- **The Chrome extension, uploaded at the same time:** 1.1.2, staged by
  `node tools/build-store-package.mjs dist/store-1.1.2` and zipped from inside that folder
  (manifest at the root). Nothing in its listing changes.

## Store listing — English (United States)

**Product name:** Viblyy

### Description

Plain text; the capitals are the headings.

```
Viblyy turns your music down when Claude has answered, so you can read, and brings it back up the moment you send your next message. You never touch the volume.

It works with Claude Code, wherever it runs, with the Claude desktop app, and with the ChatGPT app for Windows and Codex. Whatever you are listening to on your PC is turned down to 15 % of its own volume while the answer is on screen. It is made for music, but a film or series works the same way, in the Netflix app or any other player.

HEAR WHEN THE ANSWER IS READY
On speakers, the drop doubles as a notification. Start a long task, step away, and you will hear when the answer is done or waiting for your approval.

SEE WHAT IT IS DOING
Click the icon by the clock to see the state of the music, the sessions Viblyy follows, and a button that brings the music back up. The window shows the music's level over the last fifteen minutes, one dip per answer, and how much quiet reading today added up to.

YOU ARE IN CONTROL
- Bring the music back up whenever you want.
- Pause Viblyy for an hour, until tomorrow, or until you resume.
- Let every session move the music, or only the one you pick.
- Start with Windows, and forget it is there.

SETTING UP
The Claude desktop app, the ChatGPT app and Codex are followed on their own. For Claude Code, one click in the setup connects it.

PRIVATE BY DESIGN
Free, with a free account: your email address and nothing else. No analytics, no ads, and nothing about your music or your conversations is ever sent. Viblyy looks only at whether an answer has started and finished, never at what you or the AI wrote. The privacy policy lists everything it looks at.

GOOD TO KNOW
Viblyy follows Claude Code, the Claude desktop app, the ChatGPT app for Windows and Codex. The ChatGPT app's Work mode is followed in any language; its Chat mode, like the Claude desktop app, needs the app in English (the ChatGPT app also in Swedish). For AI assistants and music in your browser, there is the Viblyy extension for Chrome.
```

### What's new in this version

The same text goes into [`site/changelog.html`](../site/changelog.html), under "Viblyy for
Windows", the day the version is published.

For 1.0.1.0, left empty: it was the first version. For 1.0.4.0:

```
A new, wider window: the track that is playing with its cover, the music's level over the last fifteen minutes, the sessions Viblyy follows and today's answers, side by side. Viblyy asks you to sign in with a free account: Google, Microsoft or your email address. The setup connects Claude Code with one click. The music can stay up while a background task in Claude Code runs. Ctrl+Alt+Shift+M, which brings the music back up from anywhere, is shown in the window. Music in Chrome is named by its site, and the window says when the Chrome extension is switched off. Fixed: the panel by the clock showed an error the second time it was opened.
```

### Product features

One per field, each under 200 characters.

```
Turns your music down when Claude has answered, and back up the moment you send
Works with Claude Code, the Claude desktop app, the ChatGPT app for Windows and Codex
Turns whatever is playing down to 15 % of its own volume while you read
Made for music, and works for films and series too, in the Netflix app or any other player
Hear when a long task is done, or when the AI is waiting for your approval
Bring the music back up any time, from the window, the icon or its menu
Pause Viblyy for an hour, until tomorrow, or until you resume
Follow every session, or only the one you pick
See the music's level over the last fifteen minutes, one dip per answer
Light and dark, dark to begin with
Your account is your email address: nothing about your music or your conversations is sent
```

### Screenshots

`store/msstore-screenshots/`, uploaded in this order, each with its caption (under 200 characters):

| File | Caption |
|---|---|
| `1-now.png` | Music drops when Claude answers, and comes back the moment you send. |
| `2-flyout.png` | One click from the clock: see why the music is down, and bring it back up yourself. |
| `3-welcome.png` | Ready in a minute: Claude Code, the Claude app or Chrome. Viblyy sets up only the ones you use. |
| `4-settings.png` | Set it once: how far down, when, and for which sessions. Your account is just your email address. |

Retaken 2026-10-15 for 1.0.4, in the wide window with the account (docs/desktop.md, "The
Microsoft Store screenshots").

### Notes for certification

Required since the app asks for an account (docs/accounts.md, step 9):

```
Viblyy requires a free account. Sign in with any Microsoft or Google account from the window that opens; no payment is involved.
```

### Short description

```
Turns your music down when Claude or ChatGPT has answered, and back up the moment you send.
```

### Search terms

Seven at most, each under 30 characters.

```
Claude
Claude Code
ChatGPT
Codex
music volume
auto duck
AI assistant
```

### Additional information

| Field | Value |
|---|---|
| Copyright and trademark info | © 2026 Viblyy. Claude is a trademark of Anthropic. ChatGPT and Codex are trademarks of OpenAI. Viblyy is not affiliated with or endorsed by Anthropic or OpenAI. |
| Developed by | Viblyy |
| Website | https://viblyy.com/windows |
| Support contact info | support@viblyy.com |
| Privacy policy URL (Properties) | https://viblyy.com/privacy |

The trademark line is there because the listing names Claude and ChatGPT: saying what the
app works with is fair use, implying it comes from Anthropic or OpenAI would not be.

The screenshots still show Claude only; one with the ChatGPT app is for a later upload.
