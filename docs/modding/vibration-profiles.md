# Controller vibration profiles

Classic and Remastered use the same PlayStation envelopes. Field scripts own event and movie cues. The battle trigger widget and individual effect programs own battle cues. A package can change the shape of either motor's response while keeping the original trigger, priority and timing. Players can adjust the overall strength in [controller settings](../players/controls.md).

## Replacing the catalog

Copy the [built-in catalog](../../src/Memoria.FF8.Runtime/VibrationProfiles.json) to `gameplay/vibration-profiles.json` beside your package's root `mod.json`, preserving the `gameplay` directory. Edit the profiles you want to change. The highest-priority active package with that path supplies the whole catalog. Disabling it selects the next package or the built-in catalog. The package loader validates the document before publishing it. A rejected edit leaves the last accepted resources active.

Version 1 accepts documents up to 512 KiB. It requires `version`, four named banks, and the `battleEffects` array.

| Bank | Consumer |
|---|---|
| `field` | Field VM `SETVIBRATE`, including cues synchronized to movie frames |
| `battleTrigger` | Gunblade and Renzokuken trigger requests |
| `system` | Resume feedback |
| `world` | World transport feedback |
| `battleEffects` | Effect directors and effect-script vibration operations |

Each bank has a `size` of 1 through 256 and a `profiles` object keyed by zero-based pattern index. Keep the directory size when removing a pattern. A missing key inside the directory is an empty slot. The original callers can request that slot and receive the normal missing-pattern result. Each battle effect group has positive, unique `ids` and a `banks` array. Use one bank for a shared profile set or one bank per ID for an indexed family, in variant order.

## Authoring an envelope

A pattern has two arrays, large motor first and small motor second. An empty array keeps that channel silent. A nonempty array begins with an even level from 0 through 510, followed by one or more pairs of transition length and target level. Each transition takes 1 through 255 queue samples. For example, the following entry uses only the large motor.

```json
"3": [[128, 2, 64, 2, 0], []]
```

Its large-motor samples are 128, 96, 64, 32 and 0. The first sample publishes the starting level. The queue interpolates subsequent samples in half-level units, rounds down, doubles and clamps the result at 255. Overlapping slots contribute the maximum value independently on each channel. An active slot keeps its original streams when the package selection changes. A battle captures its selected profiles at entry.

The large channel drives SDL's low-frequency motor proportionally. The small channel switches SDL's high-frequency motor on at a mixed level of 128 and off below it. Reducing the global strength to 50% halves both amplitudes after this conversion. The player setting does not affect script execution or the position of an envelope.

Measure durations in queue samples. A battle publication normally advances one sample. Two ordinary field callbacks advance one sample, and a consecutive decoded movie frame advances one. A field script can gate different requests on different frames of the same movie.
