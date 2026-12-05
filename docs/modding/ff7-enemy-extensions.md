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

## Composition

The catalog composes disjoint changes to the same enemy ID. A Scan contribution can coexist with a separate HP contribution. Different growth or reward row keys can coexist. Two writers of the same description, level policy, Draw table, removal policy, card, meal, growth row, reward row, or item selector/threshold fail with a diagnostic identifying the documents. Package order does not silently choose a winner.

Level, statistic growth, Draw, rewards and item replacements are separate channels. Omitting Draw never disables another channel. A preserved level leaves level-delta tiers at their baseline. For compatibility with earlier documents, an omitted `scaleLevel` promotes level when statistic growth is declared; otherwise it preserves level. New documents should declare their intended level policy explicitly.

When a level-scaling extension is active, the campaign character cap limits native FFVII character growth, battle levels and the levels used to scale enemies. Existing rosters retain earned experience, levels and permanent stats in the save. Above level 99, growth continues using the final KERNEL curves. Characters above level 99 require a Memoria save.

Unknown executable properties, duplicate JSON properties, duplicate document or enemy IDs, unsupported coefficient rows, invalid magic identities and unordered Draw boundaries fail preparation. A failed candidate is not partially applied. Resolved encounter state is captured once, separately from the immutable source records and the authored declarations.

The built-in [FFVII Enemy Integration package](../../Mods/Memoria/FF7EnemyIntegration/README.md) is a complete example of the declaration structure. Its activation preference and the existing source-data compatibility checks remain host responsibilities.

Automatic mode loads the active package's monster actions in mapped FFVII combat with a suspended FFVIII party. Entering FFVII from FFVIII also activates the package's wider integration rules. The explicit campaign disable and package setup govern eligibility at entry. The current encounter retains its allocated profiles when the package changes.
