/**
 * Viblyy — Viblyy Desktop, through Chrome's Native Messaging
 *
 * The extension reaches the music in its tabs and nothing outside them. Whoever plays in
 * the Spotify app, or anything else on the computer, gets nothing from it — that was the
 * plain sentence the boundary of 2026-09-03 left (architecture.md, "Two products, one
 * boundary"). With Viblyy Desktop installed, this passes on what the extension decided,
 * and the app moves the music outside the browser at the same moments.
 *
 * WHAT IS SENT IS THE DECISION, not the signals behind it: `duck`, `restore`, `release`.
 * The extension's duckAt, grace and exceptions have already chosen the moment, and the
 * app carries it out at once. One set of rules, so the tab and the app move together.
 * The app never ducks a browser's own audio, so nothing is ducked twice.
 *
 * NOT A SOCKET. The WebSocket to 127.0.0.1 was removed because any web page can open one.
 * Native Messaging has no such door: Chrome starts the app's exe itself, and only for an
 * extension id the app's manifest names. The browser does not own the app's lifetime
 * either — what Chrome starts is a relay that puts one word on the app's pipe and exits.
 *
 * OPTIONAL, and off until asked for. `nativeMessaging` is an optional permission, so
 * nobody who installed the extension is asked anything by an update; the switch in
 * Settings requests it, and the permission being granted is the setting.
 *
 * Nothing here may hold up the music in the tabs: every call is fire-and-forget, and a
 * missing app is the normal case rather than an error.
 */

export const HOST = 'com.viblyy.desktop';
const STATUS_KEY = 'vibly/desktop-status';

export async function desktopAllowed() {
  try {
    return await chrome.permissions.contains({ permissions: ['nativeMessaging'] });
  } catch {
    return false;
  }
}

/**
 * One message to the app. Resolves to `{ ok, error? }` and never rejects: `not-installed`
 * when Chrome finds no host, `not-running` when the relay found no app behind it.
 */
async function send(message) {
  if (!(await desktopAllowed()) || !chrome.runtime.sendNativeMessage) return { ok: false, error: 'off' };
  try {
    const reply = await chrome.runtime.sendNativeMessage(HOST, message);
    return reply?.ok ? { ok: true } : { ok: false, error: reply?.error === 'not running' ? 'not-running' : 'refused' };
  } catch (e) {
    // "Specified native messaging host not found." — the app is not installed, or has
    // not been started once to register itself.
    return { ok: false, error: /not found/i.test(String(e?.message)) ? 'not-installed' : 'failed' };
  }
}

async function remember(result) {
  try {
    await chrome.storage.session.set({ [STATUS_KEY]: { ...result, at: Date.now() } });
  } catch { /* rule 4: the status line is never worth an exception */ }
}

/**
 * The extension moved the music: `duck`, `restore` or `release`. `providerId` names the
 * AI (claude), `host` is what a person reads (claude.ai); the app lists the tab by it.
 */
export function tellDesktop(event, providerId = null, host = null) {
  (async () => {
    const result = await send({ v: 1, event, provider: providerId ?? undefined, host: host || undefined });
    if (result.error !== 'off') await remember(result);
  })().catch(() => {});
}

/** For Settings: is the app there and running? Asks it now. */
export async function desktopStatus() {
  if (!(await desktopAllowed())) return { allowed: false };
  const result = await send({ v: 1, event: 'ping' });
  await remember(result);
  return { allowed: true, ...result };
}
