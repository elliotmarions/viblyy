/*
 * Viblyy — the website's server-side routes.
 *
 * GET /providers.json is the provider registry, and it runs through the Worker for one
 * header the assets do not send: `Access-Control-Allow-Origin: *`. The extension fetches
 * it from its service worker, and viblyy.com is NOT in `host_permissions` — thirteen
 * service domains are, and the registry's own address is deliberately not one of them. An
 * extension fetch to an origin it holds no permission for is an ordinary cross-origin
 * request, so it needs the header or it is refused. GitHub Pages sent it on every response
 * for free, which is why nothing here had to say so until the file moved.
 *
 * Adding the host permission instead would be the wrong trade: it would widen the
 * extension's declared reach by a domain for the sake of one header, and the settings page
 * exists to show that reach honestly.
 *
 * POST /api/notify was the Windows page's "Tell me" form until the launch, 2026-10-05: an
 * address kept in a KV namespace for one mail when the app was out. The list was empty, and
 * the form went with the launch (#136), so the route answers 410 Gone for a page someone
 * still has open from before.
 *
 * POST /api/account/delete is Viblyy Desktop's "Delete account" (docs/accounts.md).
 * The app sends the person's own AuthKit access token. The Worker checks its signature
 * against WorkOS's public keys for this client, and deletes the user the token names with
 * the API key — the one key that may, and the reason this is here and not in the app. The
 * key is a Worker secret, never in this repository:
 *   npx wrangler secret put WORKOS_API_KEY
 * Nothing is kept about the request. Until the client id and the secret exist, it answers 503.
 * WorkOS's public keys are kept between requests, so a stream of made-up tokens is answered
 * here and not passed on to WorkOS as a stream of fetches. And one address is answered ten
 * times a minute, then 429 (the DELETE_LIMIT binding in wrangler.jsonc).
 *
 * POST /api/account/registration is asked by WorkOS, not by the app, before it makes an
 * account (a "user registration action", docs/accounts.md). The Worker answers Deny for an
 * address at a throwaway mail service (worker/disposable-domains.js) and Allow for every
 * other. The question and the answer are both signed with a secret only WorkOS and this
 * Worker hold, so nobody else can ask, and nobody can answer in its place:
 *   npx wrangler secret put WORKOS_ACTIONS_SECRET
 * The address is read to answer and is not kept. Until the secret exists, it answers 503.
 *
 * Every other request goes straight to the assets without running any of this. worker/ sits
 * outside site/ so its source is never served as a file.
 */

import { isDisposable } from "./disposable-domains.js";

export default {
  async fetch(request, env) {
    const url = new URL(request.url);

    if (url.pathname === "/providers.json") {
      // The asset is still the source of the bytes — this only re-wraps it with the one
      // header, and keeps whatever status the assets answered with.
      const asset = await env.ASSETS.fetch(request);
      const res = new Response(asset.body, asset);
      res.headers.set("Access-Control-Allow-Origin", "*");
      return res;
    }

    if (url.pathname === "/api/account/delete") return deleteAccount(request, env);

    if (url.pathname === "/api/account/registration") return mayRegister(request, env);

    if (url.pathname === "/api/notify") return new Response("Gone", { status: 410 });

    return env.ASSETS.fetch(request);
  },
};

const WORKOS = "https://api.workos.com";

/**
 * Deletes the account whose access token came with the request, and only that one: the id
 * is the `sub` of a token WorkOS signed for this client, never something the caller says.
 */
async function deleteAccount(request, env) {
  if (request.method !== "POST") {
    return new Response("Method not allowed", { status: 405, headers: { Allow: "POST" } });
  }
  const clientId = env.WORKOS_CLIENT_ID;
  const key = env.WORKOS_API_KEY;
  if (!clientId || clientId.includes("REPLACE_") || !key) {
    return Response.json({ error: "accounts are not set up" }, { status: 503 });
  }

  // Ten a minute from one address, before anything is checked: an account is deleted once,
  // and nobody has a reason to ask more often (the binding is in wrangler.jsonc). Without
  // the binding the route works as it did, so a deploy that lost it deletes accounts still.
  if (env.DELETE_LIMIT) {
    const from = request.headers.get("CF-Connecting-IP") || "unknown";
    const { success } = await env.DELETE_LIMIT.limit({ key: from });
    if (!success) {
      return Response.json({ error: "too many requests" }, { status: 429, headers: { "Retry-After": "60" } });
    }
  }

  const auth = request.headers.get("Authorization") || "";
  const token = auth.startsWith("Bearer ") ? auth.slice(7).trim() : "";
  if (!token) return Response.json({ error: "no access token" }, { status: 401 });

  let claims;
  try {
    claims = await verifiedClaims(token, clientId, env.WORKOS_ISSUER);
  } catch {
    return Response.json({ error: "could not reach the account service" }, { status: 502 });
  }
  if (!claims || typeof claims.sub !== "string" || !claims.sub) {
    return Response.json({ error: "the access token is not valid" }, { status: 401 });
  }

  try {
    const gone = await fetch(`${WORKOS}/user_management/users/${encodeURIComponent(claims.sub)}`, {
      method: "DELETE",
      headers: { Authorization: `Bearer ${key}` },
    });
    // Already gone is what was asked for.
    if (!gone.ok && gone.status !== 404) {
      return Response.json({ error: "the account could not be deleted" }, { status: 502 });
    }
  } catch {
    return Response.json({ error: "could not reach the account service" }, { status: 502 });
  }
  return Response.json({ deleted: true });
}

/**
 * Who issues the access tokens. Their `iss` is this address, then `user_management/`, then
 * the client id — read from a real token on 2026-10-07 (tools/probe-account-delete.mjs);
 * WorkOS's documentation gives only the address. With a custom authentication domain the
 * address is that domain, and on that day it goes into the Worker's variable WORKOS_ISSUER,
 * or "Delete account" answers 401 to everyone (docs/accounts.md, step 4).
 */
const WORKOS_ISSUER = "https://api.workos.com/";

/**
 * The token's claims if WorkOS issued and signed it for this client and it has not expired;
 * null if not. Throws only when the keys cannot be fetched, which is WorkOS's trouble, not
 * the caller's. RS256 against the client's JWKS — the same check WorkOS's own SDKs make.
 */
async function verifiedClaims(token, clientId, issuer) {
  const parts = token.split(".");
  if (parts.length !== 3) return null;
  let header, claims;
  try {
    header = JSON.parse(base64UrlText(parts[0]));
    claims = JSON.parse(base64UrlText(parts[1]));
  } catch {
    return null;
  }
  if (header.alg !== "RS256" || typeof claims.exp !== "number" || claims.exp * 1000 <= Date.now()) return null;

  const from = issuer ? (issuer.endsWith("/") ? issuer : `${issuer}/`) : WORKOS_ISSUER;
  if (claims.iss !== `${from}user_management/${clientId}`) return null;

  const jwk = await signingKey(header.kid, clientId);
  if (!jwk) return null;

  const publicKey = await crypto.subtle.importKey(
    "jwk", { kty: jwk.kty, n: jwk.n, e: jwk.e, alg: "RS256", ext: true },
    { name: "RSASSA-PKCS1-v1_5", hash: "SHA-256" }, false, ["verify"]);
  const signed = new TextEncoder().encode(`${parts[0]}.${parts[1]}`);
  const good = await crypto.subtle.verify("RSASSA-PKCS1-v1_5", publicKey, base64UrlBytes(parts[2]), signed);
  return good ? claims : null;
}

/** How long WorkOS's keys are used before they are fetched again. They change rarely. */
const KEYS_KEPT_MS = 60 * 60_000;

/**
 * How soon the keys may be fetched again for a key id they do not hold. A new key is the one
 * honest reason for an unknown id, and a made-up token is the other: without this, each one
 * would be a fetch from WorkOS. The cost is that a token signed with a key WorkOS made
 * within the last minute is refused until the minute is over.
 */
const KEYS_AGAIN_MS = 60_000;

/** The keys as last fetched. It lives as long as this instance of the Worker does, and no longer. */
let keyring = { clientId: "", keys: [], fetched: 0 };

/** WorkOS's RSA key with this id for the client, or null when it has none. Throws when the keys cannot be fetched. */
async function signingKey(kid, clientId) {
  const mine = k => k.kid === kid && k.kty === "RSA";
  if (keyring.clientId === clientId) {
    const age = Date.now() - keyring.fetched;
    const held = keyring.keys.find(mine);
    if (held && age < KEYS_KEPT_MS) return held;
    if (!held && age < KEYS_AGAIN_MS) return null;
  }
  const res = await fetch(`${WORKOS}/sso/jwks/${encodeURIComponent(clientId)}`);
  if (!res.ok) throw new Error(`jwks ${res.status}`);
  const { keys = [] } = await res.json();
  keyring = { clientId, keys, fetched: Date.now() };
  return keys.find(mine) || null;
}

/** How old a question from WorkOS may be: a copy of one caught on the way is worth nothing after this. */
const ACTION_TOLERANCE_MS = 30_000;

/** What the person reads on AuthKit's page when the address is refused. */
const THROWAWAY = "Viblyy needs an email address you keep. A temporary address can't be used.";

/**
 * WorkOS's question before it makes an account: may this address register? Deny for a
 * throwaway mail service, Allow otherwise. It is asked for every way to sign up — a code by
 * email, a password, Google, Microsoft.
 *
 * Nothing is answered to a request WorkOS did not sign. The header is
 * `WorkOS-Signature: t=<ms>,v1=<hex>`, the HMAC-SHA256 of `<t>.<the body as sent>` with the
 * actions secret; the answer carries the same kind of signature over its own payload, and
 * WorkOS refuses one without it.
 */
async function mayRegister(request, env) {
  if (request.method !== "POST") {
    return new Response("Method not allowed", { status: 405, headers: { Allow: "POST" } });
  }
  const secret = env.WORKOS_ACTIONS_SECRET;
  if (!secret) return Response.json({ error: "accounts are not set up" }, { status: 503 });

  const body = await request.text();
  const sent = /^t=(\d{1,16}),\s*v1=([0-9a-f]{64})$/.exec(request.headers.get("WorkOS-Signature") || "");
  if (!sent || Math.abs(Date.now() - Number(sent[1])) > ACTION_TOLERANCE_MS
      || !sameText(sent[2], await hmacHex(secret, `${sent[1]}.${body}`))) {
    return Response.json({ error: "the request is not signed by the account service" }, { status: 401 });
  }

  let email;
  try {
    const action = JSON.parse(body);
    if (action.object === "user_registration_action_context") email = action.user_data?.email;
  } catch {
    // Falls through: a body that is not the question has no address.
  }
  if (typeof email !== "string") return Response.json({ error: "not a registration" }, { status: 400 });

  const payload = isDisposable(email)
    ? { timestamp: Date.now(), verdict: "Deny", error_message: THROWAWAY }
    : { timestamp: Date.now(), verdict: "Allow" };
  return Response.json({
    object: "user_registration_action_response",
    payload,
    signature: await hmacHex(secret, `${payload.timestamp}.${JSON.stringify(payload)}`),
  });
}

async function hmacHex(secret, text) {
  const key = await crypto.subtle.importKey(
    "raw", new TextEncoder().encode(secret), { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
  const mac = await crypto.subtle.sign("HMAC", key, new TextEncoder().encode(text));
  return Array.from(new Uint8Array(mac), b => b.toString(16).padStart(2, "0")).join("");
}

/** Compares all of both, so how long it took says nothing about where they differ. */
function sameText(a, b) {
  if (a.length !== b.length) return false;
  let differ = 0;
  for (let i = 0; i < a.length; i++) differ |= a.charCodeAt(i) ^ b.charCodeAt(i);
  return differ === 0;
}

function base64UrlBytes(text) {
  const b64 = text.replace(/-/g, "+").replace(/_/g, "/").padEnd(Math.ceil(text.length / 4) * 4, "=");
  return Uint8Array.from(atob(b64), c => c.charCodeAt(0));
}

function base64UrlText(text) {
  return new TextDecoder().decode(base64UrlBytes(text));
}
