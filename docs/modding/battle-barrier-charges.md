# Barrier charges and break effects

Protect, Shell and Reflect normally have unlimited uses. Their ordinary status timers and removal rules still apply. A mod can limit any of the three without changing the others.

## Charge limits

Place one [damage stage](native-action-and-table-rules.md) per file under `tables/damage-stages/`. For example, this document gives Protect three charges.

```json
{
  "schemaVersion": 1,
  "stage": "ProtectCharges",
  "value": 3
}
```

| Stage | What spends one charge |
| --- | --- |
| `ProtectCharges` | Each physical hit reduced by Protect. |
| `ShellCharges` | Each offensive magic hit reduced by Shell. |
| `ReflectCharges` | Each reflected contact that deals damage on its return. A miss, a heal or a status-only return spends nothing. |

Use an integer from 1 through 255. Zero explicitly selects unlimited uses. The highest-priority file for each stage wins. If any `ReflectCharges` stage is selected, including zero, it takes precedence over [`ConsumeReflectOnBounce`](gameplay-rules.md). Without a charge stage that older rule can still consume Reflect at the initial bounce.

The last charge protects against its hit. The status then ends, even for an automatic barrier. Reapplying an active status renews its timer and keeps the number of spent charges. Losing the status clears that count. Each combatant stores independent counts for the three statuses in battle snapshots. Older snapshots start with zero spent charges.

Exact-profile adapters declare `native-battle-barrier-charges-v1` and mount each stage through `native-battle-damage-stages-v1`.

## Presentation

A separate [status barrier](gameplay-rules.md) file in `tables/battle-status-barriers/` can show a dome, replace the impact with a shatter, or do both. The following example retains the ordinary Protect flash until the last charge and requests effect 361 on that hit.

```json
{
  "schemaVersion": 1,
  "barrier": {
    "battleStatusBit": 5,
    "modelStatusBit": 27,
    "impactResource": 39,
    "meshVariant": 1,
    "scale": 5120,
    "rotationStep": 24,
    "impactEffect": 361,
    "showDome": false,
    "impactOnBreakOnly": true
  }
}
```

`showDome` defaults to true. Set it to false to hide the rotating mesh between impacts. `impactOnBreakOnly` defaults to false. When true it requires an `impactEffect` and the matching battle status and impact resource below. Ordinary expiration and dispelling do not trigger this effect. A reflected hit breaks the dome on the original reflector, even when the returning spell strikes a different actor.

| Status | Battle status bit | Example model bit | Impact resource | Mesh variant | Resident shatter model |
| --- | --- | --- | --- | --- | --- |
| Reflect | 7 | 26 | 38 | 0 | 8 |
| Protect | 5 | 27 | 39 | 1 | 9 |
| Shell | 6 | 28 | 40 | 2 | 10 |

Mount the status files with `native-battle-status-barriers-v1`. Define the selected `impactEffect` in a separate `tables/effect-presentation/` file using the [entity-shatter operation](gameplay-rules.md). An adapter declares `native-entity-shatter-v1` and mounts that file with `native-effect-presentation-v1`. Presentation settings alone never change the number of charges.
