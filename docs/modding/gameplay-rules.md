# Native gameplay and startup rules

See [Combat formulas and named damage types](combat-formulas.md), [Duel and Boost](duel-and-boost.md) and [Barrier charges](battle-barrier-charges.md) for additional battle rules.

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
| `ConsumeReflectOnBounce` | Set to 1 to consume Reflect as soon as an eligible contact produces a reflection. This includes permanent Reflect. |
| `UseSummonItemPowerForGuardianRecovery` | Set to 1 to use the invoking item’s power as a percentage of maximum HP for each GF assigned to the surviving recipient of a recovery summon. |
| `DrawBonus` | Whole units 0–100 added by the supported Draw calculation |
| `ApMultiplier`, `ExperienceMultiplier`, `GuardianExperienceMultiplier` | Whole multipliers 0–100 for their respective rewards |
| `UnlimitedMagic`, `UnrestrictedScanRotation` | 0 or 1 |
| `MaximumDamage` | Whole units 0–100,000. The default 9,999 preserves each action's native cap |
| `RareItemFirst`, `RareItemSecond`, `RareItemThird`, `RareItemFourth` | Percentages with a combined total of 100. Declare all four together. See the [bundled Rare Item Fix](../../Mods/Memoria/Rare%20Item%20Fix/gameplay/rules.json) for a distribution of 128, 79, 25 and 24 outcomes out of 256. |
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

## Battle result text and resistance

`AngeloSearchSuccessText` selects the byte-sized miscellaneous kernel text ordinal used after a successful item delivery from Angelo Search. The original slot is 64. Use an ordinal that exists in the selected kernel. Inventory and repeated reward handling retain their own messages and rules.

`DeathResistanceGuardianForce` and `DeathResistanceBonus` specify a GF ID from 0 to 15 and a byte-sized addend. Assigning that GF to a native battle-party member increases the recipient's Death resistance in the contact calculation. The native immunity gate and random admission read the adjusted byte. Other statuses and the displayed junction values retain their own rules.

## Battle experience distribution

The following `tuning` entries compose independently. A compatibility companion using any of them declares `native-experience-distribution-v1` in its required capabilities.

| Setting | Effect |
| --- | --- |
| `IndividualBattleExperience` | Set to 1 to scale each fighter's shared EXP by the fighter's own level at defeat or at escape settlement. Finishing EXP is separate. |
| `ReserveExperienceDivisor` | Set an integer from 1 through 60,000 as the reserve EXP divisor. Recruited reserves outside the active party receive the average-level shared pool divided by this value, rounded down, during ordinary battles. KO, Petrify, the level cap, dream sequences and suppressed active shared EXP affect eligibility. Reserves have no finishing EXP, and the battle results display their awards and level gains. |
| `GuardianExperienceBelowOwnerLevel` | Set to 1 to divide shared GF EXP among the owner's living junctioned GFs below the owner's pre-award level. Other junctioned GFs lose shared and finishing EXP. Eligible owners' GFs receive AP even when KO. |

## Counted field item transfers

Set `CountFieldItemTransfers` to 1 in `gameplay/rules.json`. The field `ADDITEM` instruction reads the full item ID and the signed low byte of quantity, then adds or withdraws from the current inventory. Result register 0 contains the actual nonnegative change. IDs outside 1-255, absent withdrawals and additions with no available capacity return zero. An emptied slot becomes available without changing the order of the remaining slots. A compatibility companion using this setting declares `native-counted-field-items-v1`.

## Native battle presentation rate

Use `tables/battle-presentation-rate.json` with `schemaVersion` 1 and `hostRate` 30. The battle host draws models and stages at 30 Hz and advances the common gameplay logic at 15 Hz. The package can also supply separate stage motion operands through the table below. A companion mounting this rate table declares `native-battle-presentation-30hz-v1`.

## Native battle stage motion

Use `tables/battle-stage-motion.json` with `schemaVersion` 1 and a `motion` object. The object supplies `skyRotationShift`, `textureFrameShift`, `shakePhaseBit`, `pulseAngleStep`, `colorTransitionTicks`, `colorTransitionShift`, `windDurationUnit`, `windCameraAngleStep`, `vertexSineScale` and `vertexBias`. The limits preserve native texture counts, angle arithmetic and fixed-point color endpoints. The stage host uses these values per callback. Battle presentation cadence can be selected independently. A companion mounting this table declares `native-battle-stage-motion-v1`.

## Shared experience on enemy defeat

Set `sharedExperienceOnDefeat` in `gameplay/rules.json` with one `battleStatus` bit and a `multiplier` from 2 through 16. For example, `{"schemaVersion":1,"sharedExperienceOnDefeat":{"battleStatus":536870912,"multiplier":4}}` uses the fourth multiple for the selected battle status. An eligible defeat updates the unsigned 16-bit base shared by live enemies using the same model resource. Later defeats and escape experience use the updated base until that resource is released. Each earlier defeat keeps the base observed at its own defeat. Personal killer and GF kill experience, AP, Card and Devour keep their existing rules.

## Multi-item commands

Set `MultiItemCommand` to an equipped native command ID to offer Single and Double item selection. Each selection keeps its own item and target. Double reserves both items when submitted and resolves them as separate ordinary Item actions, with battle reactions between them. Cancelling an unfinished pick releases its reservation. Junction data and learned GF abilities determine which actors can use the configured command.

Set `PresentTargetlessActionFailure` to 1 to play the caster's failed-action sequence when a queued action reaches execution with no target for any cast. The action produces no contact or message. Each split item has an independent reservation and target. A failed pick returns its own item. A spell group charges only casts that reached execution. Compatibility packages can require `native-targetless-action-failure-v1`.

The `native-duel-sparse-links-v1` capability identifies engines that omit empty successor entries from both manual and automatic Duel selections while preserving valid links to move zero.

A `gameplay/status-timing.json` rule can block incoming battle statuses by enemy model. Set `enemyStatusProtection.battleStatusMask` to the affected bits. Set `exceptModelsPath` and `exceptModelsSha256` to a CSV in the same package containing decimal enemy model IDs, one per line. Blank lines and comments starting with `#` are accepted. Listed enemies follow the regular status rules. All other enemies reject the specified statuses after the ordinary resistance roll. Cures and existing statuses keep their normal behavior. When several mods declare protection for the same status, the higher-priority mod supplies that status's table. The compatibility capability is `native-enemy-status-protection-v1`.

A compatibility companion declaring this setting requires `native-battle-multi-item-v1`. Its ability fingerprint changes only for GF abilities that bind the configured command.

## Minor revival

`BattleMinorRevivalDivisor`, `FieldMagicRevivalDivisor` and `FieldItemRevivalDivisor` are independent tuning values from 1 to 16. The original amount is maximum HP divided by eight. The battle rule preserves the one-HP minimum and the Med Data quarter formula for qualifying items. The field rules cover partial Life and Phoenix Down recovery of characters. Full revival, field GF items and stock usage keep their separate native rules.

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
| `quantity` | `numerator` 1–16 and `divisor` 1–256 scale the signed native battle Draw input, truncating toward zero. `maximum` is 1–100. `subtractSlotResistance` enables subtraction of the enemy Draw slot's resistance after division. With subtraction enabled, optional `subtractSlotResistanceBeforeDivision: true` moves the subtraction to the signed input before scaling. It defaults to `false`. The selected spell's Draw resistance always applies. Optional `assignedGuardianForce` (0–15) adds `assignedGuardianForceBonus` (−100 to 100) to the input when that GF is assigned. |
| `cast` | Multiply signed Draw Cast damage or healing by `(byte & randomMask) + randomBias`, then divide by `divisor` (1–256), truncating toward zero. Mask and bias each range from 0 to 255. By default the scale consumes one random byte even with a zero mask. Setting `consumeRandom` to false requires a zero mask and skips this draw. |
| `capStatJunctionStockAtLevel` | Limits projected stock for HP, Strength, Vitality, Magic, Spirit, Speed and Luck to the character’s level. A full-stock threshold is applied before the level limit. The direct Hit, Evasion, elemental and status bonuses use their normal quantities. Evasion still inherits part of Speed. |
| `junctionFullStockAt` | A threshold from 1–100. Junction stats read the full-strength projection at or above this threshold. Actual stock is retained. |
| `requireBattleMagicForSpell` | Require the caster's nonzero battle Magic to meet the stocked spell's kernel Draw resistance. |
| `requireFieldMagicForSpell` | Require the field caster's projected Magic to meet the stocked spell's kernel Draw resistance. |
| `stockPreservingPassiveMask` | Select one bit of the native 24-bit character ability flag set. An equipped matching passive preserves the character's spell stock when casting in battle or receiving an enemy Draw debit. Optional per-battle Magic tickets still apply. |

```json
{
  "schemaVersion": 1,
  "quantity": { "numerator": 1, "divisor": 4, "maximum": 16, "subtractSlotResistance": true },
  "cast": { "randomMask": 0, "randomBias": 138, "divisor": 150, "consumeRandom": false },
  "junctionFullStockAt": 95
}
```

This example applies a fixed 138/150 scale after the spell formula. Draw quantity, the spell’s own [damage variance](native-action-and-table-rules.md), and casts from stock retain their usual rolls. The same scale applies to previews and guest Draw Cast contacts. A battle retains its selected rule on resume. Exact-profile adapters that omit the scale roll declare `native-battle-draw-fixed-roll-v1` alongside `native-battle-draw-v1`.

## Battle status and clock timing

Use `gameplay/status-timing.json` with `schemaVersion` 1. Each rule has an independent owner in catalog precedence. Existing battle continuations retain their configured policy and prepared integer timers.

| Rule | Values and scope |
|---|---|
| `fatigue` | `commands` lists the native contact command IDs, including the resolved command for a triggered gunblade strike. An eligible final physical or magical status contact sets Curse on the original party attacker if their Curse bit is clear. The timer is twice `(battleSpeed + 4) × durationScale`. A duration scale is 1–50. The optional `assignedGuardianForce` (0–15) uses `assignedGuardianForceDurationScale` instead when assigned to the attacker. Each optional exemption selects a `command`, optionally restricted to an `actionId` and a physical or magical contact by `physical`. Set `clearExisting` to `true` to clear active Curse while preserving its timer. |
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

Use `native-effect-program-alias-v1` to assign a different initializer texture to a new effect ID while retaining an installed program. Name the document `<effect>-native-program-alias.json`. Set `operation` to `native-program-alias`, `sourceEffect` to Blizzard (144), Blizzara (103), or Blizzaga (104), and `texture` to a `magNNN.tim` filename supplied under `direct/magic/`. The target `effect` must be empty in the installed executable. The replacement is one indexed TIM with the same pixel mode and VRAM rectangles as the source initializer. The source effect, callbacks, sound, camera and initializer publication address retain their original bindings.

A `healing-program-alias` in the same file format preserves an installed Cure, Potion, Cura or Curaga renderer and uses a compatible indexed TIM from `direct/magic/`. Declare the additional capability `native-healing-program-alias-v1` and set `cameraDurationMultiplier` to an integer from 1 to 4. It changes keyframe durations while preserving the original camera control stream. Cura can optionally select an authenticated horizontal aura vertex layout using `auraProgramSha256`. Supply `FujinEffects/effect_NNN.fxprog` for the target effect. Only the matching `layouts.aura` data field is used, and it must retain the installed mesh topology and packet groups. Cure and Potion aliases can also override `ringTuning` for ring size and motion, ground glow, and sparkle, mote, and glint spawn and motion settings. `secondaryRingTick` starts a second ring at a chosen emitter tick while the primary ring retains the actor overlay and release. It adds no healing contact.

A `cannon-smoke-alias` in the same file format uses the installed Cannon Blow trajectory and contact timing with a canister, trail, and smoke cloud. Declare `native-cannon-smoke-alias-v1`, set the camera duration multiplier and supply a compatible indexed TIM. The `smoke` object selects its palette row, hold and fade timing, and settings for the bounded `cloud`, `canister` and `trail` producers.

An `ice-wind-alias` declares `native-ice-wind-alias-v1` and uses the installed Ice Breath program and indexed TIM. Its `cameraProgramSha256` authenticates the selected effect program document, which supplies the camera data. The `iceWind` object specifies the timing, target bone, and settings for the cloud, crystals, and ground trail. A selected Vorbis file at `sfx/battle_<sample>.ogg` can replace that effect's one-shot sound while retaining its native routing and allocation. The sample number follows the native sound mapping. The encoded file limit is 256 KiB and decoded playback must be shorter than 15 seconds.

Use `native-cinematic-program-alias-v1` for a supported original cinematic program with two initializer files and no streamed continuation. Name the document `<effect>-cinematic-program-alias.json`. Set `sourceEffect` to the installed cinematic program ID and `initializerStem` to the shared `magNNN_b` stem. Supply both `.00` and `.01` members under `direct/magic/`. The target `effect` must be empty, and the source program must use the normal action-contact owner. The new effect keeps its own action ID and selected asset pair while the installed source supplies its renderer and initializer destinations.

Use `entity-shatter` when a presentation rule requests an independent resident-model shatter on an actor. Declare `native-entity-shatter-v1` with the effect presentation mount. Supply `shatter.model`, `scale`, `turn` and `wholeTicks` for the intact model. Supply `speed`, `speedRandom`, `rise`, `gravity`, `spin`, `life` and `fadeAfter` for its polygon fragments. Set `sound` and `breakSound` to an effect sound ID or `null`. Set `burstTicks` to zero to disable the burst, or use `burstModel`, `burstScale` and `burstTicks` to define it. The shatter uses an independent visual random stream and advances at the logic rate.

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

## Damage preparation and percentage damage

Use one JSON file per stage under `tables/damage-preparation/` with `schemaVersion` 1. The first active package owns each stage and, where specified, each attack type independently.

| `stage` | Parameters |
|---|---|
| `percentage-immunity` | `bypass` set to `true` lets all three percentage formulas through the original formula-specific immunity flag. |
| `enemy-maximum-hp` | `attackType` 7 or 8 and a single-bit `casterSavedStatus` WORD mask. An enemy caster with the bit uses the recipient’s maximum HP instead of its current HP. |
| `enemy-resistance` | `attackType` 7, 8 or 20 and a `resistance` array of up to sixteen distinct single-bit `savedStatus` masks. Each `shift` ranges from 1 to 15. All matching enemy recipient masks apply signed right shifts after the percentage division. |
| `magic-weapon-power`, `item-weapon-power` | Up to sixteen `weaponPower` entries. Each selects an exact `basePower` byte plus equipped `weapon.character` and `weapon.weapon` IDs. The first match adds `addPower` to the formula input. Magic and item records have separate stages. |
| `guardian-magic` | Up to sixteen `guardianMagic` entries for original party members. Select the assigned `guardianForce` (0–15) and exact `basePower` byte. Apply `addPower`, `battleStatusLow` or `statusAttack` in array order before the magic weapon stage. `battleStatusLow` replaces only the low status byte. |

Percentage damage uses the prepared power times the selected HP divided by sixteen for attack types 7 and 8. Attack type 20 uses summon level times maximum HP divided by `100 + powerModifier - levelModifier`. Multiplication, truncation and signed resistance shifts precede the existing formula's shared mitigation and damage commitment.

| Additional `stage` | Parameters |
|---|---|
| `magic-dispatch` | Set `magicDispatch.drainSpiritGuardianForce` to ignore the target's Spirit when the original party caster has that Guardian Force and the action drains HP. `petrifyReplacementGuardianForce` selects the caster who replaces an eligible Petrify action's low saved-status byte and writes `replacementBattleStatusByte` into the second battle-status byte. |
| `missing-hp-magic` | `missingHpMagic.power` selects the ordinary magic formula input before its late weapon power edit. The amount is the caster's missing HP plus `partyBonus` for party members. A matching `equipped` selector adds `equippedBonus`. The original random roll is consumed. |
| `magic-base-scale` | `magicBaseScale` applies `multiplier` then `rightShift` when `requiredBattleStatus` is active and `excludingBattleStatus` is clear. `replaceEnemyHalf` bypasses the original native enemy half. A caster with the assigned `guardianForce` whose `command` and `elementMask` match applies `guardianMultiplier` afterward. |
| `zombie-magic` | `zombieMagic.elementMask` chooses the native magic elements that use `defense` on Zombies. `skipElementBattleStatus` separately skips the element step after native mitigation and applies `additionalShift`. |
| `death-magic-weapon` | `deathMagicWeapon.equipped` selects the weapon and character. `power` replaces the ordinary magic formula input for eligible Death contacts and `addChance` adds to the unsigned status chance byte with wrapping. |
| `curative-shell` | `ignoreCurativeShell` set to `true` skips the curative magic Shell step for types 3 and 21. |
| `percentage-healing-weapons` | `percentageHealingWeapons` lists up to sixteen `weapon`, `basePower` and `addPower` combinations for percentage-based treatment, type 32. The hit and status rolls retain their native order. |

| Special `stage` | Parameters |
|---|---|
| `elapsed-magic-weapon` | `elapsedMagicWeapon` selects the `equipped` character and weapon and exact input `power`. Apply `multiplier` then `rightShift` to the elapsed-counter damage, and cap it at `maximum` before ordinary mitigation. |
| `level-matched-magic` | `levelMatchedMagic` selects `command` and `statusAttack`. When the current levels match, index `multipliers` by the saved weapon of `savedCharacterRecord` minus `firstWeapon`. Unlisted weapons retain the normal amount. |
| `fixed-summon-multiplier` | `fixedSummonMultiplier` scales the original type 29 thousand-point units after division and before the damage cap. |
| `level-change-immunity` | `ignoreLevelChangeImmunity` set to `true` skips the native immunity flag for level change. The hit roll, rebinding checks and change still use the ordinary battle owner. |
| `level-change-text` | `suppressLevelChangeText` set to `true` suppresses the successful level change message. |

### Common-card protection

Set `ProtectedCommonCardMaximumId` to an ID from 0 to 76 in the `tuning` array to reserve the final copy of owned common cards from ID 0 through that ID. Card Mod uses the spendable count for recipe admission and batch limits, including when a separate rule waives its debit. Triple Triad applies the floor to losses after a match. Ranked transfers consider the next eligible card, and Direct exchanges account for copies gained in the same exchange. Entering a match captures the active rule for that deal. Compatibility companions using this operation declare `native-card-protection-v1` in their required capabilities.

### Triple Triad turn clock

Set `UseTripleTriadTurnClock` to 1 in the `tuning` array to give `CARDGAME` an optional human turn clock. Before `CARDGAME`, set event WORD 1020 to the starting seconds and BYTE 1022 to the increment earned after a placement finishes. The instruction consumes both values, including when the player's deck is too small to play. A zero starting value keeps the match untimed.

The clock runs on the human player's turn and carries through standalone saves. It resets for a new round of Sudden Death. The display rounds positive seconds up and gives one more second at zero before awarding the other side the round. The active trade rule then uses that outcome and the board's actual card ownership. Compatibility companions using this operation declare `native-triple-triad-turn-clock-v1`.

To supply the text for a timed rules prompt, include the 29-row `direct/exe/card_texts.msd` table. Row 26 supplies the clock label and row 27 supplies the increment unit. The prompt appends the starting seconds and adds the increment only when nonzero. The text overlay applies to these two clock rows.

### Triple Triad Random levels

Set `UseTripleTriadRandomLevel` to 1 in the `tuning` array to change deals with the native Random rule. The opponent draws common cards first. The same saved card RNG then rolls one of the opponent's common levels, and the player selects their own hand. The allowed levels start at the rolled level and extend through lower levels until they can supply the full hand. The selection becomes unrestricted if those levels cannot supply enough copies. Automatic redraws are available only with the ordinary random-hand rule. Compatibility companions using the level-based operation declare `native-triple-triad-random-level-v1`.

### Limit rolls per ATB cycle

Set `ForceLimitOncePerTurn` to 1 in the `tuning` array to enable the existing Limit once per turn rule. The first selection for each ready character records the crisis result, including zero, and subsequent selections use it until that character's ATB resets. This setting leaves the player's saved preference in place and applies to newly started battles. A compatibility companion using it declares `native-limit-turn-policy-v1` in its required capabilities.

### Return Damage routing

Set `UsePreMitigationReturnDamage` to 1 in the `tuning` array to change the amount recorded by Return Damage for the native physical and shared magic damage formulas. The contact reverses its rounded Vitality or Spirit scale using the effective defense and the selected formula base, then records that value before target mitigation. A successful recorded hit can contribute through elemental immunity or absorption. Each recorded credit saturates the participant's 16-bit total. Formulas without a recorded stage continue through the ordinary ledger. The returned share still uses the separate `returnDamageDivisor` rule.

Compatibility companions using this operation declare `native-return-damage-routing-v1`.

### Elemental Poison and signed elemental defense

Set `UsePoisonElementalAffinity` to `1` in the gameplay tuning rules to make periodic Poison use the target's Poison elemental defense. The tick keeps its existing random roll. Immunity gives zero damage and absorption restores HP. Compatibility companions declare `native-poison-elemental-affinity-v1`.

A native package can add `gameplay/elemental-defense.json` with `schemaVersion: 1`, a package-relative CSV `sourcePath`, and its `sourceSha256`. Compatibility companions declare and mount `native-elemental-defense-v1` and reference the selected CSV from the parent package. CSV rows contain an ID followed by eight semicolon-separated signed percentages, in Fire, Ice, Thunder, Earth, Poison, Wind, Water, Holy order. Use the numeric magic ID, `CH<id>` for a character, or `GF<id>@<level>` for a Guardian Force tier. Comments begin with `#`.

Each spell row replaces that spell's kernel Element Defense junction values. Spells without a row retain their kernel values. Characters contribute their assigned GFs' highest qualifying tiers and their own row. Auto-Junction scores signed spell values, and the menu shows weaknesses and absorption.

## Guardian Force Boost

Add `gameplay/guardian-boost.json` with `schemaVersion: 1`, a package-relative CSV `sourcePath`, and its `sourceSha256`. Compatibility companions declare and mount `native-guardian-boost-v1` and reference the verified CSV from the selected parent.

The CSV accepts `start`, `reset`, `max`, and `unused` followed by a semicolon and a percentage from 1 to 255. `show_base;1` displays the starting value before the first press. A safe press increases Boost by one, up to the cap. A red-window press resets it. The final damage uses `unused` if no press registered.

`tier;<threshold>;<safe percent>;<red percent>` scales a newly rolled phase at or above the given Boost threshold. The highest qualifying tier applies. Phase percentages range from 1 to 1,000. The optional `min_safe` and `min_x` each supply a minimum of 1 to 255 native timer steps for scaled phases. The original kernel still determines the delay before Boost opens and the total duration available to Boost.

## Random encounter enemy variants

Add `gameplay/battle-enemy-variants.json` with `schemaVersion: 1` and two source references, `rules` and `palettes`. Each uses a package-relative `path` and `sha256`. Compatibility companions declare and mount `native-battle-enemy-variants-v1` and reference the verified CSV and palette bank from the selected parent.

The rule samples each eligible species once per random encounter, using the active party's average Luck. The result is shared by all copies and retained across saves. The independent random stream leaves ordinary battle draws unchanged. Scripted and diagnostic starts retain their existing variants.

CSV comments begin with `#`. Use `can_be_shiny` and `no_shiny_encounter` followed by semicolon-separated canonical model or formation IDs. The chance fields are `chance_base`, `chance_per_luck`, and `chance_max`, each followed by a percent. `force;1` selects all eligible models in admitted encounters. `xp_percent`, `ap_percent`, `drop_rate_percent`, and `mug_rate_percent` use integer percentages. Optional `drop_weights` and `mug_weights` supply four nonnegative weights in order from common to rarest.

Version 1 palette banks use the four-byte `SHNY` signature, a little-endian 32-bit version and row count, then their rows. Each row contains a model ID and color count as unsigned 16-bit integers, a 32-bit FNV-1a digest of the original palette bytes, and the replacement color words. The palette applies to the enemy's installed TIM before native model relocation.

## Devour rules

Add `gameplay/devour.json` with `schemaVersion: 1`, a package-relative CSV `sourcePath`, and its `sourceSha256`. Compatibility companions declare and mount `native-devour-rules-v1` and reference the verified CSV from the selected parent. The rule adds Devour to Quistis's Blue Magic Limit menu, using the installed Devour action and its original enemy admission.

The CSV accepts these semicolon-separated rows. Comments begin with `#`.

- `devour;<model ID>;<item ID>;<quantity>[;<chance factor %>]` sets the chance multiplier and optional victory reward for an enemy model. Use item ID 0 to set a factor alone. The omitted factor is 100%.
- `chance;<parameter>;<percent>` accepts `gate`, `base`, `hp`, `crisis`, `min`, and `max`. The defaults are 50, 5, 35, 5, 2, and 60, respectively. If the file contains no chance rows, the game uses the existing Devour chance.
- `learn;<item ID>;<quantity>` sets the number of copies consumed from a single stack to learn the item’s Blue Magic. Other learning items consume one.
- `text;<message>` sets the insufficient-stock message. Include `{n}`, `{have}`, and `{item}` for the required quantity, the selected stack's quantity, and the installed item name.

### Conditional Limit menus, teaching and selectable spell levels

Schema version 2 uses the same descriptor and mount. Select each operation independently. A menu-only package can supply just `schemaVersion` and `limitMenu`, without a CSV. Teaching, level costs and reward changes use a verified table. For example, the following properties in the descriptor configure an actor's Blue Magic menu, successful Devour learning and an item cost per spell level.

```json
{
  "schemaVersion": 2,
  "sourcePath": "gameplay/limits.csv",
  "sourceSha256": "<SHA-256 of limits.csv>",
  "limitMenu": {
    "actorModel": 3,
    "branches": [
      { "command": 15, "condition": "learned" },
      { "command": 7 }
    ]
  },
  "teachingActorModel": 3,
  "levels": { "actorModel": 3, "maximum": 3 }
}
```

Actor model IDs run from 0 to 10. A menu applies to an actor who already has the Blue Magic Limit family. Provide one to four distinct branches. Command 15 opens learned spells. Other branches use the selected kernel's section 10 actions (7, 23–27 or 29–34) and ordinary targeting restrictions. Conditions are `always` (default), `learned` (at least one known Blue Magic spell) or `unlearned` (none). Unavailable branches remain visible and the first available branch starts selected. All branches use the same Limit opportunity.

```text
teach;22;4
learned;Learned {spell}
scan;Magic
ammo;4;130
overload;{L1}/{R1} Level {n}
overloadcolor;3;FF5038;FFD8C8
```

- `teach;<enemy model>;<spell>` uses the enemy model ID (0–239) and Blue Magic spell ID (0–15). Successful Devour by the configured actor learns the spell once. The actor can use it from the next turn. `learned` appends a message with the installed spell name and `scan` adds a type label of up to 20 encoded characters to matching enemies. The victory-only item reward is independent of learning.
- `ammo;<spell>;<item>` maps a spell to an inventory item (1–254). Opening the list resets the requested level to zero. Rotate left and right adjust it to a maximum of 1–3 as configured. The cursor clamps the request to stock for the current spell and previews the remaining quantity. At dispatch, the game checks stock again, spends one copy per level and uses the complete kernel parameter row for that level, including power, hit and statuses. Unmapped spells still use crisis level.
- `overload` labels the selector. It can include `{L1}`, `{R1}`, `{n}`, `{spell}`, `{item}` and `{have}`. `overloadcolor;<level>;<RRGGBB>[;<RRGGBB>]` supplies a solid color or a 600 ms pulse between colors for the label and selected count.
- `learn;<item>;0` disables learning through the field item. Supply `ammotext;<message>` with `{item}` to explain the item's remaining use.

The first enabled descriptor in catalog order supplies the complete rule set. Duplicate or malformed CSV rows fail preparation. A running battle retains the accepted settings and selected rows across save and restore. Omitted version 2 operations keep the corresponding installed behavior.


### Healing statistics

Set `healingStat` in `gameplay/rules.json` to replace the native type 3 healing amount. Supply `magicWeight` and `spiritWeight` as bytes with a positive sum, `powerScaleNumerator` and `powerScaleDivisor` as positive integers with numerator ≤ divisor ≤ 10,000, and `flatBonus` as an unsigned 16-bit value. The base amount is the integer quotient of power × (Magic × magicWeight + Spirit × spiritWeight) × numerator divided by divisor, plus the flat bonus. A type 3 spell with zero power still uses the flat bonus. Battle uses the existing variance roll after the base amount, and recovery previews use the same formula.

Set `useForZombieRevival` to true to use the weighted average of Magic and Spirit as the offensive stat when a battle revival targets a living Zombie. The existing hit, status and recovery rules still apply. Compatibility packages can require the `native-healing-stat-v1` capability to pin this operation.

### Escape and the Wait clock

The optional `escapeHealth` object in `gameplay/rules.json` supplies `difficultMinimum`, `standardMinimum` and `easyMinimum` as byte thresholds for base thresholds 16, 64 and 128 respectively. Each minimum must fit its base threshold. On each eligible escape roll the battle scales the threshold by the proportion of aggregate enemy HP lost and applies the matching minimum. Active knocked-out enemies contribute their maximum HP and zero current HP. A guaranteed escape and an empty HP pool keep the original threshold.

A `wait` object in `gameplay/status-timing.json` can set `forceWait` to apply its interaction rules regardless of the native Active/Wait preference. In a field or on the world map, opening Config sets the saved battle menu timing to Wait and locks that control while the rule is active. The separate Classic/Turn-based setting keeps its own behavior. With `pauseEscapeClock` enabled, a blocked interaction also stops the held escape timer. Roll attempts occur only when an advancing timer crosses its interval. Releasing either button clears the hold.

Set `showStatusDuringEffects` to true to keep status sprites and the Doom/Petrifying counters visible during combat effects. Model invisibility and explicit suppression by an effect still hide them.

The `statusDuration` rule accepts an optional fourteen-byte `enemyDurations` table in native battle-status order. Party timers use the selected kernel. The optional `savedStatuses` array starts a clock when an action successfully applies Blind (mask 8) or Silence (mask 16). Each entry specifies `mask`, `partyDuration` and `enemyDuration`. Starting statuses and direct AI bit assignments retain their existing lifetimes. To clear these statuses when recording party results, include their bits in `clearBattleExitSavedStatuses`.

### Equipped battle command variants

Use `tables/battle-command-variants.json` with `schemaVersion: 1` and a `variants` array. Every entry specifies a distinct native `command` byte, its `actionId`, and a `kind`. A compatibility package mounts this document as `native-battle-command-variants-v1`. To add or override a single slot independently, place the same document under `tables/battle-command-variants/<command>.json` with exactly one matching entry. Slot-specific entries take precedence over the aggregate document.

- `Theft` attaches Mug's theft attempt to an additional action with type zero and no element or statuses. Its selected kernel record still supplies its targeting and reaction, and the action retains its own command identity.
- `WeaponAttack` uses the selected character weapon in an additional command slot. Supply a model `sequence` between 1 and 31, `damagePercent` from 0 to 1,000, and signed `hitAdjustment` from −255 to 255. Hit is clamped before the ordinary accuracy decision. A gunblade uses the existing trigger and its accuracy rules.
- `RepeatedWeaponAttack` uses command 1/action 0. Supply a model `sequence` between 1 and 31 and the namespaced `requiredAbility` of an equipped character ability extension. If the current model has the sequence, Attack publishes two weapon strikes. A gunblade uses the two timing decisions authored by that sequence.
- `RearFacing` uses an additional action with a zero-power physical formula, the rear-facing status bit and its status-only contact flags. Supply a `rearFacing` object with `resistancePercent`, `immuneAlwaysResists`, `freezePercent`, and `delayReadyTurn`. Confuse defense sets the resistance chance. The freeze consumes the configured percentage of a full gauge in native ATB units and can hold queued ordinary turns while reactions proceed. Physical attacks clear the direction through their ordinary contact rules, and enemies turn forward when their turn script runs. Compatibility packages using this variant require `native-rear-facing-commands-v1`.

### Defensive barriers and summon recovery timing

A package can select a defensive status mesh with a schema version 1 document under `tables/battle-status-barriers/`. The `barrier` object selects `battleStatusBit`, `modelStatusBit`, `impactResource` (38–40), `meshVariant` (0–2), `scale` and a 12-bit `rotationStep`. An optional `impactEffect` requests a selected entity-shatter program. Each barrier owns a distinct battle status and defensive impact. A model bit already mapped to a different status produces a diagnostic.

For the Moogle Dance presentation, a `summon-recovery-timing` effect policy for effect 96 accepts a `summonRecoveryTiming` object. Supply `holdTicks`, `musicRecoveryStep`, `cameraSegment`, `cameraSpeedLimit`, `stageRecoveryStep` and `enemyRecoveryStep`. The speed limit applies only to the zero-based camera segment selected by the package. Music gain uses 127 for full volume and the fade scales use 4096 for full intensity.

### Battle model tables

A native package or selected Junction folder can provide the two FFNx binary tables in its `exe/` directory. `battle_actor_sounds.bin` contains exactly 216 rows of seven little-endian unsigned 32-bit world sound IDs. For a monster, the row is its DAT number plus 16. `battle_scan_cameras.bin` contains exactly 262 camera profiles of 16 bytes each. The two Scan presentations share these profiles. The first 160 rows use the ordinary model identity, the next six describe alternate original forms and the remaining rows use the monster DAT number plus 22. Each file independently replaces its entire table.
