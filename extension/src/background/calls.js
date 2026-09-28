/**
 * Calls in a tab: sites for talking to people, whose sound is never turned down.
 *
 * Found 2026-09-27 in a Discord call. Viblyy Desktop turned the call down with the music,
 * so the people on it went quiet whenever Claude answered, and it now leaves call
 * programs alone (desktop/Viblyy.Audio, `IsVoiceProcess`). The extension does the same
 * for tabs. None of these sites is in the manifest, but a person could grant one on the
 * options page, or give Viblyy every site in Chrome's own settings, and from then on an
 * audible call tab was a tab like any other to `findAudibleTabs`. The popup's "Allow on
 * <site>" (1.1.0) never offers one of these.
 *
 * By host, and a subdomain counts: `ptb.discord.com`, `app.zoom.us`, `us02web.zoom.us`.
 * The whole site is left alone, not only the call, because a tab's sound cannot be told
 * apart; a voice turned down is worse than a video left up.
 */
export const CALL_HOSTS = [
  'discord.com',
  'meet.google.com',
  'voice.google.com',
  'teams.microsoft.com',
  'teams.live.com',
  'teams.cloud.microsoft',
  'zoom.us',
  'zoom.com',
  'app.slack.com',
  'web.whatsapp.com',
  'web.telegram.org',
  'web.skype.com',
  'webex.com',
  'meet.jit.si',
  'whereby.com',
  'app.gather.town',
  'messenger.com',
];

/** Is the tab at this url a call site? A url that cannot be read is not. */
export function isCallTab(url) {
  let host;
  try { host = new URL(url).hostname.toLowerCase(); } catch { return false; }
  return CALL_HOSTS.some(h => host === h || host.endsWith('.' + h));
}
