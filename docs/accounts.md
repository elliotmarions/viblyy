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
3. **Later: invites.** An invite code per account, kept by the Worker (Cloudflare D1, beside
   the site); a sign-up with a code adds ducks to both accounts, carried in the licence.

Phase 1 deliberately has no licence: while everything is free and unlimited, "signed in"
is all there is to know, and a signing key to look after would be cost without use.

## How signing in works

The sign-in is WorkOS AuthKit's (chosen 2026-09-27: free up to a million monthly users, and
its own page for Google, Microsoft, a code by email and a password). The app is a *public client*: it
carries the client id and never a secret — the same calls WorkOS's own browser client,
authkit-js, makes.

```
Viblyy Desktop                     AuthKit (api.workos.com)          viblyy.com/signin
─────────────                      ────────────────────────          ─────────────────
Sign in via browser
  verifier = 32 random bytes  ──►  /user_management/authorize
  (kept in signin.dat, DPAPI)        ?code_challenge=SHA256(verifier)
                                     &provider=authkit
                                     &state=SHA256("viblyy state " + verifier)
                                   Google / Microsoft / email code
                                   redirect_uri ─────────────────►  ?code=…&state=…
                                                                     "Open Viblyy Desktop"
viblyy://signin?code=…&state=…  ◄─────────────────────────────────── (tried once by itself)
  second start: the state is this sign-in's? code → signin-code.txt, signal the running app
  running app: POST /user_management/authenticate
               {client_id, grant_type: authorization_code, code, code_verifier} ──►
  user, access token (a JWT), refresh token ◄──
  kept in account.dat, DPAPI
```

- **PKCE (RFC 7636)** is what makes the code safe in a URL, a log or the clipboard: it is
  worth nothing without the verifier, which never leaves the app.
- **AuthKit's page does the signing in.** viblyy.com/signin is only the way back: it shows
  the code AuthKit sent and opens the app. It holds no session and carries no key.
- **The way back** is `viblyy://`, declared in `desktop/Package/AppxManifest.xml` and, for
  a build run from its folder, written to HKCU at each start (`Protocol.cs`). A second start
  opened by the link leaves the code in `signin-code.txt` and signals the running app
  (`OpenRequest.Page.SignIn`), so the exchange and any error happen in the window the
  person is looking at.
- **The link has to be this sign-in's own** (2026-10-13, from the security review of
  2026-10-06). Any web page can open `viblyy://signin?code=…`. PKCE kept such a link from
  signing anyone in, but its code was still sent and refused, and the refusal ended the
  sign-in the person was in the middle of and brought the window up. The app now sends a
  `state` with the sign-in, a hash of the verifier under its own label, so nothing more is
  kept; AuthKit hands it back with the code, the page passes it on, and a link without it
  is left alone: no code sent, no window, the sign-in under way untouched
  (`SignInLink.CodeFromLink`). **Not tried against WorkOS when this was written**: that
  AuthKit returns `state` unchanged is from its documentation, and the first build with it
  is the proof. If it does not, the link stops working and "Paste code" still does.
- **When the link cannot open the app** — a browser that blocks it, the sign-in finished on
  a phone — the page has "Copy code", and the app "Paste code", which reads the clipboard.
  A pasted code needs no state: pasting is the person's own doing, in the app.
- **Staying signed in.** The app refreshes the session at start and every 12 hours
  (`Account.CheckEvery`) with `grant_type: refresh_token` and the client id. AuthKit rotates
  the refresh token each time, so the new one is on disk before anything else happens
  (`AccountStore`, written beside and moved over). The access token lives minutes; its
  expiry is read from its own `exp`.
- **Offline.** A network that is down never signs anyone out; only AuthKit saying no does
  (a 4xx other than 408 and 429, the split authkit-js makes too). After 30 days without
  reaching it (`Account.OfflineAllowance`) the app asks to check, and the music stays where
  it is until it can.
- **The gate.** Signed out, every signal still arrives and is logged, but none moves the
  music (`AppHost`, `mayDuck`). The music is brought back up the moment the gate closes, so
  signing out with the music down never leaves it down.
- **Sign out** ends the session on AuthKit as well (`/user_management/sessions/logout` with
  the `sid` from the access token), when it can be reached. **Delete account** goes to the
  Worker (`POST /api/account/delete`), which checks the access token's signature against
  WorkOS's keys for this client and deletes the user it names with the API key — never an
  id the caller sends (`tools/verify-account-delete.mjs`). The token has to name WorkOS and
  this client as its issuer, and the keys are fetched once and kept for an hour, so a
  stream of made-up tokens is answered by the Worker and not passed on to WorkOS. One
  address is answered ten times a minute and then 429 (the `DELETE_LIMIT` binding in
  `wrangler.jsonc`, 2026-10-13; not yet seen to answer 429 on the live site). Tried in
  Staging on 2026-10-07 with a real token, without the app
  (`tools/probe-account-delete.mjs`): the route answered 200 and the user was gone.
- **No throwaway addresses** (2026-10-07). An account cannot be made on a ten-minute mail
  address: it belongs to nobody, and it is how one person would get a new free allowance
  every day in phase 2. AuthKit's page makes the account, so the check is WorkOS's to ask:
  before it does, it sends a *user registration action* to the Worker
  (`POST /api/account/registration`), which answers Deny for a domain in
  `worker/disposable-domains.js` and Allow for every other. Question and answer are signed
  with the actions secret. It is asked for every way to sign up alike. Tried in Staging on
  2026-10-07: an address at `mailinator.com` is refused on AuthKit's page with Viblyy's
  words, and a real one goes through.
  WorkOS refuses the sign-up when the Worker does not answer — the setting is per endpoint,
  and it stays that way: a way in that opens when the check is down is not a check. Radar's
  "Domain protections" does the same from WorkOS's side and is not used: WorkOS's price
  list bills Radar per check after the first thousand (read 2026-10-07).
- **A password is one of the ways in** (decided 2026-10-07). This document said to turn
  Password off, and for a day it said there was none. Neither was true of Staging: the
  sign-up page asks for one in its second step, after the address. It stays, with WorkOS's
  own rules for what a password has to be — by its documentation a minimum length, a
  strength check and a refusal of passwords found in breaches. They are set under
  Authentication → Password, and that is the place to ask for a capital letter or a symbol
  outright. Viblyy never sees the password; WorkOS keeps it.
- **No key where anyone can read it** (2026-10-08). The site, the extension and the app are
  all public by construction, so nothing in them is a secret: the client id is public, and a
  sign-in is protected by the PKCE verifier that never leaves the app. The two secrets — the
  API key and the actions secret — exist only in the Worker (`wrangler secret put`), never
  under `vars` and never in a file. `tools/verify-no-secrets.mjs` holds that on every build:
  no file git would commit is, or carries, a key; `vars` has public names only; and the
  Worker, run with canaries for secrets, puts neither in an answer and sends the API key to
  WorkOS alone. On that day the tree, every commit and the live site were checked, and
  nothing was found.

With a placeholder for the WorkOS client id, `AccountConfig.IsConfigured` is false and the
app runs as before: no card, no gate, no account section in Settings. That is how 1.0.1 and
1.0.2 shipped. The id is Production's since 2026-10-08, so every build from `main` asks for
an account. Nothing else turns the gate off. `VIBLYY_ACCOUNT=off` did until 2026-10-06, for screenshots, and was taken out in
the security review before the launch: it was in the build people install, so anyone could
set it. A screenshot of a configured build is taken signed in.

## Where the pieces are

| Piece | File |
|---|---|
| The client id, the switch | `desktop/Viblyy/AccountConfig.cs` |
| PKCE and the code in a link | `desktop/Viblyy/SignInLink.cs` |
| The session on disk, DPAPI | `desktop/Viblyy/AccountStore.cs` |
| The four calls | `desktop/Viblyy/AccountClient.cs` |
| Sign in, check, sign out, delete, the status | `desktop/Viblyy/Account.cs` |
| `viblyy://` | `desktop/Viblyy/Protocol.cs`, `desktop/Package/AppxManifest.xml` |
| The card, the Settings rows | `desktop/Viblyy/Ui/AccountCard.cs`, `Ui/StatusWindow.cs` |
| The words | `desktop/Viblyy/WindowText.cs` |
| Tests | `desktop/Viblyy.Tests/AccountTests.cs` |
| The way back from AuthKit | `site/signin.html` |
| Deleting an account | `worker/index.js`, `tools/verify-account-delete.mjs` |
| Trying that against the real WorkOS | `tools/probe-account-delete.mjs` |
| Refusing a throwaway address | `worker/index.js`, `worker/disposable-domains.js`, `tools/verify-account-registration.mjs` |
| Keeping that list current | `tools/update-disposable-domains.mjs` |
| No key in a file or an answer | `tools/verify-no-secrets.mjs`, `.gitignore` |

## Setting it up

Done once, by hand, in the WorkOS dashboard and Cloudflare; Google and Microsoft only for
Production. Nothing in the repository changes except the client id in two places (step 5).

### Where Production stands (2026-10-08)

**The Worker answers Production since 2026-10-08.** Its client id is the one in
`wrangler.jsonc`, and the two secrets in Cloudflare are Production's. Staging was whole and
tried before that (sign-in, the registration action, "Delete account" with a real token),
and nothing answers it now: to try something there, the id and both secrets go back
together.

Production was begun 2026-10-07. Its client id is `client_01M3ETRZS60VN8GG1BEEK8FWK1`.

| | Step | State |
|---|---|---|
| 1 | The environment, with a payment card (WorkOS asks for one; the plan is pay as you go) | done |
| – | Radar off, no custom domain, nothing on the bill | looked at, as it should be |
| 2 | Magic Auth and Password on, the password rules set | done — the rules chosen are not written down here yet |
| 2 | Single Sign-On | not used, and not to be: it is billed per connection |
| 3 | Redirects (`/signin`, sign-out, homepage) | done |
| 4 | Branding, the same as Staging | done — copied with **Edit branding → ⋯ → Copy from environment → Staging**, twelve fields, read back |
| 6 | Google OAuth with Viblyy's own client | done — enabled in WorkOS, the app published and its branding verified |
| 7 | Microsoft OAuth with Viblyy's own client | done — enabled in WorkOS; the publisher is unverified |
| 5b | The registration action, errors at Deny | done — on |
| – | The Worker moves over | done — tried, below |
| – | `AccountConfig.ClientId` in the app | done in the code — **no build with it has been run or uploaded** |

Tried against Production 2026-10-08, by hand and with `tools/probe-account-delete.mjs`:

| What | Outcome |
|---|---|
| A sign-up at `mailinator.com` | refused, and no user in **Users** |
| Sign-in with Google | through; the user appeared in **Users** |
| Sign-in with Microsoft, a personal account | through; the same address, so the same user |
| A real token's issuer | `https://api.workos.com/user_management/client_01M3ETRZS60VN8GG1BEEK8FWK1`, the one the Worker expects |
| "Delete account" with that token | 200, `{"deleted":true}`, and **Users** was empty afterwards |

The refusal and the sign-up that went through are together what say `WORKOS_ACTIONS_SECRET`
is right: the action denies on an error, so a wrong secret refuses everybody. The deletion is what
says `WORKOS_API_KEY` is right; nothing else uses it.

**Not tried in Production:** a code by email, a password, and a work or school account at
Microsoft (see step 7).

What was made, and where:

| | Where | What |
|---|---|---|
| Google | project `viblyy`, under `elliotmarions@gmail.com` | client "Viblyy sign-in (WorkOS Production)", `887424626311-mu3v0b8rptlqp3qpm664nnarlhgbqdrv.apps.googleusercontent.com` |
| Microsoft | directory `Viblyy.onmicrosoft.com`, signed in as `Elliot@Viblyy.onmicrosoft.com` | app "Viblyy", `6092105d-6e4e-42d9-88e4-55a0daefd0eb`, one secret made 2026-10-08 |

The directory came with an Azure account, and the account with a subscription, "Azure
subscription 1" (Azure plan, a card on it). There is nothing in it and nothing has been
charged. The app registration does not need it: the directory and the app stay if the
subscription is cancelled. Its cancellation was begun 2026-10-08, and the list still said
"Active" some minutes later — **look again**.

The order the Worker moves in, for the day it moves again. It answers one environment at a
time, and WorkOS refuses every sign-up while the action is on, at Deny, with no answer
behind it:

1. `WORKOS_API_KEY` and `WORKOS_ACTIONS_SECRET` in Cloudflare become the other
   environment's (as **Secret**, not Text: a Text variable is in plain sight and is removed
   by the next deploy).
2. `WORKOS_CLIENT_ID` in `wrangler.jsonc` becomes that environment's, and is merged. A
   value typed into Cloudflare's dashboard holds only until the next push to `main`, which
   deploys the file's.
3. The user registration action is switched on there (step 5b), errors at Deny.
4. Try it: a sign-up at `mailinator.com`, a real one, and
   `node tools/probe-account-delete.mjs start` for "Delete account".

`AccountConfig.ClientId` is not part of this move, and it has to agree with it: the app
signs in with its own id, and the Worker deletes an account only for a token issued to the
Worker's. It became Production's on 2026-10-08, together with the app's own line about the
ways to sign in (`WindowText.AccountWays`, which names the password since then). Windows
1.0.3 and the Mac's 0.1.0 are the first versions that require the account. Before 1.0.3 is
uploaded, step 9; and a build is tried by hand first, step 8, which nobody has done with
Production's id.

### 1. WorkOS

[workos.com](https://workos.com) → sign up. The dashboard has two environments:
**Staging**, for trying things, and **Production**, for what ships. Each has its own client
id and API key. Set up Staging first and try the whole flow with it; do the same steps in
Production before a release, and ship Production's client id.

### 2. The ways to sign in

**Authentication**: turn on **Magic Auth** (a code by email), **Google OAuth**,
**Microsoft OAuth** and **Password**. The four are what the privacy policy names. Read the
password rules on the same page before Production, and set them the same as in Staging.

In Staging, Google and Microsoft work with WorkOS's own demo credentials. In Production they
need Viblyy's own — steps 6 and 7.

Magic Auth's emails are sent by WorkOS; nothing to set up. To send them from `viblyy.com`
instead of WorkOS's address, add the domain under the email settings and put the DNS records
it asks for into Cloudflare, where `viblyy.com` already is.

### 3. Where AuthKit may send the browser

**Redirects**: add `https://viblyy.com/signin` as a redirect URI and make it the default.
Set the sign-out redirect to `https://viblyy.com`. Nothing else: the list is every place a
sign-in can be sent, and this is the only one.

### 4. What AuthKit looks like

**Branding**: the name Viblyy, the images in `store/workos/` (the icon, and the logo with
the name in a version for a dark page and one for a light page, all made from
`tools/vibly.svg`), the dark background `#0b0f17` and the navy `#2e2a5d`, so the page the
app opens looks like the app. A custom
domain for it (`auth.viblyy.com`) is optional and can come later.

**On the day a custom authentication domain is set up, it also goes into the Worker**, as
the variable `WORKOS_ISSUER` in `wrangler.jsonc` (`https://auth.viblyy.com`). The access
tokens then name that domain as their issuer, and the Worker deletes an account only for a
token from the issuer it expects: without the variable, "Delete account" answers 401 to
everyone. What a token then names as its issuer has not been seen;
`node tools/probe-account-delete.mjs start` reads it from a real one, and deletes nothing.

### 5. The client id and the API key

**API Keys**:

| Value | Goes into | Secret? |
|---|---|---|
| Client ID, `client_…` | `AccountConfig.ClientId`, and `vars.WORKOS_CLIENT_ID` in `wrangler.jsonc` | no |
| API key, `sk_…` | the Worker's secret `WORKOS_API_KEY` only | **yes** |

The secret goes in through Cloudflare, never into a file or a chat: **Workers & Pages →
vibly → Settings → Variables and Secrets → Add → Secret**, name `WORKOS_API_KEY`; or
`npx wrangler secret put WORKOS_API_KEY`.

### 5b. The registration action

On the dashboard's **Actions** page, add a *user registration* action with the endpoint
`https://viblyy.com/api/account/registration`. Leave what happens on an error at **Deny**.
The dashboard gives the actions secret:

| Value | Goes into | Secret? |
|---|---|---|
| Actions secret | the Worker's secret `WORKOS_ACTIONS_SECRET` only | **yes** |

In through Cloudflare like the API key, or `npx wrangler secret put WORKOS_ACTIONS_SECRET`.
Each environment has its own; the Worker holds one, so it answers the environment whose
secret it was given. **The Worker and its secret come first, the endpoint in WorkOS second**:
with the endpoint on and no answer behind it, nobody can make an account.

The list is refreshed by hand, now and then and before a release:
`node tools/update-disposable-domains.mjs`, then `node tools/verify-account-registration.mjs`,
then read the diff.

### 6. Google (Production)

1. [console.cloud.google.com](https://console.cloud.google.com) → a new project `Viblyy`.
2. **Google Auth Platform → Branding**: app name Viblyy, support email, the logo,
   `viblyy.com` as the authorised domain, `https://viblyy.com/privacy` as the privacy policy.
   Audience **External**, then **Publish app** (in Testing only listed testers can sign in).
3. **Clients → Create client → Web application.** Authorised redirect URI: the one WorkOS
   shows under Authentication → Google OAuth.
4. Client ID and secret into that same WorkOS page.

Only the basic scopes are asked for (email, profile), so Google's verification is a
branding check, not a security review. In Production it was passed without being asked for:
the Verification Center said "verified and is being shown to users" as soon as the app was
published, logo and all. The terms of service link was left empty; there is no such page.

### 7. Microsoft (Production)

**It needs a directory, and a personal Microsoft account has none.** Signed in as
`elliotmarions@gmail.com` the portal answers "New registration" with a notice that apps can
no longer be made outside a directory. Partner Center has **Account settings → Tenants →
Create Microsoft Entra ID**, and on this account the button is disabled. What worked is an
Azure account, which asks for a card and makes the directory `Viblyy.onmicrosoft.com`; the
steps below are done signed in to that directory, not with the personal account and not
with an employer's.

The personal account already lists an app, `Viblyy.46c4758e3f3b`, made 2026-09-21 for
personal accounts only. Nothing in this repository names it; by its name it is the Store
package's. It is not the sign-in's app and was left as it is.

1. [portal.azure.com](https://portal.azure.com) → **Microsoft Entra ID → App registrations
   → New registration**. Name Viblyy; supported account types **Accounts in any
   organizational directory and personal Microsoft accounts**; redirect URI (Web): the one
   WorkOS shows under Authentication → Microsoft OAuth.
2. **Certificates & secrets → New client secret.** It expires — at most 24 months — and
   sign-in with Microsoft stops the day it does. Put the date in a calendar.
3. Application (client) ID and the secret's value into that WorkOS page.
4. **Branding & properties**: the logo, `https://viblyy.com` as the home page, the privacy
   policy's address. Without a verified publisher Microsoft shows "unverified" on its consent
   screen; verifying needs a Microsoft Partner Network id and can come later.

The portal also warns that end users cannot consent to a newly registered multitenant app
without a verified publisher. WorkOS asks for `email` and `profile` only, which is the kind
of request that warning is said not to cover — **not tried**. A work or school account is
what would show it; a personal one is not affected either way.

### 8. Try it

1. Merge. Cloudflare deploys the page and the Worker; the desktop workflow builds the app.
2. Start the app: the sign-in card instead of the Now page. Sign in each of the three ways,
   and once more with "Paste code".
3. Settings → Account shows the address. Sign out: the card comes back, the music does not
   move. Sign in, then Delete account: the user is gone from WorkOS's **Users**.
4. Sign up with an address at `mailinator.com`: AuthKit's page refuses it with Viblyy's
   words, and no user appears in **Users**.

### 9. The stores

- **Microsoft Store.** Before the first upload that requires sign-in: the new privacy text
  (`docs/privacy.html`, "Your account", already written), the listing text
  (`docs/msstore-listing.md`, already changed), a retaken `4-settings.png`, and a
  **Notes for certification** line: "Viblyy requires a free account. Sign in with any
  Microsoft or Google account from the window that opens; no payment is involved." The
  Partner Center privacy declaration changes from "no personal information" to "collects
  the email address".
- **Chrome Web Store.** Nothing: the extension has no account and sends nothing new.
