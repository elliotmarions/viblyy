/*
 * Viblyy — the website's one server-side route: POST /api/notify.
 *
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
 */

const ADDRESS = /^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/;

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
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
