# Combat formulas and named damage types

A native package supplies JSON files in `tables/combat-formulas/` under its root. A compatibility package mounts these files with `native-combat-formulas-v1`. Each document contributes any combination of `extensions`, `bindings` and `rules`. Version 1 accepts up to 128 extensions and 1024 bindings across the active packages.

## Bind a damage type

Choose a qualified identifier beginning with the package namespace. Each dot-separated component starts with a lowercase ASCII letter and contains lowercase letters, digits or hyphens. The identifier has a maximum length of 100 characters.

```json
{
  "schemaVersion": 1,
  "extensions": [
    {
      "id": "sample.alchemy.flask",
      "kind": "Physical",
      "expression": "max(0, actor.str * power - target.vit) * (240 + roll % 33) / 256"
    }
  ],
  "bindings": [
    {
      "family": "item",
      "id": 18,
      "recordSha256": "0000000000000000000000000000000000000000000000000000000000000000",
      "extension": "sample.alchemy.flask"
    }
  ]
}
```

Replace the example digest with SHA-256 of exactly one selected `kernel.bin` record including its text offsets. Supply the record through the normal resource pipeline. Its attack byte must be outside the built-in range 0–36. Two records with the same custom byte can use different extensions. Resolution uses the family, ID and digest. A named binding takes precedence over a legacy numeric formula for its record. An unknown extension, a changed record, duplicate ownership of a record or duplicate extension ID rejects the candidate.

| Family | Selected record | Bytes |
| --- | --- | --- |
| `magic` | Spell ID in section 1 | 60 |
| `guardian` | Guardian index in section 2 | 132 |
| `enemy` | Enemy attack index in section 3 | 20 |
| `item` | Item ID 1–32 or 199–254 in section 7. Extended IDs start at row 33. | 24 |
| `blueMagic` | Spell row in section 19. The selected level supplies power. | 16 |

`Physical` uses physical hit and critical checks. `Magic` uses magic defenses. The expression supplies base damage and the engine applies the remaining contact stages, including barriers, elements and damage limits. The selected action must still have a supported target layout and invocation. The resolved extension travels with the action across a battle continuation.

## Change individual rules

```json
{
  "schemaVersion": 1,
  "rules": {
    "cover": {
      "chancePercent": "10 + actor.vit / 10",
      "damage": "amount * 3 / 4"
    },
    "evasion": {
      "baseEvasion": "base + floor(sqrt(level / scaling)) + floor(speed / 5)",
      "ignoreTargetLuck": true
    },
    "missingHpHealing": "min(9999, (actor.maxHp - actor.hp) * (100 + power) / 100)",
    "enemyPoison": { "chancePercent": "50", "damage": "target.maxHp * (3 + roll % 4) / 100" },
    "revival": { "magic": true, "items": true, "guardianItems": true }
  }
}
```

Each top-level rule has one owner. Omitted rules retain the other packages’ contributions or the engine defaults. A battle retains its selected rules when resumed.

* `cover` considers eligible protectors at any ally HP. Higher chances roll first, ties between adjacent characters use the original random order. The chance sees the protector as `actor` and the ally as `target`. Damage sees only the incoming magnitude `amount` and retains its sign.
* `evasion` uses `level`, `speed`, `luck` and the two nibbles of character byte 11. The low nibble is `base`. The high nibble is `scaling` with a minimum of one. Junctions and passive percentages apply after base evasion. Set `ignoreTargetLuck` when the target's luck is already included in evasion.
* `missingHpHealing` sees `actor`, `target` and `power`. The caster's HP is captured before healing the first recipient.
* `enemyPoison` and `partyPoison` independently select chance after an action and damage before elemental defense. Both see `target`. Only damage may use `roll`. A failed chance consumes no damage roll.
* `revival` enables percentage amounts for partial revival. Spell byte 15, battle item byte 12 and the field item power supply percentages. A matching battle item takes precedence in the field. Full revival remains full. Zero percentages retain the ordinary fraction. Item bonuses apply only in battle.

## Expression syntax

Expressions support decimal numbers, parentheses, unary minus, `+`, `-`, `*`, `/`, `%`, `min`, `max`, `floor` and `sqrt`. Clamp a variable divisor with `max(1, value)`. Negative square root inputs yield zero. Limits are 512 characters, 64 operands or nested operations, and 1,000,000 per literal. The result is truncated to a nonnegative integer. A percentage is clamped to 0–100 and resolved to basis points before comparison with a random byte. A guaranteed or impossible outcome needs no random byte.

Character inputs are `hp`, `maxHp`, `level`, `str`, `vit`, `mag`, `spr`, `rawSpr`, `spd` and `luck` with an `actor.` or `target.` prefix. `rawSpr` preserves Spirit before status modifiers. Damage extensions also receive `power` and optional `roll`. Repeating `roll` in one expression reuses the same byte. An expression without it consumes no formula roll.
