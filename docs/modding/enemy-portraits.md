# Enemy portraits

Enemies can show a portrait beside their name in the Turn-Based battle **Turn order** list when its setting is **Portraits**. FF8 has no enemy portraits of its own, so they come from a native Memoria package. Enemies without a portrait keep their name in the same column. Enemies that share a name are told apart with letters, such as **Bite Bug A** and **Bite Bug B**, whether or not they have a portrait.

## Package layout

Put one PNG per monster model in a native package under `Mods/Memoria`:

```text
Mods/Memoria/EnemyPortraits/
  mod.json
  battle/portraits/c0m012.png
  battle/portraits/c0m013.png
```

The file name is the original battle model, `c0m` followed by its three-digit number. It is the same number as the monster's `c0mNNN.dat` file in `battle.fs`, and the same `c0mNNN` name that [texture mods](texture-mods.md) use for monster model sheets. Every enemy that uses a model shares its portrait.

To find a monster's number, use the **File** column of the Monster index in the FF8 Modding Wiki's [encounter locations list](https://hobbitdur.github.io/FF8ModdingWiki/technical-reference/list/encounter-locations-by-disc/); for example, Bite Bug is `c0m028`. The encounter ID columns on that page number fights, not monsters, so they are not portrait numbers. The wiki's [monster file reference](https://hobbitdur.github.io/FF8ModdingWiki/technical-reference/battle/monster-file/) describes the `c0mNNN.dat` format.

`mod.json` is optional and names the package in the Mods menu:

```json
{
  "id": "enemy-portraits",
  "name": "Enemy Portraits",
  "package": "Enemy Portraits",
  "description": { "en": "Portraits for enemies in the Turn-Based turn order." }
}
```

## Images

- PNG with transparency. Any size works; the portrait is fitted to a small slot without stretching.
- A 2:3 portrait shape, such as 64 × 96 or 128 × 192, matches the party portraits beside it.
- Keep the subject large and centered. The slot is about 18 × 27 at the original 640 × 480 layout scale, so fine detail disappears.

## Priority and updates

When several active packages supply the same model, the highest-priority package wins. Enabling, disabling or reordering a portrait package needs no restart. Outside battle it applies on the next frame; a change made during a battle is held at the battle boundary and takes effect after the battle ends. A portrait package is presentation content, like a texture pack.

A file that cannot be decoded is skipped: the battle continues with an empty portrait slot and the error console names the file. Only files named exactly `battle/portraits/c0mNNN.png` are read.
