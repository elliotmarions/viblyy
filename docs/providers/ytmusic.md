# Provider: YouTube Music (music.youtube.com)

Verified 2026-08-03, the same day as [`youtube.md`](youtube.md) and by the same method.
Until now the measurement data existed only in the registry's `verified` block.

Registry entry:

```json
{
  "id": "ytmusic",
  "label": "YouTube Music",
  "match": ["*://music.youtube.com/*"],
  "strategy": "generic",
  "reassertWhileDucked": true
}
```

## The same family, the same signature

The same player family as YouTube — `#movie_player` exists here too — and the same basic
behaviour: **writes back its own saved value in a single jump**, not the value that applied
before the duck. Hence the same flag, and the whole reasoning behind it is in
[`youtube.md`](youtube.md).

The difference is *when* it happens.

## The measurement: eight attempts, three outcomes

Measured in isolation with Viblyy out of the picture — the volume was set to 0.15 directly on
the element, and then we observed who touched it.

| Outcome | Count | |
|---|---|---|
| Wrote back | 3 | always to **1.0**, the player's saved value, never to the value before the change |
| No action at all | 3 | within 35–40 s |
| Discarded | 2 | track change during the measurement |

The delay for the three that wrote:

```
21002 ms   25801 ms   26832 ms
```

Slower and more tightly grouped than YouTube's 1416–14161 ms — but the important thing is
not the numbers, it is that three of six valid attempts gave nothing at all.

### The two discarded ones are a lesson of their own

YouTube Music **swaps media element on a track change**, and the volume then restarts at
1.0. It looks like a rewrite and is not. Count it as one and you get a signature that
doesn't exist.

Telling them apart requires knowing which element you are looking at — which is exactly
what `media-tap`'s registry does, and what a measurement by hand has to do deliberately.

## Why intermittent is a reason to flag, not to wait

Half the attempts gave no action. The temptation is to call it "works most of the time" and
wait for more data.

The counter-argument is in the registry and is worth repeating: **a duck that slips
sometimes is harder to understand than one that always does.** A fault that can be
reproduced gets reported and fixed. One that strikes every third time becomes "Viblyy is
buggy".

The same reasoning applies to Copilot's flickering stop button — see
[`copilot.md`](copilot.md), where the challenge causing the flicker occurred in only one of
two runs.

## What was not measured

**What decides whether the player writes back or not.** Three of six did, three did not, and
there is no observation about what separated them. So the cycle time is not known here
either — which is the same reason as on YouTube that the flag is a boolean and not a number.

**The hole in the fallback chain applies here too.** A flagged service never reaches the
pause, because `s.reasserts` is only incremented by rewrites faster than
`RAPID_REASSERT_MS` (1000 ms) and the measured ones sit at 21 seconds and up. Fine as long
as ducking works, which it does — but it is no way onward if it stops.
