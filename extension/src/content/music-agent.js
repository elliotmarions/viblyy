/**
 * Flow — music-agent (isolerad värld)
 *
 * Budbärare, inget annat. All faktisk mediakontroll bor i media-tap.js som körs i
 * sidans egen värld — det är enda stället man kommer åt element som aldrig når
 * DOM:en, vilket är precis vad Spotify Web använder.
 *
 * Den här filen finns bara för att MAIN world saknar tillgång till chrome.runtime.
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

  // Diagnostik och användarhandlingar går vidare till service workern.
  document.addEventListener('flow:event', ev => {
    let data;
    try { data = JSON.parse(ev.detail); } catch { return; }
    try {
      chrome.runtime.sendMessage({ channel: 'flow/music-event', origin: location.origin, ...data });
    } catch { /* workern sover eller kontexten är ogiltig — tyst enligt regel 4 */ }
  });

  function ask(payload) {
    return new Promise(resolve => {
      const id = `c${++seq}`;
      // Svarar tappen inte alls är den inte injicerad. Hellre ett tydligt svar
      // än ett löfte som aldrig löses ut och låser service workern.
      const timer = setTimeout(() => {
        PENDING.delete(id);
        resolve({ ok: false, error: 'media-tap svarade inte' });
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
    return true;   // svaret kommer asynkront
  });
})();
