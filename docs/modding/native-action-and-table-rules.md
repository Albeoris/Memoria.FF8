# Native action and table rules

These files belong in a native mod with a `mod.json` descriptor. They also serve as typed payloads for reviewed compatibility companions. The engine resolves action, weapon and table identities against the selected game resources.

## Fixed slot pairs in enemy AI

The native battle AI `TARGET` instruction (opcode `0x04`) accepts selectors 228 through 248. They enumerate the 21 pairs of distinct physical slots in order, starting with (0, 1), (0, 2), through (0, 6), then (1, 2) through (1, 6), ending with (5, 6). Slots 0–2 belong to the party and slots 3–6 to enemies. For example, operand 229 requests slots 0 and 2, producing target mask `0x05` for the following action. The action applies its usual target eligibility and replacement rules. If replacement shifts the pair's mask, every occupied physical slot in the resulting mask can receive the action. Vacant positions and bits outside the seven slots produce no contact. An empty result finishes without a hit. AI conditions and target filters retain their own operand meanings.

A compatibility manifest can require `native-battle-ai-slot-pairs-v1` when its selected enemy scripts use these operands.

## Automatic command selection

Place a rule at `gameplay/command-selection.json`.

```json
{
  "schemaVersion": 1,
  "exclude": [
    { "status": "Confuse", "command": "Magic" }
  ]
}
```

An exclusion applies when the actor has the selected native status and the automatic Confusion picker considers the command. Supported command values are `Magic` and `Item`. The picker continues through the remaining equipped slots with its ordinary targeting rules.

## Weapon-based Angel Wing

In `gameplay/angel-wing.json`, use `weaponPolicy` for weighted spell selection. Each table maps an installed weapon ID to an ordered array of distinct spell IDs and positive integer weights. Weights must total 256 for each weapon.

```json
{
  "schemaVersion": 1,
  "weaponPolicy": {
    "tables": [
      { "weaponId": 5, "spells": [{ "spellId": 1, "weight": 96 }, { "spellId": 2, "weight": 160 }] }
    ]
  }
}
```

Angel Wing becomes available with a weapon covered by the rule. The game selects one spell with a random byte and applies the installed spell's targeting flags. The cumulative interval boundaries follow the document order. The spell spends no Magic stock.

## Post-action HP cost

Place a rule at `gameplay/post-action-hp-costs.json`. Set `command` and `actionId` to an installed native action's IDs. Each pair can own one cost.

```json
{
  "schemaVersion": 1,
  "costs": [
    { "command": 2, "actionId": 1, "maximumHpDivisor": 5, "numerator": 3, "denominator": 4 }
  ]
}
```

On successful completion, the player caster pays the cost once, including when several targets receive the action. The calculation first divides maximum HP by `maximumHpDivisor`, then multiplies by `numerator` and divides by `denominator`. Each division truncates. The debit can knock out the caster. An action cancelled before execution incurs no cost.

## Battle damage rules

Place formula bindings at `tables/action-formulas.json`. A binding can use an empty damage dispatch slot (30 or 31) or an extension type from 37 through 255. The selected kernel supplies the base power, element, targeting, presentation and status masks. Bindings from active packages compose by attack type. The higher-priority package supplies the binding when two packages select the same type.

```json
{
  "schemaVersion": 1,
  "formulas": [{ "attackType": 37, "damage": "Magic", "statuses": "Remove" }]
}
```

The example uses the ordinary magic damage calculation and removes the selected statuses after mitigation on the final hit, preserving permanent effects. Select `"statuses": "Apply"` for ordinary offensive magic status handling. A formula may include `"targetMissingHpPower": { "maximumBonus": 18, "missingPercentForMaximum": 90 }`. Each contact adds an integer bonus proportional to the recipient's missing HP, reaching the maximum at the configured percentage. With base power 22 a recipient at 55 percent HP gives power 31. Exact-profile adapters using the target HP curve declare the `native-target-missing-hp-power-v1` capability.

Set `maximum` in `tables/primary-damage-limit.json` to an integer from 1 through 65535. This value sets the upper limit on the native primary contact amount. Secondary drain keeps its own limit.

Place separate stage documents in `tables/damage-stages/`. Each uses `schemaVersion: 1` with a `stage` and an integer `value`. Supply `multiplier` for the stages that list it below.

| Stage | Value |
| --- | --- |
| `AverageElementDefense` | When 1, take the integer mean of the resistances to all elements of an attack, including any per-element Zombie modifiers. The default 0 uses the first selected element. |
| `DamageVarianceRadius` | Integer radius from 0 through 127. Gunblade, magic, GF, both physical paths and curative magic use the numerator `256 - radius + byte % (2 × radius + 1)` over 256. The default radius of 16 gives 240–272. A radius of 10 gives 246–266. Even radius 0 consumes the usual variance byte. |
| `PhysicalDefenseBase` | Integer from 255 through 511. The common physical and gunblade damage paths subtract the target's Vitality from this value. Default 265. |
| `MagicDefenseBase` | Integer from 255 through 511. Common magic damage subtracts the target's Spirit from this value. Default 265. |
| `MagicDoublesCasterStat` | Use twice the caster's Magic in the common magic factor (1), or Magic plus action power (0, default). The subsequent multiplication by power still applies. |
| `HalveEnemyMagicDamage` | Apply the normal difficulty's enemy magic reduction (1, default) or skip it (0). |
| `MagicPowerShift` | `7` or `8` for the right shift after multiplying base magic damage by power, before applying variance. |
| `ShellScale` | Right shift `1` with multiplier `1`, or shift `2` with multiplier `1` through `3`. The shift runs first. |
| `ProtectScale` | The same operands for physical mitigation. |
| `ProtectCharges`, `ShellCharges`, `ReflectCharges` | Independent [barrier charge limits](battle-barrier-charges.md) from 1 through 255. Zero gives unlimited uses. |
| `Vit0SpiritShift` | Right shift `0` through `8` on the target's Spirit input to the magic damage calculation while Vit 0 is active. |
| `DarksideMultiplier` | Multiplier `1` through `4` on the original Darkside command routes. |
| `GuardianCurePower` | Add `value` from 1 through 32 to nonzero ordinary Cure formula power while the caster has the specified `guardianForce` (0 through 15) assigned in an original party slot. Distinct Guardian Force IDs can contribute independently. |
| `PhysicalAuraPowerPercent` | Scale the ordinary physical formula's integer power term by `value` percent from 100 through 200 before applying variance. Applies to a caster with Aura in an original party slot. |
| `SharedPhysicalAuraRandomBase` | Set the variance base from 240 through 511 for a party caster with Aura on the shared physical formula. This overrides the lower bound from `DamageVarianceRadius` and retains its modulus. The default is 240 plus the sampled byte modulo 33. |
| `KamikazeMaxHpMultiplier` | Set the maximum-HP damage multiplier from 1 through 5 for attack type 18. |
| `GunbladeSharedPhysical` | Use the shared physical hit and critical rolls for a gunblade contact. `value` from 1 through 8 supplies the timing base. `multiplier` from 256 through 512 supplies the critical multiplier in units of 1/256 for the corresponding native commands. |
| `LegacyGunbladeVitalityShift` | Apply an integer right shift from 0 through 8 to the target's Vitality when Vit 0 is active and the original gunblade formula is selected. |
| `LegacyGunbladeTimingBase` | Set a timing base from 1 through 8 for the original gunblade formula. The default is 2. |

The two legacy gunblade operands apply when the shared gunblade rule is absent. Each has its own package setting. Entering the shared formula uses its own timing base and the ordinary Vit 0 owner.

The highest-priority contribution for each stage wins. The selected variance applies to ordinary Cure and to the [healing stat formula](gameplay-rules.md), including battle previews. A battle retains its selected stage on resume. Exact-profile adapters using `DamageVarianceRadius` declare `native-battle-damage-variance-v1` and mount the document through `native-battle-damage-stages-v1`.

The shared gunblade formula also checks the retained Shot and Devour selector. A selector above 19 uses the physical target slot index as base damage and skips the damage variance roll. Normal hit, critical and mitigation processing still applies.

## Weapon damage rules

Place formula rules in `tables/weapon-damage/`. A document uses `schemaVersion: 1` and supplies one array under `rules`.

- `ignorePhysicalZombieMitigation` takes `character` and `weapon` selectors. Matching equipment skips the native physical damage reduction against a target with Zombie.
- `magicBasePower` applies to the ordinary magic formula, including revival cast against a Zombie. Each rule supplies an `equipped` selector and `addPower`. Conditions can select `command`, `exceptCommand`, an exact `element` mask, a nonzero mask with `requiresElement`, and inclusive `minimumPower` and `maximumPower` on the original power. An optional `statusChance` changes the chance byte for that hit.
- `triggerPower` applies during gunblade contact preparation. Each rule supplies an `equipped` selector, a native trigger `command`, its original `basePower`, and the `resultPower`. Accepted commands are 243, 248, 251 and 253.
- `physicalBasePower` adds `addPower` to the ordinary physical formula. A rule can check `command`, the original `contactClass`, `targetEnemyType` and `requiredTargetBattleStatus`. Supported enemy types are `Demon`, `Beast`, `Dragon`, `Mechanical` and `Humanoid`. The original weapon or Shot row provides the class byte.
- `physicalTriggerPower` adds power to the gunblade damage stage after any trigger power replacement. Select one supported trigger `command`. Target type and status conditions use the same schema as the ordinary physical stage.
- `weaponSetupPower` applies during ordinary Attack and the native weapon dispatch of commands 12 and 28 for an occupied original party member. Select either an exact saved `equipped` character and weapon or a native `model`. Supply `criticalHpPower`, `equalLevelPower`, or a `statusPower` object with one `battleStatus` bit and `addPower`. A `partyKoPower` object supplies `perMember` and `maximumOtherModel` for the two higher original party slots. The first slot has no model gate. Vacated physical slots retain their known KO state. `attackTypeFromWeapon` reads the installed type-10 formula from the selected weapon index while preserving the original weapon's power and the setup's additions. This redirect uses retained Shot, Devour and gunblade inputs as required by the active formula.

Character selectors use native character IDs 0 through 10. Weapon selectors use native weapon IDs 0 through 255. An explicit `weapon: null` matches any equipped weapon on the selected character, including a guest's fixed loadout. Each document can contain up to 32 distinct rules. Disjoint selectors from different packages remain available. On a hit where more than one rule matches, package precedence applies first, followed by entry order within the document.

## Native particle scripts

`tables/effect-scripts/301.json` accepts `schemaVersion: 1`, `effect: 301`, and `restartOnEntry: true`. It restarts the script cursor each time the original effect enters. Set `restartOnEntry: false` to retain the original cursor across occurrences.

## Native tables

Each document uses `schemaVersion: 1`.

- `tables/scan-text.json` supplies `descriptions` entries with `id` and `text`. IDs range from 0 to 159 and select the native Scan description slots.
- `tables/triple-triad-definitions.json` supplies `cards` entries with `id` and some of `top`, `bottom`, `left`, `right` or `element`. Card IDs range from 0 to 109. Side ranks range from 1 to 10. The optional elemental name is `None`, `Fire`, `Ice`, `Thunder`, `Earth`, `Poison`, `Wind`, `Water` or `Holy`. The menu and match read the same selected definitions.
- `tables/triple-triad-text.json` supplies `names` entries for any card ID and `descriptions` entries for card IDs 0 through 76. Each entry supplies `id` and `text`.
- `tables/seed-salary.json` supplies `salaries` entries with `rank` and `gil`. Ranks range from 0 to 31. Salary amounts use multiples of ten Gil through 655,350.

Active packages can edit different entries in the same table. A card side or element, card name, card description, Scan description, or salary rank uses the highest-priority package that edits that entry. Other edits remain active.

For example, the following salary document changes the rank-four payment.

```json
{
  "schemaVersion": 1,
  "salaries": [{ "rank": 4, "gil": 5000 }]
}
```

## Native menu rules

Use `tables/menu-rules.json` to select one or more independent operations.

```json
{
  "schemaVersion": 1,
  "seeDExamLevelDivisor": 3,
  "seeDRankPointCap": 3155,
  "weaponRemodelPriceMultiplier": 21,
  "callShops": [{ "id": 12, "dreamWorld": false }]
}
```

- `seeDExamLevelDivisor` divides Squall's level, rounding down, to determine the highest eligible new test. Rank A bypasses the requirement. Completed tests remain available for review.
- `seeDRankPointCap` sets the point ceiling within rank A, from 3,100 through 3,199. It applies to field awards and field and world salary callbacks.
- `wideWeaponRemodelPrice: true` reads unsigned big-endian price units from bytes 2 and 3 of each weapon recipe. Without this setting, only byte 3 supplies the price. Visibility and purchase eligibility use the full required funds. The quote and debit include the applicable shop discount.
- `arrangeExtendedBattleItems: true` adds **Item → Battle order** for the extended inventory. The first explicit setting in package priority order wins. The default is off. Swap rows across four-item pages to set the order for Item and W-Item. The editor includes zero stock so that a future pickup can keep its place. Battle lists show only owned, usable items. The save retains the relative order of IDs 1–32 and absolute positions for defined IDs 199–214. Defined items from 215–254 fill the remaining trailing rows in ID order when the list is rebuilt. Earlier saves use their original ranks and append extras in ID order. Compatibility packages declare `native-extended-battle-item-arrangement-v1` and mount the document as `native-menu-rules-v1`.
- `useMagazinePageLineSpacing: true` uses byte 25 of each selected 68-byte magazine page for the vertical distance between consecutive text lines. A zero value selects the standard 16 units. The same rule applies to inventory books and Tutorial reference pages. Font size, image placement and the distance between recipe ingredients keep their existing controls.
- `weaponRemodelPriceMultiplier` multiplies the weapon recipe's base cost, from 1 through 655. The shop uses that amount for its quote, funds check and debit with or without Haggle.
- `callShops` chooses present-day (`false`) or dream-world (`true`) availability for each supplied catalog ID from 0 to 19. Call Shop still requires a recorded visit.
- `requireLearnedGuardianRefinementLevel` checks each selected recipe's level against the highest-level acquired GF that has learned its refinement ability. Junction assignment and current GF HP do not affect ownership. The original rule uses level 100 for any learned ability.
- `refinementUnlockNotification` adds battle-result notices when an acquired GF causes a recipe to pass the selected level requirement. Set `maximumNoticesPerGuardian` to an integer from 1 to 8. The `messages` object requires an English template and can supply other locales. Each template uses `{guardian}` and `{output}`, resolved from the game's selected name resources. The interface tries the requested locale, its parent locale, then English. The rule requires `requireLearnedGuardianRefinementLevel` and is retained for the admitted battle. Compatibility companions declare `native-refinement-unlock-notices-v1`.
- `informationUnlocks` is an array of rules with an `id` to unlock and a `requires` prerequisite. Both are native Information bit IDs from 0 to 127. Opening Information applies matching rules to the current saved facts, including those restored from older saves. All prerequisites are evaluated against the facts available when Information opens. An unlocked entry stays unlocked.

## Tutorial unavailability

Use `tables/tutorial-unavailability.json` in a native package, or mount it with `native-tutorial-unavailability-v1` from a compatibility package. Set `schemaVersion` to 1 and supply a `lessons` array with the original tutorial `id` (0 through 8), SHA-256 digests `inputSha256` for the lesson's exact input resource and `kernelSha256` for the selected `main/kernel.bin`, and a `messages` object keyed by language tag. An English `en` message supplies the fallback.

A notice replaces only the matching lesson and resource pair. Effective package priority resolves duplicate selectors. Other selectors can cover independent versions of the same lesson. Confirm or Cancel closes the notice and returns to the issuing field script or Help menu. The lesson does not initialize its demonstration party while the notice is active.

## Enemy entry levels

Each UTF-8 JSON document under `tables/enemy-levels/` supplies `schemaVersion` 1, a canonical enemy `model` from 0 through 238 and a fixed `level` from 1 through 300. For example, `{"schemaVersion":1,"model":114,"level":100}` fixes the entry level for `c0m114.dat`. The higher-priority package wins when multiple documents select the same model.

Battle entry and native enemy allocations still consume all random bytes required by the scene's level code. The fixed level then replaces the result, subject to the configured overall enemy level cap. An active battle retains its selected table for later native allocations and restoration.

## Guardian Force rules

In `gameplay/gf-rules.json`, `oncePerBattle: true` allows each Guardian Force's ordinary summon once per battle. An interrupted charge leaves the summon available. A completed summon dims the corresponding choice and stores its use in an active battle checkpoint.

`preserveOtherCompatibility: true` lets a single-GF compatibility item improve its specified target without its usual penalty to other Guardian Forces. The same rule applies in field and world menus.

The optional booleans `recoverOnRest` and `recoverWhileWalking` control Guardian Force healing at inns and on movement recovery ticks respectively. Both default to true. Character recovery and GF healing items have separate owners.

A `growthBonus` object can apply different factors to shared experience and AP when a Guardian Force has learned the selected `abilityId`. Both `sharedExperienceMultiplier` and `abilityPointMultiplier` allow factors from 1 to 16. The GF retains its separate finishing-blow experience. The result notice uses the base AP amount by default. `abilityPointNoticeShift` explicitly selects the original signed-byte shift for a matching power-of-two AP factor. `respectSavedExperienceSetting` applies the saved experience switch to the GF's shared award.

## Saved stock identities

A package can declare replacement item and spell identities in `tables/saved-stock-identities.json` using the `saved-stock-identities-v1` contract. The document has `schemaVersion` 1. Its optional `items` and `spells` objects each contain a `slots` dictionary. For example, `"items": { "slots": { "18": "my-mod/grenade" } }` assigns the item at slot 18 a stable identity. Declare an entry when a slot is repurposed. Keep its identity when changing its label, potency or price while maintaining its role. Earlier entries in effective package priority win per slot. Other contributors can own different slots.

Gameplay saves retain these identities. When a slot changes identity in either direction, loading clears its stock. For spells this also clears junctions and use history, including saved dream-party banks. An undeclared slot carries its original identity. Loading into the same profile preserves stock and order. The spell contract addresses the stockable range 1–63.

## Gunblade trigger windows

The `native-gunblade-triggers-v1` contract reads `tables/gunblade-triggers.json`. The first document in effective package priority owns the profile for a new battle. The following example changes ordinary attacks and one four-hit Limit.

```json
{
  "schemaVersion": 1,
  "profile": {
    "modelId": 0,
    "attack": { "start": 16, "end": 23 },
    "barLead": 6,
    "promptLead": 2,
    "effects": [
      { "magicId": 160, "windows": [{ "start": 23, "end": 34, "contactPoseFrame": 6 }, { "start": 23, "end": 34, "contactPoseFrame": 6 }, { "start": 19, "end": 34, "contactPoseFrame": 6 }, { "start": 23, "end": 38, "contactPoseFrame": 7 }] }
    ]
  }
}
```

`modelId` selects a party model from 0 through 15. The optional `attack` span applies to each contact of an AB sequence whose display operand is zero. Each entry in `effects` selects a distinct installed Limit by its one-based magic ID and supplies one window per AB contact, from 1 through 16. A hidden indicator still uses the selected Limit's windows. Use an empty array for an attack-only profile. Omitted attacks and effects keep the original 15–27 window.

Each boundary is an inclusive integer tick relative to the original AB threshold for that hit. The clock advances four ticks per logical pose, or 60 ticks per second at a 30 Hz host rate. Choose `1 ≤ start < end ≤ 127` and a difference of at most 26 ticks. The hit resolves at `end`. The next Limit window starts no earlier than the tick after the previous hit. Limit windows must fit their animation. An early press consumes that hit's opportunity. Holding the button supplies no further presses.

When moving a Limit window later, keep the hit presentation after input is resolved. The optional `contactPoseFrame` changes the pose frame comparison that publishes the hit in sequence 1. Use a one-based native pose frame from 1 through 127 within that strike's animation. The loader requires the corresponding pose comparison and B7 contact operation. Leaving the property out keeps the original script operand.

`attackPoseDivisor` defaults to 1. Set it to 2 when supplying double-rate weapon attack animations. This converts the frame count of each ordinary attack pose back to native frames, rounding upward before summing the poses. It applies to all ordinary gunblade users in that resource set. The model selector still controls the critical window. Embedded Limit sequences already use native frame counts.

`barLead` and `promptLead` are integer advances from 0 through 27 ticks. The former moves the indicator ahead of the sampled clock. The latter shows the prompt before the indicator enters the target. Neither value moves the actual acceptance window. At 30 Hz the selected trigger clock uses alternate pose publications and starts a fresh count for each selected actor sequence. `normalizeAllPoseClocks` defaults to false. Set it to true to apply the alternate publication clock to all gunblade users while retaining their separate window settings. An active widget retains its resolved windows on restore.
