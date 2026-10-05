/**
 * Viblyy — stamps the chosen appearance on <html> before the page is painted.
 *
 * Shared by the popup and the settings page, and loaded as a plain (non-module)
 * script in <head> on purpose: a module is `defer` by definition and runs only
 * once the document is fully parsed, which is after the first frame may already
 * have been painted in the wrong mode. A blocking script in the head starts the
 * read as early as possible.
 *
 * DARK IS THE DEFAULT, since 2026-09-26, as in Viblyy Desktop. Both pages carry
 * `data-theme="dark"` in their own markup, so the first frame is dark before anything
 * has been read, and this script only has something to do for someone who chose Light.
 * The read is asynchronous — chrome.storage has no synchronous path — so that person
 * has a theoretical one-frame window of dark; holding the page invisible until storage
 * answers would be worse than one frame of the other palette.
 *
 * The value is read straight from storage rather than through the service worker:
 * the worker may be asleep, and waking it costs far more than this read.
 */
(() => {
  const KEY = 'vibly/settings';

  /** Only a chosen Light is light: nothing chosen, and anything else, is the default. */
  function apply(theme) {
    document.documentElement.dataset.theme = theme === 'light' ? 'light' : 'dark';
  }

  try {
    chrome.storage.local.get(KEY, stored => {
      // Rule 4: storage failing to answer must not cost the page its appearance.
      if (chrome.runtime.lastError) return;
      apply(stored?.[KEY]?.theme);
    });
  } catch { /* no storage — the markup's dark applies, which is the default anyway */ }
})();
