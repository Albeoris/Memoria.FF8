# Duel controls and Guardian Force Boost

## Duel bindings

Open Settings, select the keyboard or controller bindings, then choose the Duel group. Each row represents one of the four face buttons, four shoulder buttons or four directions. The row shows the normal action and its current binding. Select two rows to exchange the actions for Duel on that device. Selecting the first row again cancels. Reset Duel bindings restores the original links without changing the general keys or buttons.

A Duel binding follows an action. If you exchange Confirm and Card for Duel, changing the general Confirm key also changes the key used for the Duel Card input. Keyboard and controller assignments are independent. This mapping lives in the controls profile and applies to input, battle prompts and magazine combinations. Profiles without Duel assignments follow the ordinary bindings. The mapping is part of the engine and requires no package.

## Simultaneous buttons

A technique can contain a combination in one button word. The battle HUD places the two prompts in one column. Press both together. Packages can also allow a short gap while the first button stays down. Add this contribution to [gameplay rules](gameplay-rules.md).

```json
{
  "schemaVersion": 1,
  "tuning": [
    { "setting": "DuelChordWindowPolls", "value": 3 }
  ]
}
```

The value is an integer from 0 to 8. Zero is the default and requires the complete button word in one input pulse. A value of 3 also admits a second press in any of the next three Duel input polls. Polls follow the battle UI clock. A combined press must exactly match a word of an offered technique, including its preceding sequence. The two presses occupy one input position. Learning restrictions and automatic selection still apply.

## Boost clocks and warnings

The [Guardian Force Boost](gameplay-rules.md#guardian-force-boost) resource accepts an optional `stepsPerSecond` property alongside the version and CSV reference. Choose 15 for the original timer units or 30 for finer phase timing. Omitting it keeps the 15-step profile. The kernel still controls the initial delay and total duration. The timer scales these values and each rolled phase to the selected clock before applying tier percentages and minimums.

The CSV accepts the following settings in addition to the basic profile.

| Row | Meaning |
| --- | --- |
| `warn;10` | Show an X during the last ten steps of each safe phase. The range is 0 through 255. Zero disables the warning. Defaults to zero at 15 steps per second and ten at 30. |
| `fade;1` | Fade the warning in over four levels. With zero, the default, the warning X is solid. |
| `tier;45;60;85;12` | At 45% Boost or higher, scale safe phases to 60% and red phases to 85%. Use a 12-step warning. Leave off the final column to inherit the global warning. |

The safe phase takes its warning from the tier active at the start of the phase. A higher Boost reached during the phase affects the next roll. A long warning can cover the entire safe phase. The PRESS prompt remains active throughout the warning, including its final step. STOP means the next press resets Boost. The value shown before the first press does not alter damage if the player never presses.

Compatibility packages can require `native-duel-chords-v1`, `native-duel-button-bindings-v1` and `native-guardian-boost-warning-v1` when they depend on these features. They mount the rule documents through the existing `native-gameplay-rules-v1` and `native-guardian-boost-v1` contracts.
