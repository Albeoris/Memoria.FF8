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
| `UseStandardScan` | Set to 1 to display the standard Scan result for previously scanned targets. |
| `RevealScanAffinities` | Set to 1 to display elemental affinities for targets with concealed HP. |
| `UseExpandedEnemyTypes` | Set to 1 to interpret the selected enemy classification flags and use corresponding kernel Scan labels. The original startup status producers for these repurposed flags are disabled. Provide matching enemy and text data. |
| `UseRegularRenzokukenAgainstStoppedTargets` | Set to 1 to use the standard equivalents of the four special target sequences when Stop is active at selection. |
| `ExperienceBoostPassiveMask`, `ExperienceBlockPassiveMask` | Distinct single bits in the native 24-bit character passive mask. The boost doubles the shared character EXP portion. The block suppresses the recipient's character EXP. Zero disables its rule. |
| `UseSavedExperienceSetting` | Set to 1 to expose the native saved experience control between battles. Disabling experience omits character EXP. Pair it with a GF growth rule that respects the saved setting to withhold shared GF EXP. The standard Scan view remains available. |
| `SharedExperienceScaleLimit` | An integer 1?60,000 caps the scaled shared EXP before the HP fraction. A negative signed 32-bit HP product becomes the maximum signed 32-bit value before division. |
| `MugRateGuardianForce`, `MugRateGuardianForceMultiplier`, `GuaranteedMugCharacter` | GF ID 0?15, total-threshold multiplier 1?8 and character ID 0?10. An assigned GF scales steal rate plus half Speed. The selected character passes the attempt threshold against eligible targets. |
| `DuelTimerWeapon`, `DuelTimerRawBonus` | A weapon ID from 0 to 255 and a timer addend from 0 to 63. Duel uses the bonus when the actor equips that weapon. Each unit adds four callbacks. |
| `ShotTimerWeapon`, `ShotTimerRawBonus` | A weapon ID from 0 to 255 and a timer addend from 0 to 63. Shot adds four callbacks per unit when the actor equips the selected weapon. |
| `CrisisLevelOneGuardianForce` | Guardian Force ID 0 to 15. When assigned to the actor, it raises a calculated crisis level of 1 to 2 with the same original draw. |
| `ScanHiddenHpModel` | A native participant model ID from 0 to 255. Scan conceals HP for that ID while retaining independent number-format and affinity conditions. |
| `DuelManualLearnedMask` | A bit mask for Duel action IDs 0?9. For a selected action the actor has yet to learn, manual input compares the first button word to the original unavailable-input value. Automatic choice retains its original ownership. |

The first active package in catalog precedence owns each field. A complete Rare Item table has one owner. These effective values are layered over the player's independent gameplay settings and release those settings when the owning rule is disabled. Save-owned stock, rewards and progress retain their existing formats.

The engine's bundled compatibility manifest translates earlier reviewed Junction packages into these same native contributions. The recognized groups contain the complete reviewed sections and directive context, so imported options retain their existing scope. Reviewed denials remain visible under the imported package.

## Card and Devour

An optional `cardRate` object specifies `characterId`, `weaponId` and `multiplier` from 1 to 8. The multiplier applies to the matching actor's Card conversion threshold. Card keeps its original eligibility checks and native random draws.

An optional `devourHp` object specifies `baseMultiplier`, `savedFirstWeapon`, `emptyRecipeByteMultiplier`, `nativeCharacter` and `nonemptyRecipeByteMultiplier`. Devour multiplies the attacker's effective HP term before the usual target comparison and roll. The first original enemy slot uses a nonzero sentinel. The following three use one byte each from the saved weapon recipe flags, starting with the low byte. The empty-byte override requires the given weapon in the first saved character record. The nonempty-byte override requires the chosen attacking character. Other cases use the base multiplier. All three multipliers range from 1 to 8.

The `PermanentStatIncrement` tuning value ranges from 1 to 255. It sets the permanent gain per Devour stat flag and per level for original Strength, Vitality, Magic and Spirit bonus abilities that grant permanent gains. HP and item gains keep their own rules. A selected level-up suppression still prevents the corresponding gain.

## Equipment statistics

An `equipmentStatBonuses` array in `gameplay/rules.json` adds live stat bonuses for exact character and equipped weapon IDs. Use `HitPoints`, `Strength`, `Vitality`, `Magic`, `Spirit`, `Speed` or `Luck`. The maximum addend is 9999 for HP and 255 for other stats. The normal percentage modifiers and caps still apply. The renderer and battle use the same calculated stats, and bonuses disappear when a different weapon is equipped. Item and level-up growth stay in their saved banks. Each combination of character, weapon and statistic goes to the first active package declaring it.

~~~json
{
  "schemaVersion": 1,
  "equipmentStatBonuses": [
    { "characterId": 2, "weaponId": 13, "stat": "Spirit", "amount": 10 }
  ]
}
~~~

## Slots weapon and level rules

An optional `slots` object in `gameplay/rules.json` can set a `defaultThresholds` row, `weaponBuckets` rows, or `levelOverrides` rows. Each thresholds row specifies four ordered boundaries from 0 to 256. A sampled byte below `first` selects the first bucket. The remaining comparisons use `second`, `third` and `fourth` in order. A weapon row applies to its `weaponId`. Each level row supplies `weaponId`, `belowLevel` from 2 to 100 and `levelIndex` from 0 to 10. The index replaces the ordinary level divided by ten when the actor's current level falls below the threshold. Slots retains its four original random draws.

~~~json
{
  "schemaVersion": 1,
  "slots": {
    "weaponBuckets": [
      { "weaponId": 2, "thresholds": { "first": 13, "second": 77, "third": 133, "fourth": 244 } }
    ],
    "levelOverrides": [
      { "weaponId": 2, "belowLevel": 17, "levelIndex": 6 }
    ]
  }
}
~~~

The highest-priority row wins for each weapon and operation. Rows for other weapons and operations contribute together.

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
| `enemyCounterStatus` | `blockedSavedStatuses` and `blockedBattleStatuses` independently replace the normal enemy callback's saved and battle masks. KO and the upstream dispatch checks still apply. |
| `returnDamageDivisor` | Divide the existing retained unsigned damage counter by an integer 1–16 upon consuming and clearing it. |
| `enemyFormationHp` | Each row declares `originalFirstModel`, `specialEncounter`, `specialCoefficient` and `otherCoefficient`. The raw first model byte selects a row for the encounter, even when that slot is dormant. The selected linear coefficient applies to every enemy reached in that original formation. |
| `allowMagicalAuraAndCurseTogether` | Include both statuses when they are present after magical status application. Physical contact keeps its own exclusivity rule. |
| `autoPotionHighMissingHpItems` | List 1–6 distinct native recovery item IDs from 1, 2, 3, 4, 5 and 9 in high-deficit preference order. The ordinary low-deficit path and applicable thresholds remain in use. |
| `readEnemyVitZeroResistance` | Read Vit 0 resistance from the selected enemy DAT's additional resistance byte. |
| `cardImmunityMask`, `devourImmunityMask` | Select one raw battle status bit each. The corresponding enemy target refuses Card or Devour during command preparation. |
| `clearBattleExitSavedStatuses` | Select temporary marker bits from the native mask `0x1C80` to clear when projecting final battle statuses to the field. Live battle snapshots retain those bits. |
| `guardianStatusChance` | Use `guardianForce` (0–15), `minimumChance`, `maximumChance` and `addChance` to adjust the status chance in the Attack, Magic, Blue Magic, Shot and Item preparation families. The selected owner must use the original party allocation. |
| `enemyCriticalStatusMask` | Select a raw enemy battle status bit. An enemy with this status succeeds on the existing physical critical roll after that roll is consumed. |

## Battle effect presentation

Put one operation per JSON file under `tables/effect-presentation/`. Use `schemaVersion` 1 and supply `effect`, the native effect ID. Operations that apply to the casting camera or action geometry use effect `0`. The first active package owns each effect and operation independently.

| `operation` | Parameters |
|---|---|
| `recovery-counters` | Effect 59. `recoveryCounters.targetRelease` and `recoveryCounters.contact` each range from 1 to 60. They change the visual release equality and signed contact threshold. |
| `initializer-texture` | Effect 58 can load `mag032.tim` through `texture`. Effect 25 can load `mag054-071.tim` with `element` 64. |
| `camera-resource` | Choose `fire` for effect 54, `zombie` for effect 25 with `element` 64, or `white-wind` for effect 310. The effect retains its original camera entry and task ownership. |
| `target-pools` | Effect 273. Supply `targetPools.targetCapacity` from 3 to 8 and `targetPools.particleStride` of 24 or 32. The result always accommodates the actual contact count. |
| `enemy-panning` | Effect 0. Supply `enemyPanning` with one to sixteen distinct gates. Each gate selects `model` and at least one of `command`, `statusAttack`, `hasStatusAttack` or `magicPromptPointerLow`. The engine still performs the normal camera selection before applying the gate. |
| `caster-facing` | Effect 0. Set `resetCasterYaw` to `true` to clear the source facing for the supported single-recipient action marker or yaw value. |
| `texture-routes` | Effect 310. Supply `textureRoutes` with one to sixteen distinct selectors, each naming a supported `texture` and one or more of `element`, `statusAttack`, `command` or `battleStatusLow`. The selected action must match exactly one selector. |
| `sprite-radius` | Effect 310. `spriteRadius.statusAttack` selects the exact action byte and `spriteRadius.radius` from 1 to 4096 supplies the sparkle radius. |
| `status-sound` | Effect 310. Set `sound` to `300018` to use that sound when the signed action status byte is below −2. |
| `custom-fan-timing` | Effect 310. Set `resetCustomFanAge` to `true` to hold the final fan at the start of its fade for custom variants. |
| `custom-fan-basis` | Effect 310. Set `retainCustomFanBasis` to `true` to keep the basis already present in the temporary fan bank. If the saved bytes are unknown, the engine uses the ordinary facing. |
| `custom-animation-keys` | Effect 310. Set `suppressCustomAnimationKey` to `true` to clear the supported scale key and node selection for custom variants. |

For the three custom animation operations, the current action must supply an element byte other than 128. Older saves without a recorded action selector use the ordinary presentation. The already selected initializer, camera and geometry resources remain part of the active effect state.
