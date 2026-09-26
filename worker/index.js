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
 * POST /api/notify is the Windows page's "Tell me" form.
 * The Windows page asks for an address to write to when the app is ready. Each address is
 * one key in the NOTIFY namespace, `windows:<address>`, with the time it was left as the
 * value — nothing else about the visitor is kept, not the IP and not the user-agent. The
 * same address twice is one key, so a second press changes nothing but the time.
 *
 * Reading the list, and removing one address on request:
 *   npx wrangler kv key list --binding NOTIFY --remote --prefix windows:
 *   npx wrangler kv key delete --binding NOTIFY --remote "windows:<address>"
 *
 * The form works without JavaScript: a plain POST is answered with a redirect back to the
 * page, and the page reads ?notify= to say how it went. With JavaScript the page asks for
 * JSON and stays where it is.
 *
 * POST /api/account/delete is Viblyy Desktop's "Delete account" (docs/accounts.md).
 * The app sends the person's own access token; the Worker asks Supabase whose it is, and
 * deletes that user with the service-role key — the one key that may, and the reason this
 * is here and not in the app. The key is a Worker secret, never in this repository:
 *   npx wrangler secret put SUPABASE_SERVICE_ROLE_KEY
 * Nothing is kept about the request. Until the project and the secret exist, it answers 503.
 *
 * Every other request goes straight to the assets without running any of this. worker/ sits
 * outside site/ so its source is never served as a file.
 */

const ADDRESS = /^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/;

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

    if (url.pathname !== "/api/notify") return env.ASSETS.fetch(request);
    if (request.method !== "POST") {
      return new Response("Method not allowed", { status: 405, headers: { Allow: "POST" } });
    }

    const wantsJson = (request.headers.get("Accept") || "").includes("application/json");
    const answer = (result, status) =>
      wantsJson
        ? Response.json({ result }, { status })
        : Response.redirect(new URL(`/windows?notify=${result}#notify`, url), 303);

    let form;
    try {
      form = await request.formData();
    } catch {
      return answer("invalid", 400);
    }

    // A field people never see. Anything that fills it in is a bot; it is told it worked.
    if (form.get("website")) return answer("ok", 200);

    const address = String(form.get("email") || "").trim().toLowerCase();
    if (address.length > 254 || !ADDRESS.test(address)) return answer("invalid", 400);

    try {
      await env.NOTIFY.put(`windows:${address}`, new Date().toISOString());
    } catch {
      return answer("error", 500);
    }
    return answer("ok", 200);
  },
};

/**
 * Deletes the account whose access token came with the request, and only that one: the id
 * is Supabase's answer about the token, never something the caller says.
 */
async function deleteAccount(request, env) {
  if (request.method !== "POST") {
    return new Response("Method not allowed", { status: 405, headers: { Allow: "POST" } });
  }
  const base = env.SUPABASE_URL;
  const key = env.SUPABASE_SERVICE_ROLE_KEY;
  if (!base || base.includes("REPLACE_") || !key) {
    return Response.json({ error: "accounts are not set up" }, { status: 503 });
  }

  const auth = request.headers.get("Authorization") || "";
  const token = auth.startsWith("Bearer ") ? auth.slice(7).trim() : "";
  if (!token) return Response.json({ error: "no access token" }, { status: 401 });

  let user;
  try {
    const who = await fetch(`${base}/auth/v1/user`, {
      headers: { apikey: key, Authorization: `Bearer ${token}` },
    });
    if (who.status === 401 || who.status === 403) {
      return Response.json({ error: "the access token is not valid" }, { status: 401 });
    }
    if (!who.ok) return Response.json({ error: "could not reach the account service" }, { status: 502 });
    user = await who.json();
  } catch {
    return Response.json({ error: "could not reach the account service" }, { status: 502 });
  }
  if (!user || typeof user.id !== "string" || !user.id) {
    return Response.json({ error: "the access token is not valid" }, { status: 401 });
  }

  try {
    const gone = await fetch(`${base}/auth/v1/admin/users/${encodeURIComponent(user.id)}`, {
      method: "DELETE",
      headers: { apikey: key, Authorization: `Bearer ${key}` },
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
