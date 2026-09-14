/**
 * Viblyy — the support log.
 *
 * What a person can say about a bug is "the music stayed down". What we need to know is
 * which service was playing, whether the duck was ever taken back, and whether anything
 * had already gone wrong before it. That gap is what this file closes: a short, local
 * record the user can read, copy and paste into a mail.
 *
 * THE WHOLE FILE IS BOUND BY ONE RULE. Everything written here is meant to be handed to
 * someone else, so nothing may enter that the user would not knowingly send. In practice:
 *
 *   - domains, never URLs — no path, no query, no fragment
 *   - never a tab title, never page or conversation content
 *   - no identifiers, no cookies, no dump of storage
 *   - short codes from the list below, so a line cannot grow into a sentence
 *
 * `note()` therefore truncates `detail` rather than trusting its callers. The cap is a
 * backstop, not the rule — the rule is that callers pass a domain or a fixed phrase —
 * but a backstop is what keeps a future caller's mistake from becoming a leak.
 *
 * Twenty entries, and they live in chrome.storage.local rather than in `session`: a
 * report is written after the fact, often after the browser has been restarted, and a
 * log that empties itself at the moment of restart would be empty exactly when it is
 * asked for.
 */

const EVENTS_KEY = 'vibly/events';
const STATS_KEY = 'vibly/stats';

/**
 * Twenty is not a compromise between "some" and "all" — it is what still reads as a
 * story. A blob nobody skims is a blob nobody checks before sending, and the promise
 * that this can be read before it is sent is the reason it may exist at all.
 */
const MAX_EVENTS = 20;

/** A cap on the shape of a line, not on what a caller is allowed to mean. */
const MAX_DETAIL = 60;

/**
 * The codes in use. Kept as a list because it is documentation with a use: it is the
 * answer to "what can appear in a report", and the options page's own test reads it.
 *
 * An unknown code is still written. A silent drop would hide the caller's mistake in
 * the one place nobody looks — and an unfamiliar word in a report is a smaller problem
 * than a missing line.
 */
export const EVENT_CODES = [
  // What Viblyy did, and to whom. A duck with no restore under it is the complaint
  // "the music stayed down", written at the moment it happened.
  'duck',
  'restore',

  // Why it may have stopped making sense: the thing being acted on went away.
  'music-tab-lost',
  'ai-tab-lost',

  // The registry drifting out of date with the world, from both ends — the site
  // changed its markup, or the update never arrived.
  'selector-miss',
  'registry-update-failed',

  // Reported by the tap, through `recordDiagnostic`. These are the ones that used to
  // be rows in the diagnostics list on the settings page, and this is where they went
  // when it was removed: the same words, in the report the user can hand over.
  'player-restored-volume',
  'player-restored-volume-late',
  'ducking-unsupported',
  'autoplay-blocked',
];

/**
 * Every write goes through one queue.
 *
 * A ring buffer is read-modify-write, and the worker's callers do not take turns: a duck
 * and a lost tab can land in the same millisecond. Two rounds that read the same array
 * both write their own copy, and one of the two events is gone — the kind of loss that
 * only shows as an inexplicable gap in a report months later. `catch` before `then` so a
 * failed round doesn't block the queue forever, the same pattern as
 * `syncRegisteredScripts` in index.js.
 */
let queue = Promise.resolve();

const serialise = fn => {
  queue = queue.catch(() => {}).then(fn);
  return queue;
};

async function readKey(key, fallback) {
  try {
    const stored = await chrome.storage.local.get(key);
    return stored[key] ?? fallback;
  } catch {
    // Rule 4: storage failing must never be able to stop the thing that was happening
    // when we tried to record it.
    return fallback;
  }
}

/**
 * The local day, as YYYY-MM-DD.
 *
 * "Today" has to mean the user's today — a UTC boundary would roll the counter over in
 * the middle of a Swedish evening, and someone reporting a bug at 23:30 would read "0
 * today" about a session they had just spent ducking. `sv-SE` is the shortest route to
 * an ISO-shaped local date; the locale is a date format here, not a language choice.
 */
const localDay = (at = Date.now()) => new Date(at).toLocaleDateString('sv-SE');

/**
 * Records one event. Never throws, never delays its caller's own work: callers hand it
 * off without awaiting, because a duck must not wait for a log line.
 */
export function note(code, detail = '') {
  return serialise(async () => {
    const events = await readKey(EVENTS_KEY, []);
    const entry = {
      t: Date.now(),
      code: String(code).slice(0, MAX_DETAIL),
      detail: String(detail ?? '').slice(0, MAX_DETAIL),
    };

    // slice(-MAX) and not shift(): the oldest falls out by being outside the window,
    // which stays correct even if a stored array from an older version is longer.
    try {
      await chrome.storage.local.set({ [EVENTS_KEY]: [...events, entry].slice(-MAX_EVENTS) });
    } catch { /* rule 4 */ }
  });
}

export async function readEvents() {
  const events = await readKey(EVENTS_KEY, []);
  return Array.isArray(events) ? events.slice(-MAX_EVENTS) : [];
}

// `byMode` answers the question the setting was added to answer: which of the two
// people actually keep. Absent on installations that ducked before the mode existed,
// so it is always read through a spread rather than indexed into.
const EMPTY_STATS = { ducksTotal: 0, ducksToday: 0, day: null, lastDuckAt: null, seen: {}, byMode: {} };

/**
 * A duck happened. Counts it, and stamps when.
 *
 * The two counters answer different questions in a report. "41 total" says the
 * installation works and has worked for a while; "0 today" next to a complaint that the
 * music never goes down says the thing being reported has not happened once — which
 * moves the search from the volume path to the detection path before a single question
 * is asked.
 */
export function noteDuck(mode = null, at = Date.now()) {
  return serialise(async () => {
    const stats = { ...EMPTY_STATS, ...(await readKey(STATS_KEY, {})) };
    const day = localDay(at);
    const sameDay = stats.day === day;
    const byMode = { ...(stats.byMode ?? {}) };
    if (mode) byMode[mode] = (byMode[mode] ?? 0) + 1;

    try {
      await chrome.storage.local.set({
        [STATS_KEY]: {
          ...stats,
          day,
          ducksTotal: (stats.ducksTotal ?? 0) + 1,
          ducksToday: (sameDay ? stats.ducksToday ?? 0 : 0) + 1,
          lastDuckAt: at,
          byMode,
        },
      });
    } catch { /* rule 4 */ }
  });
}

/**
 * This AI provider was observed doing something.
 *
 * Observed, not supported — those are two different claims and the report says which one
 * it is making. The registry can list a provider Viblyy has never once seen answer on this
 * machine, and that difference is the first thing worth knowing when someone says
 * "Viblyy does nothing on Perplexity": never seen means the detection never fired, and
 * that is a different bug from a duck that fires and doesn't stick.
 */
export function seen(providerId, at = Date.now()) {
  if (!providerId) return Promise.resolve();
  return serialise(async () => {
    const stats = { ...EMPTY_STATS, ...(await readKey(STATS_KEY, {})) };
    try {
      await chrome.storage.local.set({
        [STATS_KEY]: { ...stats, seen: { ...(stats.seen ?? {}), [providerId]: at } },
      });
    } catch { /* rule 4 */ }
  });
}

export async function readStats() {
  const stats = { ...EMPTY_STATS, ...(await readKey(STATS_KEY, {})) };

  // A counter from another day is not today's, whatever it says. The reset happens on
  // the next duck, and until then this is the only thing standing between a stale number
  // and a report that claims it is current.
  if (stats.day !== localDay()) stats.ducksToday = 0;
  return stats;
}
