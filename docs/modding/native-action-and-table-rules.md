# Native action and table rules

These files belong in a native mod with a `mod.json` descriptor. They also serve as typed payloads for reviewed compatibility companions. The engine resolves action, weapon and table identities against the selected game resources.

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

## Native tables

Each document uses `schemaVersion: 1`.

- `tables/scan-text.json` supplies `descriptions` entries with `id` and `text`. IDs range from 0 to 159 and select the native Scan description slots.
- `tables/triple-triad-definitions.json` supplies `cards` entries with `id` and some of `top`, `bottom`, `left`, `right` or `element`. Card IDs range from 0 to 109. Side ranks range from 1 to 10. The optional elemental name is `None`, `Fire`, `Ice`, `Thunder`, `Earth`, `Poison`, `Wind`, `Water` or `Holy`. The menu and match read the same selected definitions.
- `tables/triple-triad-text.json` supplies `names` entries for any card ID and `descriptions` entries for card IDs 0 through 76. Each entry supplies `id` and `text`.
- `tables/seed-salary.json` supplies `salaries` entries with `rank` and `gil`. Ranks range from 0 to 31. Salary amounts use multiples of ten Gil through 655,350.

For example, the following salary document changes the rank-four payment.

```json
{
  "schemaVersion": 1,
  "salaries": [{ "rank": 4, "gil": 5000 }]
}
```
