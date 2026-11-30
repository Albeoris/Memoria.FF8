# Angel Wing rules

[Documentation](../README.md) / Modding

A native Classic FFVIII package can supply `gameplay/angel-wing.json` on Memoria 0.9.29 and later. The optional boolean `requiresExplicitEnable` in its [root descriptor](behaviors.md) leaves the package off until the player enables it in Mods.

```json
{
  "schemaVersion": 1,
  "policy": {
    "sequences": [
      { "requiredStatuses": [], "slots": ["Attack"] },
      { "requiredStatuses": ["Haste"], "slots": ["AllyUtility", "Attack"], "fillMissingUtility": true }
    ],
    "elements": ["Wind", "Water"],
    "enemyStatusResistanceBelowPercent": 30,
    "allyMissingHpAbovePercent": 40,
    "preferDifferentEnemies": true,
    "blockedIncomingStatuses": ["Shell"]
  }
}
```

Angel Wing uses the matching sequence with the most required statuses. Equal-length matches use document order. Declare one sequence per distinct status set, including a fallback with an empty set. Each sequence contains one to six slots. Rinoa selects from the spells she has stocked.

| Slot | Selection |
| --- | --- |
| `EnemyUtility` | Inflict the least-resisted absent harmful status below the configured resistance percentage, or dispel a beneficial status. |
| `AllyUtility` | Revive, cleanse, buff or heal where it can help. HP healing requires missing HP strictly above the configured percentage of maximum HP. |
| `ElementalAttack` | Use an available offensive spell from an unused configured elemental family. The target must have less than 100% protection and the spell must be able to damage it. |
| `Attack` | Use a distinct available offensive spell. If the sequence has elemental slots, this attack also avoids previously used elemental families. |
| `UtilityOrAttack` | From 0.9.30, choose the higher-scoring option between the enemy and ally utility selections. Fall back to `Attack`. |
| `AttackOrUtility` | From 0.9.30, try `Attack` first and use the combined utility selection when no distinct viable attack is available. |

Set a sequence's optional `fillMissingUtility` flag to let an unavailable utility slot try a distinct configured elemental attack first, then another distinct attack, while reserving a spell for each remaining attack slot. The default is to skip unavailable utility. Unavailable elemental slots are skipped. With `preferDifferentEnemies` enabled, elemental slots and elemental fallbacks favor enemies that previous attacks in the sequence have yet to target. The supported families are `Fire`, `Ice`, `Lightning`, `Earth`, `Poison`, `Wind`, `Water` and `Holy`. An empty list disables configured elemental slots and elemental utility fallback.

Both threshold fields accept integers from 0 through 100. Angel Wing Tactics uses a 100% enemy status threshold and a 20% ally healing threshold. Status selectors use the native status names listed in the [status mod guide](behaviors.md#define-a-status-override), plus `Eject`. The optional `excludedUtilityStatuses` list in 0.9.30 excludes the listed statuses from buff and debuff scoring. It defaults to an empty list.

`blockedIncomingStatuses` lists distinct statuses that new applications cannot add while Angel Wing is active. From 0.9.30, including `Invincible` also allows the self-targeted Angel Wing limit to apply through existing Invincible and remove it on activation.

Angel Wing forecasts attacks using the native damage, target and hit-count rules without advancing battle random state. Each spell is free and can be selected once per turn. The engine rechecks recipients before casting. Spells with disjoint recipients can appear together, and spells touching the same recipient preserve their order.

One enabled package may supply the document. Conflicting owners or invalid documents produce diagnostics with package identity and file path. A battle captures the accepted policy at entry and keeps it in private continuations. Disabling the package restores original spell selection for new battles.
