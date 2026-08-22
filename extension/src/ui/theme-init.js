/**
 * Flow — stämplar det valda ljusläget på <html> innan sidan ritas.
 *
 * Delas av popupen och inställningssidan, och laddas som ett vanligt (icke-modul)
 * skript i <head> med flit: en modul är `defer` per definition och körs först när
 * dokumentet är färdigparsat, alltså efter att första rutan redan kan ha ritats i
 * fel läge. Ett blockerande skript i huvudet startar läsningen så tidigt det går.
 *
 * Läsningen är ändå asynkron — chrome.storage har ingen synkron väg — så för den
 * som valt ett läge som INTE matchar systemet finns ett teoretiskt fönster på en
 * ruta där fel palett syns. Uppmätt i praktiken är läsningen klar långt före
 * första målning i en popup av den här storleken, men det är en kapplöpning och
 * inte en garanti. Priset för att stänga den helt vore att hålla sidan osynlig
 * tills lagret svarat, och en blank popup är värre än en rutas fel färg.
 *
 * Värdet läses direkt ur storage och inte genom service workern: workern kan sova,
 * och att väcka den kostar långt mer än den här läsningen.
 */
(() => {
  const KEY = 'flow/settings';

  /** 'system' stämplar ingenting — då är prefers-color-scheme det enda som gäller. */
  function apply(theme) {
    const root = document.documentElement;
    if (theme === 'light' || theme === 'dark') root.dataset.theme = theme;
    else delete root.dataset.theme;
  }

  try {
    chrome.storage.local.get(KEY, stored => {
      // Regel 4: ett lager som inte svarar ska inte kosta sidan dess utseende.
      if (chrome.runtime.lastError) return;
      apply(stored?.[KEY]?.theme ?? 'system');
    });
  } catch { /* ingen storage — systemläget gäller, vilket är rätt förval ändå */ }
})();
