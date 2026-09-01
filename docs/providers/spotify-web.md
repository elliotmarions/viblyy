# Provider: Spotify Web (open.spotify.com)

Verified 2026-07-30 in Chrome 150, both in an ordinary tab and as an installed web app
(PWA window).

## The finding that shaped the whole music layer

During playback:

```js
document.querySelectorAll('audio,video').length   // → 0
```

Zero elements. Spotify keeps its audio element **entirely outside the DOM** — it exists
only as a JavaScript object. No DOM scan in the world finds it, however deep you go into
shadow roots.

The element is also a **`<video>`**, not `<audio>`, even though the content is pure audio.
Widevine/EME requires a video element.

```
tag: "video", playing: true, volume: 1, readyState: 4, detached: true
tag: "audio", playing: false, muted: true, readyState: 0, detached: true
```

The second element is muted and empty — probably a waker for the autoplay policy. It must
not be controlled.

## Consequence: the control has to sit in MAIN world

A content script in an isolated world cannot reach the element. That world has its own
copies of the DOM prototypes, so it sees neither the page's objects nor catches the page's
calls. Therefore:

- `media-tap.js` runs in `world: "MAIN"` and owns the registry, the volume, the ramp and
  the attribution
- `music-agent.js` is only a bridge to `chrome.runtime`, which MAIN world lacks

The registry is filled from a DOM scan **plus** patching of
`HTMLMediaElement.prototype.play/pause/load`, the volume setter, the `Audio` constructor
and `document.createElement`. The volume setter is the one that catches elements already
playing when we were injected.

The tap has to be registered at `document_start`. Inject after the fact and the element is
only caught when the page happens to touch it again.

## Behaviour

| | Result |
|---|---|
| Responds to `element.volume` | yes |
| Restores the volume itself | **no** — no `player-restored-volume` observed |
| Needs an adapter | no, the generic layer suffices |
| Works in a PWA window | yes, PWA windows are tabs to `chrome.tabs.query` |

That Spotify does not write its own volume value back was the big uncertainty in the music
design. It is settled.

## Fade

The volume is interpolated in **dB**, not in amplitude. `element.volume` is amplitude
while the ear hears logarithmically — a linear ramp puts almost all of the perceived
change into the first instant and then creeps through the last stretch. Perceived as
abrupt and uneven.

Current values: 900 ms down, 450 ms up, smoothstep on the time parameter for a soft start
and stop. The asymmetry is deliberate — see [`../architecture.md`](../architecture.md).

The ramp is driven by `MessageChannel`, not `setTimeout`. Chrome throttles timers to ~1 Hz
in hidden tabs, and the music tab is almost always hidden. **Verified to hold**: the fade
works in a background tab.
