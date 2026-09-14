/**
 * Viblyy — stamps the chosen appearance on <html> before the page is painted.
 *
 * Shared by the popup and the settings page, and loaded as a plain (non-module)
 * script in <head> on purpose: a module is `defer` by definition and runs only
 * once the document is fully parsed, which is after the first frame may already
 * have been painted in the wrong mode. A blocking script in the head starts the
 * read as early as possible.
 *
 * The read is still asynchronous — chrome.storage has no synchronous path — so
 * anyone who picked a mode that does NOT match their system has a theoretical
 * one-frame window where the wrong palette shows. In practice the read finishes
 * well before first paint for a page this size, but it is a race and not a
 * guarantee. The price of closing it entirely would be holding the page invisible
 * until storage answers, and a blank popup is worse than one frame of wrong color.
 *
 * The value is read straight from storage rather than through the service worker:
 * the worker may be asleep, and waking it costs far more than this read.
 */
(() => {
  const KEY = 'vibly/settings';

  /** 'system' stamps nothing — then prefers-color-scheme is the only thing in play. */
  function apply(theme) {
    const root = document.documentElement;
    if (theme === 'light' || theme === 'dark') root.dataset.theme = theme;
    else delete root.dataset.theme;
  }

  try {
    chrome.storage.local.get(KEY, stored => {
      // Rule 4: storage failing to answer must not cost the page its appearance.
      if (chrome.runtime.lastError) return;
      apply(stored?.[KEY]?.theme ?? 'system');
    });
  } catch { /* no storage — the system mode applies, which is the right default anyway */ }
})();
