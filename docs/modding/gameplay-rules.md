# Native gameplay and startup rules

A native package can provide `gameplay/rules.json` beside its root `mod.json`. These rules work on the engine's Classic and Remastered paths. For the descriptor format, see [Define a status override](behaviors.md#define-a-status-override).

```json
{
  "schemaVersion": 1,
  "startup": ["SkipPublisherMovie"],
  "tuning": [
    { "setting": "DrawBonus", "value": 4 },
    { "setting": "ApMultiplier", "value": 2 }
  ]
}
```

The supported automatic startup rules are `SkipPublisherMovie`, `SkipSquareLogo`, `SkipCreditsPause` and `SkipCreditsImages`. Active packages contribute their declared skips together. Manual skip input remains part of the engine.

| Tuning setting | Values |
|---|---|
| `DrawBonus` | Whole units 0–100 added by the supported Draw calculation |
| `ApMultiplier`, `ExperienceMultiplier`, `GuardianExperienceMultiplier` | Whole multipliers 0–100 for their respective rewards |
| `UnlimitedMagic`, `UnrestrictedScanRotation` | 0 or 1 |
| `MaximumDamage` | Whole units 0–100,000. The default 9,999 preserves each action's native cap |
| `RareItemFirst`, `RareItemSecond`, `RareItemThird`, `RareItemFourth` | Percentages with a combined total of 100. Declare all four together |

The first active package in catalog precedence owns each field. A complete Rare Item table has one owner. These effective values are layered over the player's independent gameplay settings and release those settings when the owning rule is disabled. Save-owned stock, rewards and progress retain their existing formats.

The engine's bundled compatibility manifest translates earlier reviewed Junction packages into these same native contributions. The recognized groups contain the complete reviewed sections and directive context, so imported options retain their existing scope. Reviewed denials remain visible under the imported package.
