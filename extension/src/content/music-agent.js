/**
 * Flow — music-agent (isolated world)
 *
 * A messenger, nothing more. All the actual media control lives in media-tap.js,
 * which runs in the page's own world — the only place you can reach elements that
 * never make it into the DOM, which is exactly what Spotify Web uses.
 *
 * This file exists only because MAIN world has no access to chrome.runtime.
 */
(() => {
  'use strict';
  if (window.__flowMusicAgent) return;
  window.__flowMusicAgent = true;

  const PENDING = new Map();
  const TIMEOUT_MS = 5000;
  let seq = 0;

  document.addEventListener('flow:res', ev => {
    let data;
    try { data = JSON.parse(ev.detail); } catch { return; }
    const entry = PENDING.get(data.id);
    if (!entry) return;
    PENDING.delete(data.id);
    clearTimeout(entry.timer);
    entry.resolve(data.payload);
  });

  // Diagnostics and user actions are passed on to the service worker.
  document.addEventListener('flow:event', ev => {
    let data;
    try { data = JSON.parse(ev.detail); } catch { return; }
    try {
      chrome.runtime.sendMessage({ channel: 'flow/music-event', origin: location.origin, ...data });
    } catch { /* the worker is asleep or the context is invalid — silent, rule 4 */ }
  });

  function ask(payload) {
    return new Promise(resolve => {
      const id = `c${++seq}`;
      // If the tap doesn't answer at all it isn't injected. Better a clear answer
      // than a promise that never settles and blocks the service worker.
      const timer = setTimeout(() => {
        PENDING.delete(id);
        resolve({ ok: false, error: 'media-tap did not answer' });
      }, TIMEOUT_MS);

      PENDING.set(id, { resolve, timer });
      try {
        document.dispatchEvent(new CustomEvent('flow:cmd', { detail: JSON.stringify({ id, ...payload }) }));
      } catch (e) {
        PENDING.delete(id);
        clearTimeout(timer);
        resolve({ ok: false, error: String(e) });
      }
    });
  }

  chrome.runtime.onMessage.addListener((msg, _sender, sendResponse) => {
    if (!msg || msg.channel !== 'flow/music-cmd') return;
    ask(msg).then(sendResponse);
    return true;   // the answer arrives asynchronously
  });
})();
