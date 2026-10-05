# The launch

Viblyy for Windows and for Mac go out on the same day, with the extension that links to them
(Elliot's choice, 2026-09-29). Until then the site says "Not ready yet" and the Mac page is held
back in draft PR #136. This is the order of that day, and what has to be true before it.

## Before the day

- [x] **Apple Developer Program** membership active, and the Developer ID made and in the
      repository's secrets ([`macos.md`](macos.md#signing-and-notarizing)). Done 2026-10-02:
      the certificate is valid until 2031-09-17.
- [x] **The first notarized run** of desktop-macos (Run workflow on `main`) is green: Apple
      has taken both apps and both images. Done 2026-10-02, on the branch
      `developer-id-real-certificate` and not on `main` (run 36936207887, third attempt):
      the apps in a minute, the images in a minute and a half. The first attempt waited six
      hours on Apple for an image and was cancelled there, which a first submission from a
      new account can do.
- [x] **The Mac tried on a Mac**: steps 1–9 in [`macos.md`](macos.md#testing-it-on-a-mac), from
      the notarized image, written into that file. This is also the test of
      `Viblyy.entitlements` under the enforced hardened runtime, which the runner cannot give.
      Begun 2026-10-04 ([`macos.md`](macos.md#measured-on-a-mac-2026-10-04)): the entitlements
      hold, and Claude Desktop is followed shown, covered and minimised, with Spotify. The
      notarized build with what that day changed was installed and started there on
      2026-10-05. Apple Music, "As it arrives", the screen locked and the extension's
      link were tried that day too, and the Code tab on another Space, in full screen,
      closed, hidden and locked, and the sign-in and the sign-out with a build that has
      Staging's client id, and a Claude Code turn in a terminal. Done 2026-10-05, as far
      as what this item said was left. Not tried, from step 9: the chat in those states, a
      cloud session minimised, another language, and the ChatGPT app (the last list in
      that section).
- [x] **Cloudflare R2**: bucket `viblyy-downloads`, `download.viblyy.com` connected,
      `CLOUDFLARE_API_TOKEN` and `CLOUDFLARE_ACCOUNT_ID` in the secrets
      ([`macos.md`](macos.md#publishing-a-release), on the `mac-site` branch until #136 is merged).
      Done by 2026-10-05: both secrets are there, and `download.viblyy.com` answers through
      Cloudflare, 404 until the first images are published.
- [x] **Microsoft Store**: the submission with the version to launch (1.0.2.0 or later) is
      published, not a draft, in Partner Center. The listing is
      https://apps.microsoft.com/detail/9MZ572TK9D35. Published 2026-10-05.
- [ ] **A friend has used it** for a few days, on Windows at least. Begun 2026-10-05.

## The day, in this order

1. **The Mac images.** Actions → desktop-macos → Run workflow on `main`, with *Publish* ticked.
   Then check that both links answer with the image, not an error page:
   ```
   curl -sI https://download.viblyy.com/mac/Viblyy-arm64.dmg
   curl -sI https://download.viblyy.com/mac/Viblyy-x64.dmg
   ```
   Both `200`, `content-type: application/x-apple-diskimage` or `application/octet-stream`,
   and a length of about 43 MB.
2. **The extension.** Stage the store package from `main` with
   `node tools/build-store-package.mjs` (version 1.1.1 or later — 1.1.0 predates the Mac link),
   zip it from the inside as it prints, so `manifest.json` is at the root of the archive, and
   upload the zip in the Chrome Web Store dashboard. The reasons for `activeTab` and `optional_host_permissions` are in
   [`store-listing.md`](store-listing.md). Review takes from hours to days, so the site can go
   out before it is through: the extension in the store works without the apps.
3. **The site.** In #136, move the privacy policy's date to today in both copies
   (`docs/privacy.html` and `site/privacy.html`), take it out of draft, wait for CI, and merge.
   Before merging, bring `site/know-when-claude-is-done.html` along: its last section says
   the Windows app "is not out yet" and points the terminal at the hook — make it name both
   apps and link /windows and /mac as released.
   Cloudflare deploys `main` within a minute or two; then open viblyy.com, /windows, /mac and
   /privacy and check that the Store button and both download buttons go where they say.
   The indexnow workflow tells Bing about the changed pages by itself.
4. **`site/mac/latest.json`** already says the version the first release is (0.1.0), so there
   is nothing to raise the first time. From the second release on, raise it only after the new
   images are on the page (`macos.md`, "Each release").
5. **The mail to the "Tell me" list** — below. Once, and then the addresses are deleted: the
   form promised "One mail when Viblyy for Windows is ready, then the address is deleted."
6. **Take the form's endpoint away**: `/api/notify` and the `NOTIFY` namespace in
   `worker/index.js` and `wrangler.jsonc`, since nothing posts to it once the form is gone
   (#136 removes the form). A small PR of its own, after the mail.

## The mail to the "Tell me" list

**2026-10-05: no address was on the list, so no mail went out.** `/api/notify` answers 410
and the `NOTIFY` binding is out of `wrangler.jsonc`; the namespace itself is deleted in the
Cloudflare dashboard (Workers & Pages → KV). What follows is kept for the record.

The addresses are keys in the Workers KV namespace `NOTIFY`, `windows:<address>`. From the
repository, signed in to Cloudflare with `npx wrangler login`:

```
npx wrangler kv key list --binding NOTIFY --remote --prefix windows:
```

Send it from support@viblyy.com, **every address in Bcc**, never in To or Cc — the recipients
must not see each other. Plain text, no tracking pixel, no link shortener.

> **Subject:** Viblyy for Windows is ready
>
> Hi,
>
> You asked to hear when Viblyy for Windows was ready. It is, in the Microsoft Store:
> https://apps.microsoft.com/detail/9MZ572TK9D35
>
> There is a Mac version too: https://viblyy.com/mac
>
> This is the only mail you will get. Your address has been deleted, as promised.
>
> Elliot, Viblyy
> support@viblyy.com

Then delete every address, and check that none is left:

```
npx wrangler kv key list --binding NOTIFY --remote --prefix windows: \
  | node -e "for (const k of JSON.parse(require('fs').readFileSync(0))) console.log(k.name)" \
  | while read -r key; do npx wrangler kv key delete --binding NOTIFY --remote "$key"; done
npx wrangler kv key list --binding NOTIFY --remote --prefix windows:
```

The last command must print `[]`. An address that wrote to support@ to be removed before the
day is already gone; one that writes after the mail has nothing left to remove.
