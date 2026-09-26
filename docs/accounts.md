# Viblyy — accounts

Decided 2026-09-27. Viblyy Desktop requires an account; the Chrome extension never does.
Everything here is about the Windows app unless it says otherwise.

## What and why

Until now the promise was "no account, no server". It still holds for the extension, which
stays free and needs nothing. Viblyy Desktop is the product that will be sold, and selling
it needs to know whose it is. So:

| | Chrome extension | Viblyy Desktop |
|---|---|---|
| Account | never | required, from the first start |
| Price now | free | free, unlimited |
| Price later | free | a daily allowance of ducks free (about 25), unlimited on a subscription (about $7/month) |
| Invites | – | later: invite a friend, both get more ducks |

**What the account knows: who you are, never what Viblyy did.** The account is an email
address. Nothing about the music, the programs playing, Claude, or when Viblyy is used is
ever sent with it. The duck count that the free tier will limit is kept on the PC
(`DailyTotals`, which already counts answers per day for the Now page) and is never
reported. That is a deliberate trade: a count on the PC can be tampered with, and a count on
the server would break the promise above. The privacy policy says the same in "Your account".

The shape is Wispr Flow's (checked 2026-09-26): sign in through the browser with Google,
Microsoft, SSO or email; the browser hands the session back to the app with an "Open Wispr
Flow" button; one account on every device. Unlike Wispr Flow, Viblyy costs nothing per use
— it runs entirely on the PC — so it never has to be online to work, only to sign in.

## Phases

1. **Now: an account, free.** Sign-in in the app, the gate, sign-out and delete. This
   document. No payments, no limits.
2. **Later: the free allowance and the subscription.** The Worker issues a signed licence
   (plan, daily allowance, expiry) that the app checks offline with a public key; the limit
   is a check against `DailyTotals`. A merchant of record (Paddle or Lemon Squeezy) handles
   checkout and EU VAT; its webhook updates the plan.
3. **Later: invites.** An invite code per account, stored in Supabase's database; a sign-up
   with a code adds ducks to both accounts, carried in the licence.

Phase 1 deliberately has no licence: while everything is free and unlimited, "signed in"
is all there is to know, and a signing key to look after would be cost without use.

## How signing in works

```
Viblyy Desktop                     viblyy.com/signin                 Supabase
─────────────                      ─────────────────                 ────────
Sign in via browser
  verifier = 32 random bytes  ──►  ?challenge=SHA256(verifier)
  (kept in signin.dat, DPAPI)      Google / Microsoft / email  ───►  /authorize or /otp
                                                                      with the challenge
                                   ?code=…  ◄─────────────────────── redirect_to=/signin
                                   "Open Viblyy Desktop"
viblyy://signin?code=…  ◄───────── (tried once by itself)
  second start: code → signin-code.txt, signal the running app
  running app: POST /auth/v1/token?grant_type=pkce {code, verifier} ───────►
  session (access + refresh token) ◄────────────────────────────────────────
  kept in account.dat, DPAPI
```

- **PKCE (RFC 7636)** is what makes the code safe in a URL, a log or the clipboard: it is
  worth nothing without the verifier, which never leaves the app.
- **The page holds no session.** It passes the app's challenge on to Supabase and shows the
  code that comes back. It carries the project URL and the anon key, which are public.
- **The way back** is `viblyy://`, declared in `desktop/Package/AppxManifest.xml` and, for
  a build run from its folder, written to HKCU at each start (`Protocol.cs`). A second start
  opened by the link leaves the code in `signin-code.txt` and signals the running app
  (`OpenRequest.Page.SignIn`), so the exchange and any error happen in the window the
  person is looking at.
- **When the link cannot open the app** — a browser that blocks it, the email opened on a
  phone — the page has "Copy code", and the app "Paste code", which reads the clipboard.
- **Staying signed in.** The app refreshes the session at start and every 12 hours
  (`Account.CheckEvery`). Supabase rotates the refresh token each time, so the new one is on
  disk before anything else happens (`AccountStore`, written beside and moved over).
- **Offline.** A network that is down never signs anyone out; only Supabase saying no does.
  After 30 days without reaching it (`Account.OfflineAllowance`) the app asks to check, and
  the music stays where it is until it can.
- **The gate.** Signed out, every signal still arrives and is logged, but none moves the
  music (`AppHost`, `mayDuck`). The music is brought back up the moment the gate closes, so
  signing out with the music down never leaves it down.
- **Sign out** ends the session on the server as well, when it can be reached.
  **Delete account** goes to the Worker (`POST /api/account/delete`), which asks Supabase
  whose the token is and deletes that user with the service-role key — never an id the
  caller names (`tools/verify-account-delete.mjs`).

Until the project exists, `AccountConfig.IsConfigured` is false and the app runs as before:
no card, no gate, no account section in Settings. `VIBLYY_ACCOUNT=off` does the same on a
configured build, for screenshots.

## Where the pieces are

| Piece | File |
|---|---|
| Project URL and anon key, the switch | `desktop/Viblyy/AccountConfig.cs` |
| PKCE and the code in a link | `desktop/Viblyy/SignInLink.cs` |
| The session on disk, DPAPI | `desktop/Viblyy/AccountStore.cs` |
| The four calls | `desktop/Viblyy/AccountClient.cs` |
| Sign in, check, sign out, delete, the status | `desktop/Viblyy/Account.cs` |
| `viblyy://` | `desktop/Viblyy/Protocol.cs`, `desktop/Package/AppxManifest.xml` |
| The card, the Settings rows | `desktop/Viblyy/Ui/AccountCard.cs`, `Ui/StatusWindow.cs` |
| The words | `desktop/Viblyy/WindowText.cs` |
| Tests | `desktop/Viblyy.Tests/AccountTests.cs` |
| The sign-in page | `site/signin.html` |
| Deleting an account | `worker/index.js`, `tools/verify-account-delete.mjs` |

## Setting it up

Done once, by hand, in four dashboards. Nothing in the repository has to change except the
two values in step 2.

### 1. The Supabase project

1. [supabase.com](https://supabase.com) → **New project**. Name `viblyy`, region **in the
   EU** (Stockholm or Frankfurt), a generated database password kept in a password manager.
2. The free plan pauses a project after a week with no requests. The app's twice-daily
   check keeps a used project awake; before launch, expect it to pause and to be woken from
   the dashboard. Move to the Pro plan when it is sold.

### 2. The keys

**Project Settings → API Keys → Legacy API keys.** Use the legacy `anon` and `service_role`
keys: the Worker's admin call is written for the service-role JWT.

| Value | Goes into | Secret? |
|---|---|---|
| Project URL, `https://<ref>.supabase.co` | `AccountConfig.SupabaseUrl`, `SUPABASE_URL` in `site/signin.html`, `vars.SUPABASE_URL` in `wrangler.jsonc` | no |
| `anon` key | `AccountConfig.AnonKey`, `SUPABASE_ANON_KEY` in `site/signin.html` | no |
| `service_role` key | the Worker's secret `SUPABASE_SERVICE_ROLE_KEY` only | **yes** |

The secret goes in through Cloudflare, never into a file: **Workers & Pages → vibly →
Settings → Variables and Secrets → Add → Secret**, name `SUPABASE_SERVICE_ROLE_KEY`; or
`npx wrangler secret put SUPABASE_SERVICE_ROLE_KEY`.

### 3. Where Supabase may send the browser

**Authentication → URL Configuration.** Site URL `https://viblyy.com`. Redirect URLs: add
`https://viblyy.com/signin`. Nothing else: a redirect list is a list of places a sign-in
can be sent, and this is the only one.

### 4. Email

**Authentication → Sign In / Providers → Email**: on, "Confirm email" on.

Supabase's built-in mail is for trying things out: it sends only a few messages an hour and,
on new projects, only to the project team's own addresses. Real people need custom SMTP —
**Authentication → Emails → SMTP Settings**. [Resend](https://resend.com) is a good fit:
free up to 3,000 messages a month, and its DNS records go into Cloudflare, where
`viblyy.com` already is. Sender `Viblyy <signin@viblyy.com>`.

Edit the **Magic Link** template so it reads like Viblyy: subject "Your Viblyy sign-in
link", one sentence, the button, and "If you didn't ask for this, ignore this email."

### 5. Google

1. [console.cloud.google.com](https://console.cloud.google.com) → a new project `Viblyy`.
2. **Google Auth Platform → Branding**: app name Viblyy, support email, the logo,
   `viblyy.com` as the authorised domain, `https://viblyy.com/privacy` as the privacy policy.
   Audience **External**, then **Publish app** (in Testing only listed testers can sign in).
3. **Clients → Create client → Web application.** Authorised redirect URI:
   `https://<ref>.supabase.co/auth/v1/callback`.
4. Client ID and secret into Supabase: **Authentication → Sign In / Providers → Google**.

Only the basic scopes are asked for (email, profile), so Google's verification is a
branding check, not a security review.

### 6. Microsoft

1. [portal.azure.com](https://portal.azure.com) → **Microsoft Entra ID → App registrations
   → New registration**. Name Viblyy; supported account types **Accounts in any
   organizational directory and personal Microsoft accounts**; redirect URI (Web)
   `https://<ref>.supabase.co/auth/v1/callback`.
2. **Certificates & secrets → New client secret.** It expires — at most 24 months — and
   sign-in with Microsoft stops the day it does. Put the date in a calendar.
3. Application (client) ID and the secret's value into Supabase: **Authentication → Sign In
   / Providers → Azure**. Leave the tenant URL empty (any account).
4. **Branding & properties**: the logo, `https://viblyy.com` as the home page, the privacy
   policy's address. Without a verified publisher Microsoft shows "unverified" on its consent
   screen; verifying needs a Microsoft Partner Network id and can come later.

### 7. Try it

1. Merge. Cloudflare deploys the page and the Worker; the desktop workflow builds the app.
2. Start the app: the sign-in card instead of the Now page. Sign in with each of the three
   ways, and once more with "Paste code".
3. Settings → Account shows the address. Sign out: the card comes back, the music does not
   move. Sign in, then Delete account: the user is gone from **Authentication → Users**.

### 8. The stores

- **Microsoft Store.** Before the first upload that requires sign-in: the new privacy text
  (`docs/privacy.html`, "Your account", already written), the listing text
  (`docs/msstore-listing.md`, already changed), a retaken `4-settings.png`, and a
  **Notes for certification** line: "Viblyy requires a free account. Sign in with any
  Microsoft or Google account from the window that opens; no payment is involved." The
  Partner Center privacy declaration changes from "no personal information" to "collects
  the email address".
- **Chrome Web Store.** Nothing: the extension has no account and sends nothing new.
