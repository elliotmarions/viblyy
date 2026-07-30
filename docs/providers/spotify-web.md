# Provider: Spotify Web (open.spotify.com)

Verifierat 2026-07-30 i Chrome 150, både i vanlig flik och som installerad
webbapp (PWA-fönster).

## Fyndet som formade hela musiklagret

Under pågående uppspelning:

```js
document.querySelectorAll('audio,video').length   // → 0
```

Noll element. Spotify håller sitt ljudelement **helt utanför DOM:en** — det finns
bara som JavaScript-objekt. Ingen DOM-genomsökning i världen hittar det, oavsett
hur djupt man går i shadow roots.

Elementet är dessutom ett **`<video>`**, inte `<audio>`, trots att innehållet är
rent ljud. Widevine/EME kräver ett video-element.

```
tag: "video", playing: true, volume: 1, readyState: 4, detached: true
tag: "audio", playing: false, muted: true, readyState: 0, detached: true
```

Det andra elementet är muteat och tomt — troligen en väckare för
autoplay-policyn. Det ska inte styras.

## Konsekvens: kontrollen måste ligga i MAIN world

Ett content script i isolerad värld kan inte nå elementet. Den världen har egna
kopior av DOM-prototyperna, så den ser varken sidans objekt eller fångar sidans
anrop. Därför:

- `media-tap.js` kör i `world: "MAIN"` och äger registret, volymen, rampen och
  attributionen
- `music-agent.js` är bara en brygga mot `chrome.runtime`, som MAIN world saknar

Registret fylls från DOM-genomsökning **plus** patchning av
`HTMLMediaElement.prototype.play/pause/load`, volym-settern, `Audio`-konstruktorn
och `document.createElement`. Volym-settern är den som fångar element som redan
spelade när vi injicerades.

Tappen måste registreras vid `document_start`. Injicerar man i efterhand fångas
elementet först när sidan råkar röra det igen.

## Beteende

| | Resultat |
|---|---|
| Svarar på `element.volume` | ja |
| Återställer volymen själv | **nej** — inga `player-restored-volume` observerade |
| Behöver adapter | nej, generiska lagret räcker |
| Fungerar i PWA-fönster | ja, PWA-fönster är tabbar för `chrome.tabs.query` |

Att Spotify inte skriver tillbaka sitt eget volymvärde var den stora osäkerheten
i musikdesignen. Den är avförd.

## Fade

Volym interpoleras i **dB**, inte i amplitud. `element.volume` är amplitud medan
örat hör logaritmiskt — en rak ramp lägger nästan hela den upplevda förändringen
i första ögonblicket och kryper sedan sista biten. Uppfattas som brådstörtad och
ojämn.

Nuvarande värden: 900 ms ner, 450 ms upp, smoothstep på tidsparametern för mjuk
start och stopp. Asymmetrin är avsiktlig — se [`../architecture.md`](../architecture.md).

Rampen drivs av `MessageChannel`, inte `setTimeout`. Chrome strypar timers till
~1 Hz i dolda flikar, och musikfliken är nästan alltid dold. **Verifierat att
det håller**: fade fungerar i bakgrundsflik.
