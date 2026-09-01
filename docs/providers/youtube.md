# Provider: YouTube (www.youtube.com)

Verified 2026-08-03. Until now the measurement data existed only in the registry's
`verified` block and in the comments in `media-tap.js`.

Registry entry:

```json
{
  "id": "youtube",
  "label": "YouTube",
  "match": ["*://www.youtube.com/*"],
  "strategy": "generic",
  "reassertWhileDucked": true
}
```

## The finding: the player writes back its OWN value

The generic layer allows for two signatures when someone touches the volume during a duck.
One is a player putting back exactly the value we stored away — that is recognised by the
value. YouTube does something else:

| | |
|---|---|
| Volume before the duck | 0.96 |
| We ducked to | 0.15 |
| YouTube wrote | **0.32** |

Neither our ducked value nor the one we ducked from, but the player's own memory. It
therefore matches no known signature, is read as the user raising the volume, and **the
duck is released silently**.

An isolated measurement made it worse before it got better: there, 0.95 was written after a
change from 0.95, which at first made the two signatures look identical. That is why the
live run with 0.96 → 0.15 → 0.32 is the one that counts.

## Why it became a flag and not a number

The delay before the rewrite:

```
1416 ms   5812 ms   7254 ms   14161 ms
```

The spread is the whole point. A time window was tried first and was not enough: set to
12000 ms the duck slipped anyway, because that time the rewrite came after 14161 ms.

The pattern appears to depend on **where in a periodic reconciliation of ~15 s our change
lands**, not on a debounce. And a cycle time that has not been measured must not be guessed
into a number in the registry. Hence `reassertWhileDucked: true` and no number.

`PLAYER_FIGHT_WINDOW_MS` (1500 ms) therefore applies only to the value-based signature. It
does not hold for this kind of player, and that is written out in the code.

## What protects the user instead: the tempo

The flag tells the tap to count **every** raise during a running duck as the player,
whatever the value. The protection then rests entirely on how closely the changes arrive:

```js
const RAPID_REASSERT_MS = 1000;   // media-tap.js
```

The threshold has to sit **below** the fastest measured rewrite — 1416 ms — otherwise the
player's corrections count as war and the cap trips anyway. A finger on the slider produces
events tens of milliseconds apart and hits the cap immediately; the player's correction
arrives alone.

### The climbing branch, and what happens without it

The tempo is not enough on its own. A drag *is* rapid. The distinction is made on whether
the value climbs between two raises:

- **If it climbs** — a hand on the slider. The hand wins, no giving up.
- **The same number over and over** — the player's own memory.

Without that branch the user's own raise ends up in the give-up path, and since giving up
means the tab is **paused**, the consequence is that you drag the volume up and get
silence. Measured 2026-08-03 before the branch existed: **ten steps over 30 ms was enough
to pause the music.**

## The hole in the fallback chain

A flagged service corrects the player instead of giving up — and therefore never reaches
the pause.

`s.reasserts` is only incremented when the rewrite comes faster than `RAPID_REASSERT_MS`.
YouTube's comes after 1416 ms and up, so slower. The counter therefore stands still,
`MAX_REASSERTS` (3) is never reached, and `ducking-unsupported` never fires.

That is right for YouTube, where ducking actually works. But it means the chain has a hole:
**a flagged service that still cannot be ducked has no way onward.** See
[`../architecture.md`](../architecture.md) on value-agnostic recognition.

## Details belonging to the same page

`media-tap` holds the elements in `WeakRef` rather than as direct references, precisely
because sites like YouTube create and drop elements on every navigation. A `Set` of strong
references would have kept them from being cleaned up for as long as the tab lives.

Once we have given up on a player it keeps writing. That branch is value-agnostic for the
same reason as the guard above: a player putting back its own value never hits
`volumeBeforeDuck`. Without it a stubborn player is recorded as a human at the slider —
measured 2026-08-03 at ten times over 600 ms, a message every 60 ms waking the service
worker for something it doesn't handle anyway.

## The sister service

`music.youtube.com` is the same player family and the same signature, but writes back
intermittently rather than on an even cycle. See [`ytmusic.md`](ytmusic.md).
