# Create and edit Guardian Forces

[Documentation](../README.md) / Modding

With Classic or Remastered resources, open **Mods → Workshop → Guardian Forces → Create a Guardian Force mod**. Choose **Create Guardian Force** or select an original GF. Pick a name, portrait, growth curve, character restriction, acquisition rule and abilities. Open **Battle effects**, add attacks and choose **In order** or **Random**. Confirm the changes with **Apply to roster**, save the package and enable it under **Mods**. Open an existing project from **My projects**.

Each summon has one charge, one HP pool and one owner for experience. Random mode picks one entry per summon. Sequential mode processes the entries in order while the caster and opposing side can still fight. The attacks use the effects installed with the selected game. The original items and commands remain available independently.

## Authoring a package

A [native package](behaviors.md) can provide `gameplay/gf-definitions.json` starting with engine compatibility version 0.9.44. This example creates a GF that uses one of two original attacks, changes the attack of native GF 3 and hides native GF 4.

```json
{
  "schemaVersion": 1,
  "guardians": [
    {
      "id": "example/tempest",
      "name": "Tempest",
      "portrait": 0,
      "growthSource": 3,
      "learned": [20, 21, 22, 23, 91],
      "abilities": [1, 4, 83],
      "mode": "Random",
      "effects": [
        { "kind": "Native", "variant": 0 },
        { "kind": "Native", "variant": 8 }
      ]
    },
    {
      "id": "example/change-siren",
      "nativeId": 3,
      "effects": [{ "kind": "Boko" }]
    },
    { "id": "example/hide-brothers", "nativeId": 4, "removed": true }
  ]
}
```

A roster supports the original 16 slots and up to 16 new definitions across all active packages. Use stable lowercase `publisher/name` keys with letters, digits and hyphens. Never reuse a key for a different guardian. Each key, native target and automatic trigger has one owner. Conflicting definitions fail validation. Save the game outside battle before changing a package.

| Property | Meaning |
| --- | --- |
| `id`, `nativeId` | Required stable key and optional original target from 0 to 15. Omit the target to add a GF. |
| `removed` | Hides an original GF, blocks acquisition and Draw, suppresses the naming prompt and clears its active assignments. Earlier ownership survives in the original save projection. |
| `name`, `portrait` | Name up to 20 text elements, required for new GFs. Portraits 0–15 use the original GF art, 16 Angelo, 17 Boko, 18–127 the installed cards in order and 128 a portrait rendered from the installed Moomba field model. |
| `character` | Optional character identity from 0 to 10. For example, 4 restricts assignment to Rinoa. Exchanging junctions leaves personal GFs with their owner. |
| `growthSource` or `growth` | Choose one native curve from 0 to 15 or supply the five byte values `experienceStep`, `experienceFraction`, `hitPointLinear`, `hitPointDivisor`, `hitPointConstant`. A new GF defaults to curve 0. |
| `compatibility`, `summonAffinity` | New GF starting charge value 1000–6000, default 3000. Lower means faster. Affinity change per summon from −5000 to 5000, default 100. |
| `learned`, `abilities` | Initially known and AP-learnable ability IDs 1–115, each listed once. New GFs default to Magic, GF, Draw, Item and Boost. Native targets inherit their current list when both arrays are empty. Use [GF abilities and rules](gf-abilities.md) to change original templates or AP costs. |
| `unlock` | New GFs default to `Always`. The selectors below read saved events and rewards on activation and during play. |
| `promptForName` | Set to `true` for a new GF to open the name screen on acquisition (engine 0.9.48). The default is `false`. Names follow the GF’s stable ID through changes to the active roster. Existing owners keep their names and skip the prompt. Angelo and Boko use the name entered in their story scene when this setting is active, so players only type it once. |
| `autoSummon` | `None` by default. Choose `Odin`, `Gilgamesh`, `Phoenix` or `Angelo` to give the GF an independent learned party toggle. The existing trigger conditions still apply. |
| `mode`, `effects` | `Sequential` by default or `Random`. Include 1–16 actions for new GFs. Omit the list to retain a native attack. |
| `damagePower` | Optional 1–255 for a manual Zantetsuken through GF. The hit deals damage and splits only the enemies it defeats. Omit this field to keep the original attack. Automatic Odin and Gilgamesh always use the original instant-death rules. |
| `abilityKeys` | Engine abilities to learn with AP. Each key may occur once per GF. Specifying just keys on an original GF adds them to the existing tree. |
| `finishBelowOrEqualPercent` | Optional 1–100 with `damagePower`. A damaging hit can finish a surviving target at or below this percentage of maximum HP. Zantetsuken immunity prevents the extra execution. |
| `inheritSharedAbilities` | With the Gilgamesh unlock, inherit Odin’s learned abilities and partial AP for entries shared by both trees. |
| `oncePerBattle` | Manual GF and automatic summons share one use per battle. As of engine 0.9.47 each Phoenix Pinion spends one item independently, even after the GF or automatic summon has been used. |
| `requireLearnedLimit` | Only include learned Angelo techniques in GF selection. Wishing Star stays exclusive to Combine. |

## Shared abilities

Engine version 0.9.46 adds the following optional keys. For example, `"abilityKeys": ["memoria/auto-regen", "memoria/auto-revive"]` grants two studies. Any number of packages can use these keys on different GFs. The engine provides the cost and behavior. It assigns storage from free slots in the active catalog and saves the identity with the progress. Use the key in package data. Numeric extension slots are local to the active catalog.

| Key | AP | Use |
| --- | ---: | --- |
| `memoria/auto-regen` | 200 | Equip to maintain Regen. |
| `memoria/auto-revive` | 250 | Equip to revive once per battle with a small amount of HP. |
| `memoria/chrono-guard` | 150 | Toggle on the GF to prevent Haste, Slow and Stop on both sides. |
| `memoria/death-guard` | 150 | Toggle on the GF to prevent Zombie, Doom and instant death on both sides. Undead are exempt. |
| `memoria/blood-magic` | 250 | Replaces Magic. Cast any accessible spell without spending stock or uses. Pay 30% of max HP after each cast, including healing, Drain and individual Double or Triple casts. The cost can cause KO. |
| `memoria/hide` | 150 | Equip to hide behind the eligible ally with most current HP when critical. Uses the Cover eligibility and chance rules. |
| `memoria/taunt` | 150 | Select an enemy and intercept its next single-target attack on the party. Takes priority over Hide and Cover. |
| `memoria/sight-unseeing` | 150 | Strike with double damage while blinded and remove Blind. |

Party guards require a conscious GF. Once learned they can be turned off in **GF → Learn**. The keys alone grant no items, drops or abilities to an unmodified game.

## Summons and acquisition

Each effect takes a `kind` and an optional integer `variant` that defaults to zero. A `Native` effect selects one of the original 16 attacks by index, independent of any roster edits. The other kinds share their names with the following unlock selectors.

| Kind | Attack variants | Unlock condition |
| --- | --- | --- |
| Odin | 0, Zantetsuken | Odin acquired before the story replacement |
| Gilgamesh | 7, 8, 9 and 10 for the four swords | Gilgamesh replaces Odin. If both definitions are present the successor inherits the assignment, EXP, current HP up to its maximum and character compatibility. |
| Phoenix | 0, Rebirth Flame including revival | Phoenix Pinion used |
| Boko | 0, current Chocobo World attack | Boko befriended |
| MiniMog | 0, Moogle Dance | Mog’s Amulet recorded, MiniMog learned or PocketStation Mog available |
| Moomba | 0, single-target attack | Friendship recorded |
| Angelo | 0–3, the four Combine attacks | Rinoa joins the roster |
| Howl | 0, GF-only party support | Use an existing unlock selector such as Angelo. |

Howl uses the installed Invincible Moon presentation and sound. It picks a single effect for the party from Shell, Protect, Haste, Regen and Esuna. Only effects that can help at least one member enter the roll. Esuna removes harmful statuses. Howl is skipped if no effect qualifies.

## Progress and compatibility

Use a **Memoria save** to keep the additional GFs, compatibility, progress and settings. Existing saves load without manual conversion. When enabling the package, Memoria checks story flags, PocketStation data, inventory and the recorded reward history. A spent item may leave no evidence in an original game save. In that case the corresponding unlock must be earned again.

Disabling the package restores the original automatic summon behavior. Additional GF progress remains dormant. Re-enabling the package restores progress by key and resets its automatic toggles to enabled. Use the GF learning page to turn individual automatic summons off. A manual GF command is separate from those toggles.

Export to the original format retains the original 16 rows. Review the export warning before confirming. Keep the Memoria save to retain the additional progress.

## Mixed FFVII battles

Starting with engine compatibility version 0.9.45, the GF command uses the same effect list in either game. One charge selects one random effect or plays the sequence in order. Each step uses its own targets, animation and Boost timing. The summoning GF earns compatibility once. The roster, EXP, AP and compatibility travel with the party.

Rinoa can summon Angelo through GF without a Limit turn. MiniMog summoned through GF heals junctioned GFs without spending gil or requiring PocketStation. Their separate commands retain their usual requirements.

## Extended Guardian Forces

For a working example, install **Extended Guardian Forces** in the Mod Catalog. The [package definitions](https://github.com/Albeoris/Memoria.Mods/blob/main/mods/extended-guardians/gameplay/gf-definitions.json) give each new GF the GF command, an individual ability tree and all GFHP tiers. Only the following manual GF attacks benefit from SumMag and Boost.

| Guardian | Attacks affected by SumMag and Boost | Boost duration at the original rate |
| --- | --- | --- |
| Odin | The damage of Zantetsuken before its finishing check. | 13 seconds |
| Gilgamesh | Excalibur, Masamune and the damage of Zantetsuken. Excalipoor always deals one damage. | 18 seconds for each damaging sword except Excalipoor |
| Phoenix | The fire damage of Rebirth Flame. Revival restores the usual HP. | 12 seconds |
| Boko | ChocoFire, ChocoFlare, ChocoMeteor and ChocoBocle. | 10, 12, 16 and 17 seconds respectively |

MiniMog heals GFs, Moomba calculates damage from the target’s current HP, and Angelo uses physical or support effects. Their trees omit both SumMag and Boost. Automatic summons and item uses keep their own formulas.

Engine 0.9.47 opens Boost at animation entry and commits it before the first hit or Zantetsuken's earlier split decision. The 30 Hz battle presentation keeps the same closing frame for these attacks. Original GFs still read their timing from the kernel. The normal Boost rules apply, including the red cross, penalties and 100% damage when left untouched.

The original automatic triggers remain available in **GF → Learn**. Manual Odin can finish a susceptible enemy with up to 10% HP left after damage. Gilgamesh succeeds Odin. Phoenix can appear once per battle through GF or automatic recovery. You can also use as many Phoenix Pinions as you have, in any order. Rinoa’s GF summon picks among learned Angelo techniques and eligible Howl. Wishing Star stays exclusive to Combine.
