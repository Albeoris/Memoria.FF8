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

## Battle Draw, spell choice and junction strength

A native package can add `gameplay/battle-draw.json`. Use `schemaVersion` 1 and include one or more rules. The first active package in catalog precedence owns each rule independently.

| Rule | Values and scope |
|---|---|
| `quantity` | `numerator` 1–16 and `divisor` 1–256 scale the signed native battle Draw input, truncating toward zero. `maximum` is 1–100. `subtractSlotResistance` selects whether to subtract the enemy slot's resistance after division. The selected spell's Draw resistance still applies. An optional `assignedGuardianForce` (0–15) adds `assignedGuardianForceBonus` (−100 to 100) to the input when that GF is assigned. |
| `cast` | The Draw Cast scale factor is the consumed random byte AND `randomMask` (0–255), plus `randomBias` (0–255). Apply that factor to signed damage or healing and divide by `divisor` (1–256). |
| `junctionFullStockAt` | A threshold from 1–100. Junction stats read the full-strength projection at or above this threshold. Actual stock is retained. |
| `requireBattleMagicForSpell` | Require the caster's nonzero battle Magic to meet the stocked spell's kernel Draw resistance. |
| `requireFieldMagicForSpell` | Require the field caster's projected Magic to meet the stocked spell's kernel Draw resistance. |
| `stockPreservingPassiveMask` | Select one bit of the native 24-bit character ability flag set. An equipped matching passive preserves the character's spell stock when casting in battle or receiving an enemy Draw debit. Optional per-battle Magic tickets still apply. |

```json
{
  "schemaVersion": 1,
  "quantity": { "numerator": 1, "divisor": 4, "maximum": 16, "subtractSlotResistance": true },
  "junctionFullStockAt": 95
}
```

## Battle status and clock timing

Use `gameplay/status-timing.json` with `schemaVersion` 1. Each rule has an independent owner in catalog precedence. Existing battle continuations retain their configured policy and prepared integer timers.

| Rule | Values and scope |
|---|---|
| `fatigue` | `commands` lists the native queued command IDs. An eligible final physical or magical status contact sets Curse on the original party attacker if they do not have it. The timer is twice `(battleSpeed + 4) × durationScale`. A duration scale is 1–50. The optional `assignedGuardianForce` (0–15) uses `assignedGuardianForceDurationScale` instead when assigned to the attacker. Each optional exemption selects a `command`, optionally restricted to an `actionId` and a physical or magical contact by `physical`. |
| `autoRegen` | `passiveMask` selects one native 24-bit character ability flag. An owner starts with Regen for `duration` timer units (1–16,000). Their Regen renews and resists dispel. `replacesBattleStatusMask` may remove an existing Protect, Shell or Reflect auto-status when initializing this owner. |
| `preserveCurseWhenIncapacitated` | Preserve Curse on knockout or petrification. The native clock resumes its remaining duration when the incapacitation ends. |
| `atb` | `gaugeSpeedBias` (1–16) is added to the battle speed setting when constructing the raw maximum. `participantSpeedBias` (0–255) is added to the participant's Speed when computing per-tick gain. |
| `statusDuration` | The native timed-status duration is its installed duration byte times `(battleSpeed + speedBias) × multiplier`, with signed WORD storage. Both rule parameters range from 1–16. |
| `summon` | Compute `((battleSpeed + speedBias) × compatibility) / divisor`, multiply by `numerator` and divide by `scaleDivisor`, then multiply by four for the native charge. Each division truncates immediately. The first divisor ranges from 1–1024. The other rule parameters range from 1–16. |
| `wait` | Require all five Boolean flags `pauseInActionLists`, `pauseForTarget`, `pauseForMagicCastCount`, `pauseForSlotSearch` and `pauseDuringEscape`. These flags apply to a ready party in saved Wait mode. Setting `pauseDuringEscape` to false allows the existing escape-held input to bypass a selection hold. |
| `autoStatuses` | Each entry requires a single equipped `passiveMask` and a `battleStatusMask` chosen from Protect, Shell, Reflect and Float. Active entries contribute independently. |
| `autoBerserk` | `passiveMask` selects an equipped passive that starts battle with compelled Berserk. This marker is temporary and uses the Berserk presentation. |
| `initialAtb` | `guardianForce` (0–15) selects an assigned Guardian Force. `negativePercentBonus`, `lowPercentThreshold`, `lowPercentBonus` and `disadvantagedPercent` select bounded entry gauge adjustments for the original party participants. |
| `inclusiveLowHitPointThreshold` | Battle and field display treat the exact integer quarter as critical. The ordinary battle HP commit also treats the exact half as low HP. Recovery changes the quarter threshold. |
| `hideCurseInJunctionDefense` | Omit Curse from the Status Defense display and compact the icons. The Attack display and the underlying resistance retain the original value. |
| `doubleStatus` | Use native battle bit `0x800` as Double in command choice, repetition and presentation. The optional `autoPassiveMask` starts the party owner with permanent-for-battle Double. |
| `statusProtection` | `ownerBattleStatusMask` chooses either or both of battle bits `0x20000` and `0x08000000`. `savedStatusMask` may select statuses from `0x7F`, and `battleStatusMask` may select from `0x0101D60D` for the post-roll immunity gate. |
| `suppressLevelUpBonusFlags` | Independent entries `128`, `256`, `512`, `1024` or `2048` suppress new HP, Strength, Vitality, Magic or Spirit ability bonuses respectively. Previously recorded gains are preserved. |
| `regenAmount` | `guardianForce` (0–15) selects the original party recipient's equipped GF. The tick uses maximum HP divided by `divisor` (1–100) for that recipient, including when Zombie turns it into damage. |
| `poisonMitigation` | `divisor` (1–16) divides the rolled Poison damage before the primary damage limit when the enemy recipient carries the native percentage-damage immunity flag. |
