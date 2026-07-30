/**
 * Flow — inställningar och onboarding.
 *
 * Chrome visar ingen manuell kontroll för `optional_host_permissions`; de måste
 * begäras av extensionen själv, och `chrome.permissions.request()` kräver en
 * användargest. Därför är den här sidan inte kosmetik — den är enda vägen till
 * åtkomst, och måste finnas innan något annat går att testa.
 *
 * Katalogen nedan flyttar in i provider-registret i steg 7. Tills dess bor den här.
 */

const CATALOG = {
  music: [
    { id: 'spotify',    name: 'Spotify',       host: 'open.spotify.com' },
    { id: 'ytmusic',    name: 'YouTube Music', host: 'music.youtube.com' },
    { id: 'youtube',    name: 'YouTube',       host: 'www.youtube.com' },
    { id: 'soundcloud', name: 'SoundCloud',    host: 'soundcloud.com' },
    { id: 'tidal',      name: 'Tidal',         host: 'listen.tidal.com' },
    { id: 'applemusic', name: 'Apple Music',   host: 'music.apple.com' },
    { id: 'deezer',     name: 'Deezer',        host: 'www.deezer.com' },
    { id: 'bandcamp',   name: 'Bandcamp',      host: 'bandcamp.com' },
  ],
  ai: [
    { id: 'claude',     name: 'Claude',        host: 'claude.ai' },
    { id: 'chatgpt',    name: 'ChatGPT',       host: 'chatgpt.com' },
    { id: 'gemini',     name: 'Gemini',        host: 'gemini.google.com' },
    { id: 'perplexity', name: 'Perplexity',    host: 'www.perplexity.ai' },
    { id: 'copilot',    name: 'Copilot',       host: 'copilot.microsoft.com' },
  ],
};

const pattern = host => `*://${host}/*`;
const msg = document.getElementById('msg');

function say(text, isError = false) {
  msg.textContent = text;
  msg.className = isError ? 'err' : '';
}

async function grantedOrigins() {
  const all = await chrome.permissions.getAll();
  return new Set(all.origins ?? []);
}

/**
 * webRequest är en obligatorisk behörighet sedan 2026-07-30.
 *
 * Den låg först i optional_permissions för att hålla installationsvarningen
 * liten, men vinsten fanns inte där: varningen som skrämmer kommer från host
 * permissions, och dem behåller vi valfria. Som valfri kunde den däremot
 * misslyckas tyst — beviljade origins men ingen lyssnare — och det ser för
 * användaren ut som att hela funktionen är trasig.
 */
async function renderWebRequest() {
  const el = document.getElementById('webrequest');
  const has = await chrome.permissions.contains({ permissions: ['webRequest'] });
  el.textContent = has
    ? 'Detektionen är aktiv.'
    : 'Behörigheten saknas — ladda om tillägget på chrome://extensions.';
}

async function render() {
  await renderWebRequest();
  const granted = await grantedOrigins();

  for (const [kind, items] of Object.entries(CATALOG)) {
    const list = document.getElementById(kind);
    list.replaceChildren();

    for (const item of items) {
      const origin = pattern(item.host);
      const on = granted.has(origin);

      const li = document.createElement('li');

      const name = document.createElement('span');
      name.className = 'name';
      name.append(item.name, ' ');
      const host = document.createElement('span');
      host.className = 'host';
      host.textContent = item.host;
      name.append(host);

      const button = document.createElement('button');
      button.textContent = on ? 'Påslagen' : 'Slå på';
      if (on) button.className = 'on';
      button.addEventListener('click', () => toggle(origin, on, item.name));

      li.append(name, button);
      list.append(li);
    }
  }

  // Egna sajter som inte finns i katalogen visas ändå, annars ser det ut som om
  // de försvunnit efter att man lagt till dem.
  const known = new Set(Object.values(CATALOG).flat().map(i => pattern(i.host)));
  const extra = [...granted].filter(o => !known.has(o));
  document.getElementById('granted').textContent = granted.size
    ? [...granted].join('  ·  ') + (extra.length ? '' : '')
    : 'Inga tjänster insläppta än.';
}

/**
 * request() måste kallas direkt i klickhanteraren. Ligger ett await före
 * anropet räknar Chrome inte längre gesten som färsk och begäran avvisas tyst.
 */
function toggle(origin, isOn, label) {
  const action = isOn
    ? chrome.permissions.remove({ origins: [origin] })
    : chrome.permissions.request({ origins: [origin] });

  action.then(ok => {
    if (ok) {
      say(isOn ? `${label} borttagen.` : `${label} insläppt.`);
    } else {
      say(isOn ? `Kunde inte ta bort ${label}.` : `Du avböjde åtkomst till ${label}.`, true);
    }
    return render();
  }).catch(e => say(String(e?.message ?? e), true));
}

document.getElementById('add').addEventListener('click', () => {
  const input = document.getElementById('custom');
  const raw = input.value.trim();
  if (!raw) return;

  // Tål att man klistrar in en hel adress i stället för bara domänen.
  let host;
  try {
    host = new URL(raw.includes('://') ? raw : `https://${raw}`).hostname;
  } catch {
    say('Det där ser inte ut som en domän.', true);
    return;
  }

  chrome.permissions.request({ origins: [pattern(host)] })
    .then(ok => {
      if (ok) { input.value = ''; say(`${host} insläppt.`); }
      else say(`Du avböjde åtkomst till ${host}.`, true);
      return render();
    })
    .catch(e => say(String(e?.message ?? e), true));
});

render();
