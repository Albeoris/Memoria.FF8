# FFVII enemy extension documents

Native Memoria packages may contribute UTF-8 JSON beneath `ff7/gameplay/enemy-extensions/`. This namespace is specific to original FFVII encounters. It is separate from the FFVIII semantic encounter format.

A document declares `schemaVersion: 1`, a unique `documentId`, and an `enemies` array. Each entry identifies an `enemyId` and supplies only the properties that it changes. Do not copy native levels, HP, attacks, item probabilities, or entire source records into an extension.

```json
{
  "schemaVersion": 1,
  "documentId": "example.ff7.inspection",
  "enemies": [
    {
      "enemyId": 105,
      "scanDescription": "A small, furious ember has taken on a life of its own. It swells with the conviction that every insult deserves a spectacular reply."
    }
  ]
}
```

This Scan-only contribution does not promote the target's level or alter its statistics. It illustrates the format; installing it alongside another contribution to the same Scan property produces a conflict diagnostic.

## Changed properties

| Property | Meaning |
| --- | --- |
| `scanDescription` | Authored English prose displayed independently of name and statistics. |
| `scaleLevel` | Independent level scaling. With `true`, take the higher of the source enemy level and the active party’s rounded-down mean level plus the campaign bonus, then apply the campaign enemy cap. With `false`, preserve the source level. Other channels remain independent. |
| `growth` | Changed multiplier rows for `hp`, `attack`, `magic`, or `mp`; omit unchanged statistics. |
| `rewardGrowth` | Separate native-unit FFVII multiplier rows for `exp`, `ap`, and `gil`. These are not FFVIII EXP or GF AP amounts. |
| `ff8AbilityPoints` | Fixed base AP for each eligible Guardian Force per defeated instance. Supply an integer from 0 to 255. Zero disables the award for this enemy. |
| `drawTiers` | Increasing `minimumDelta` boundaries, each with at most four distinct `{magicId,resistance}` slots. IDs 1–56 are stocked FFVIII spells. IDs 64–79 select FFVIII Guardian Force IDs 0–15. |
| `itemReplacements` | Explicit `{minimumDelta,channel,fromItemId,toItemId}` replacements; the bundled content uses only native `drop` and `steal` channels. |
| `removal` | `{disposition,excludedFormations?}` with `ordinary`, `protected`, or `uncatalogued` and optional distinct formation IDs from 0 to 1023. Only `ordinary` can offer Card or Devour. Native instant-death immunity, active protection, the target's boss death kind and actor availability still apply. |
| `card` | Collectible `{name,level,top,right,bottom,left,element,recipe,defeatRate?}`. The FFVII enemy ID supplies the persistent card identity. Levels are 1–5, each side is 1–10, and the element is `none`, `fire`, `ice`, `thunder`, `earth`, `poison`, `wind`, `water`, or `holy`. |
| `devour` | `{mediumLevel,highLevel,low,medium,high,outcome?}`. The thresholds select a meal using the current resolved enemy level. Each band is a native FFVIII kernel Devour effect index from 0 to 15. The optional outcome is the native success contact byte and defaults to zero. |

A card's recipe specifies `{world,itemId,cards,quantity}`. Use `ff7` with FFVII inventory IDs 0–319 and output quantities 1–99, or `ff8` with FFVIII item IDs 1–198 and quantities 1–100. Each recipe consumes 1–100 copies per batch. Earned cards retain their definition in the FFVIII collection and may be refined when the corresponding world inventory is available. The card art comes from the user's installed resources.

An ordinary enemy requires both the `ordinary` removal declaration and a defined card or meal to support the corresponding command. A protected collectible can specify `defeatRate` (0–255). A roll at or below that byte adds a card offer to a normal victory over the enemy. The built-in uses FFVIII's common threshold of eight for native Death-immune ordinary species and preserves the installed donor's guaranteed rate where applicable. Bosses, companion actors in scripted multipart encounters and unrepresentable actors have no such offer. The same defeat cannot grant a Card conversion and a dropped card.

Card uses FFVIII's weakened-target chance and the collection limit. A successful conversion survives a return from battle. Devour uses the source character's current HP, the target's current HP and the authored level band. Unsuccessful Devour contacts deal eight damage. Successful Card and Devour receive ordinary defeat credit and AP without adding enemy EXP. The origin owns permanent meal gains and the FFVII battle owns contact, target removal and its normal Gil and items.

Growth coefficients are four signed integers with a fixed scale of 1,000,000, in `[A,B,C,D]` order. The initial coefficient is 1,000,000 and the remaining coefficients are nonnegative. For `t=(L-L0)/max(1,100-L0)`, the multiplier is `A+B*t+C*t*t+D*t*t*t`, divided by the coefficient scale. The implementation uses checked wide arithmetic and rounds down. At `L<=L0`, it returns the unchanged native anchor. Constant rows need not be declared.

The level-100 divisor stays the same at higher levels. Native FFVII AI reads the level through a byte-sized value capped at 255, while combat calculations and Scan use the effective level.

The anchor comes from the selected, resolved native data, including compatible source changes; it is not a baseline copied into the mod. Defenses, speed, luck and other undeclared properties retain their native ownership. Authored Draw resistance is a slot modifier; the spell's kernel Draw resistance remains independently authoritative.

An enemy extension can explicitly offer a Guardian Force through Stock. For example, `"drawTiers": [{ "minimumDelta": 0, "slots": [{ "magicId": 66, "resistance": 0 }] }]` offers FFVIII Guardian Force ID 2. Guardian Force Draw ignores the slot's resistance. Acquisition preserves the original FFVIII Guardian Force's HP and removes that Guardian Force from all donors' Draw lists, including when a package offers it on multiple enemies. Cast is available for authored spells.

An item replacement starts only at a positive level delta. It selects an existing native item identity in the stated channel and retains the native slot's rate and ordering. Where several tiers replace the same source item, the highest eligible threshold is resolved against the original selected slot. It is not a chain of repeated inventory grants. The bundled package does not add Morph commands or replace protected progression items.

## Guardian Force AP

For example, `{"enemyId":16,"ff8AbilityPoints":1}` gives each eligible GF 2 AP for defeating two MPs before multipliers. Enemy level, Draw tiers, FFVII materia AP and the number of junctioned GFs have no effect on the base amount. The game sums the defeated slots in the rewarding formation, including successful Card and Devour targets. Withdrawn enemies and battles with suppressed rewards give no points. The existing campaign or New Game+ multiplier applies to the sum, followed by any individual GF bonus.

The highest-priority package declaring `ff8AbilityPoints` for the enemy wins, including an explicit zero. Omission inherits a lower-priority value or gives zero if none exists. Two declarations for the same enemy within a package or an explicit `null` fail preparation. A reward-only entry does not enable level scaling.

## Composition

The catalog composes disjoint changes to the same enemy ID. A Scan contribution can coexist with a separate HP contribution. Different growth or reward row keys can coexist. Two writers of the same description, level policy, Draw table, removal policy, card, meal, growth row, reward row, or item selector/threshold fail with a diagnostic identifying the documents. Only the guest AP field follows the package priority rule above.

Level, statistic growth, Draw, rewards and item replacements are separate channels. Omitting Draw never disables another channel. A preserved level leaves level-delta tiers at their baseline. For compatibility with earlier documents, an omitted `scaleLevel` promotes level when statistic growth is declared; otherwise it preserves level. New documents should declare their intended level policy explicitly.

When a level-scaling extension is active, the campaign character cap limits native FFVII character growth, battle levels and the levels used to scale enemies. Existing rosters retain earned experience, levels and permanent stats in the save. Above level 99, growth continues using the final KERNEL curves. Characters above level 99 require a Memoria save.

Unknown executable properties, duplicate JSON properties, duplicate document or enemy IDs, unsupported coefficient rows, invalid magic identities and unordered Draw boundaries fail preparation. A failed candidate is not partially applied. Resolved encounter state is captured once, separately from the immutable source records and the authored declarations.

The built-in [FFVII Enemy Integration package](../../Mods/Memoria/FF7EnemyIntegration/README.md) is a complete example of the declaration structure. Its activation preference and the existing source-data compatibility checks remain host responsibilities.

Mapped guests retain their GF AP under every enemy preference. Automatic also loads monster actions for a suspended FFVIII party. Entering FFVII from FFVIII activates the wider integration rules in Automatic. Disabled turns off the optional enemy changes. The current encounter retains its allocated profiles when the package changes.

## FFVIII guest balance

The [bundled guest profile](../../Mods/Memoria/FF7EnemyIntegration/ff7/gameplay/guest-balance.json) lives beside the enemy directory at `ff7/gameplay/guest-balance.json`. Mapped guests require the component and a complete profile under every enemy preference, including Disabled. Leaving the guest context restores the player's component preference unless automatic integration still requires the component. An ordinary FFVII party needs no guest profile.

The reference level starts at the mapped resident's level. The engine adds the FFVII EXP subtotal of each recorded victory survived by a guest in that story slot to the resident's EXP for this calculation only. It follows the resident's level thresholds without rolling stat gains. The guest uses the lower of their earned level and the reference level plus the allowance. This affects the base stat curves, level-based Bonus abilities and the level supplied to the battle conversion. The current encounter keeps its resolved rules across formation changes and restoration.

The optional `experienceCurve` controls personal character EXP independently of the slot's reference level, GF EXP and AP. The engine starts at `max(1, earned FFVIII level − levelOffset)` on the selected FFVII curve, preserving the fraction of the guest's current EXP bar. It adds the FFVII victory EXP there and converts the resulting progress back into native FFVIII EXP. Personal bonuses and the applicable campaign or New Game+ multiplier apply to the converted gain. Each FFVIII character carries their own fractional remainder across battles.

The optional `guardianExperienceCurve` places each living GF on the selected FFVII curve at its own FFVIII level and fraction of the EXP bar, with no level offset. Advance that curve by `FFVII victory EXP / assigned GF count × baseExperience / native GF EXP per level`, retaining fractions. Knocked-out GFs count toward the divisor. The engine converts the progress back to FFVIII GF EXP before applying GF bonuses and the campaign or New Game+ multiplier. Each GF carries its own fractional remainder. The guest's level and personal bonuses do not affect the calculation. GF AP uses the separate [per-enemy award](#guardian-force-ap).

To adjust a single bracelet, give a separate native Memoria package a higher `priority` in `mod.ini` than the bundled default of 0. Put the following UTF-8 document at the same relative path in that package. It changes armor index 4 to rank 22 and lowers the full-rank HP Junction target.

```json
{
  "schemaVersion": 1,
  "armorRanks": { "4": 22 },
  "junctionMaxima": { "hp": 4200 }
}
```

Documents can be up to 32 KiB. For each scalar, armor index and stat key, the first writer in catalog order wins. The highest-priority writer of `defenseTiers` supplies the entire list. Each EXP curve also resolves as a whole, independently of the other. An explicit `null` disables that conversion, as does omission by every package. Each document must declare `schemaVersion` 1. Omitted settings inherit from lower-priority packages. The combined profile must provide every required setting, armor index and stat. Unknown properties, duplicate keys, invalid ranges or incomplete profiles reject the pending publication together with its enemy changes. A failed refresh keeps the last accepted rules.

| Property | Meaning |
| --- | --- |
| `armorRanks` | Map the FFVII armor record index, a decimal string from `"0"` to `"31"` (inventory item ID minus 256), to an integer rank from 0 to 100. Only rank passes to the guest. The armor's native bonuses still belong to ordinary FFVII characters. |
| `levelAllowance` | Integer from 0 to 300 added to the FFVII reference level to cap the effective guest level. The bundled value is 1. Earned levels are preserved. |
| `experienceCurve` | Optional object requiring an FFVII `characterId` from 0 to 8 and a `levelOffset` of 0 or 1, both integers. The bundled value is `{ "characterId": 0, "levelOffset": 1 }` for Cloud. With conversion disabled, the guest receives the original FFVII EXP subtotal before multipliers. |
| `guardianExperienceCurve` | Optional object requiring an FFVII `characterId` from 0 to 8 and a `baseExperience` from 1 to 65535, both integers. The bundled value is `{ "characterId": 0, "baseExperience": 500 }` for Cloud. With conversion disabled, each living GF receives its original share rounded down before multipliers. |
| `sourceMaxima` | Reference Junction bonus for each stat in native units, from 1 to 9999 for HP and 1 to 255 for other stats. |
| `junctionMaxima` | Full-rank target for each reference bonus, from 0 through the matching `sourceMaxima` value. |
| `rankExponents` | Per-stat power of the rank fraction. Decimal values from 1 through 2 are supported. The bundled profile uses 2 for HP, 1.25 for Strength and Magic, and 1 for other stats. |
| `offensiveBonusPercent` | Optional integer from 0 to 100. Scales the equipped level-based Str Bonus and Mag Bonus abilities. The bundled profile uses 50. If no package specifies this field, it defaults to 100. |
| `scaleWeaponUpgrade` | When true, multiply the Strength gain above the guest's initial weapon by the rank fraction. The initial weapon contribution is preserved. |
| `baseOnlyOffensivePercent` | When true, Strength and Magic percentage abilities affect only the stat from the level curve. When false, they apply after adding other bonuses. |
| `defenseTiers` | List of objects with strictly increasing integer `rank` thresholds from 0 to 100, starting at 0. The last reached row limits `elementalSlots` and `statusSlots` to the declared counts of 0–4 each. Existing assignments outside these limits stay saved. |

The three stat maps use `hp`, `str`, `vit`, `mag`, `spr`, `spd`, `eva`, `hit` and `luck`. For each stat, multiply the stock-derived FFVIII Junction bonus by `junctionMaxima / sourceMaxima × (rank / 100)^rankExponents`, then round down once. The bundled HP curve turns a 6000-point Junction into 1200 HP at rank 50 and 4800 HP at rank 100. A 100-point Strength or Magic Junction gives 17 points at rank 25, 47 at rank 55 and 100 at rank 100. Defense slot limits apply separately from stat scaling and do not grant Junction abilities.

When level-based bonuses are enabled, each equipped offensive Bonus ability grants `floor((effective level − 1) × offensiveBonusPercent / 100)` points. At the bundled rate this gives +7 at effective level 16 and +8 at level 17. This setting leaves permanent gains, other Bonus abilities and the percentage passives unchanged.
