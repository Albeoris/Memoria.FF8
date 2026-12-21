# FFVII Enemy Integration

This bundled Memoria package enriches original Final Fantasy VII encounters for parties travelling from Final Fantasy VIII. Its content belongs to FFVII and binds to native enemy IDs, independently of translated names, models, and formation placements.

The campaign preference controls enemy extensions. Automatic requires the component after travel from FFVIII. An ordinary FFVII campaign starts with enemy extensions inactive in Automatic mode. Enabled uses the installed component and Disabled turns off enemy extensions. Changes apply to the next encounter.

Mapped FFVIII guests always require this component, even when enemy extensions are Disabled. The package lock preserves your setting for ordinary FFVII play. A guest uses the mapped character's FFVII armor as a bracelet. Its rank determines Junction strength, weapon upgrade bonuses and the available elemental and status defense slots. The guest receives no native FFVII armor bonuses. The guest's effective level is limited to the FFVII reference level plus one. These limits leave the guest's earned level, stock and Junction assignments intact.

Each guest earns personal EXP at Cloud's pace. The bundled `experienceCurve` uses the guest's earned level minus one, with a minimum of level 1, and the same fraction of the EXP bar. The game adds the FFVII victory EXP on Cloud's curve and converts the progress back to FFVIII EXP. Personal bonuses and New Game+ multipliers apply to the converted gain. Each character keeps fractional EXP between battles, even when changing party slots.

The bundled `guardianExperienceCurve` uses each Guardian Force's own level and EXP bar on Cloud's curve. The game splits the original FFVII victory EXP among all GFs junctioned to a guest. Only living GFs earn their share. A GF that needs 500 EXP per level uses its full share on Cloud's curve. A GF that needs 1000 uses half its share. GF bonuses and New Game+ multipliers apply after conversion. Each GF keeps its own fractional EXP. The guest's level and personal EXP boosts have no effect on GF growth.

Each of the 352 enemies has a fixed GF AP value in [enemies.json](ff7/gameplay/enemy-extensions/enemies.json). Every eligible GF earns the full total for the defeated enemies. Two MPs give 2 AP to each GF, a Guard Hound gives 4 and Guard Scorpion gives 50. Some enemies and intermediate boss phases give zero. These base awards stay the same as enemy levels rise. Campaign settings and GF bonuses still apply. Guests keep this rule even with enemy integration set to Disabled. Materia earns FFVII AP independently.

Choose **Equip → guest → Bracelet** to see how an armor change affects HP, stats and defense slots. The reference level follows the mapped resident's FFVII EXP curve and includes victories survived by a guest in that slot. The [guest balance profile](ff7/gameplay/guest-balance.json) lists all 32 armor ranks. The bundled values give the following maximum contributions from a single stat Junction at full stock, before passive abilities.

| Bracelet | Rank | HP | Str | Vit | Mag | Spr | Spd | Eva | Hit | Luck | Element / status defense slots |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Bronze Bangle | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 / 0 |
| Carbon Bangle | 15 | 108 | 9 | 12 | 9 | 12 | 7 | 2 | 4 | 4 | 1 / 1 |
| Silver Armlet | 25 | 300 | 17 | 20 | 17 | 20 | 12 | 3 | 7 | 7 | 1 / 1 |
| Gold Armlet | 35 | 588 | 26 | 28 | 26 | 28 | 17 | 5 | 10 | 10 | 2 / 1 |
| Diamond Bangle | 45 | 972 | 36 | 36 | 36 | 36 | 22 | 6 | 13 | 13 | 2 / 1 |
| Dragon Armlet | 55 | 1452 | 47 | 45 | 47 | 44 | 27 | 8 | 16 | 16 | 2 / 2 |
| Fire Armlet | 70 | 2352 | 64 | 57 | 64 | 56 | 35 | 10 | 21 | 21 | 2 / 2 |
| Ziedrich | 85 | 3468 | 81 | 69 | 81 | 68 | 42 | 12 | 25 | 25 | 3 / 3 |
| Mystile | 100 | 4800 | 100 | 82 | 100 | 80 | 50 | 15 | 30 | 30 | 4 / 4 |

Each column assumes the strongest spell for that stat. The same spell cannot occupy several slots at once. Strength and Magic use the same Junction curve. Their percentage abilities multiply only the level curve. When level-based bonuses are enabled, Str Bonus and Mag Bonus each add one point per two effective levels gained after level 1 while equipped. The initial weapon keeps its full contribution. Elemental and status defense still require the appropriate GF abilities. Assignments beyond the current limits become active again when the bracelet and abilities allow them.

Open the FFVII menu and choose **Mods** to change the campaign preference. To set the component preference, open **Installed packages > Memoria > FFVII**.

The package supplies 352 English Scan descriptions written as short pieces of world and creature prose. Names and combat measurements belong to their separate inspection fields; the prose does not repeat a resistance table. Related encounter variants may share a description. The descriptions are authored English content, without a localization layer.

The package declares each channel independently: level promotion for 339 IDs, statistic growth for 336, FFVIII Draw pools for 336, native-unit FFVII reward multipliers for 335, and consumable replacements for 125. Multipart and scripted encounters receive applicable changes too. Untargetable controllers and the scripted one-HP final duel preserve their specific roles. Some hidden companions retain fixed HP while their level and earned rewards can grow independently. A missing Draw pool never disables growth or rewards.

Chocobo quality remains an encounter-table property, Mystery Ninja recruitment remains a field-script outcome, and Magic Pot still requires an actual Elixir item. Captures, multipart HP ratios and earned reward eligibility retain their native owners. Unique acquisitions and Morph outcomes are not replaced by this package.

Growth uses the active encounter's captured party reference level. At or below an enemy's resolved baseline level, native statistics, rewards, and item channels remain unchanged. Draw tiers and item improvements use growth above that baseline. The package does not contain a second copy of the native enemy database.

Draw belongs to a genuinely Draw-capable FFVIII actor and its authoritative magic inventory. Installing this package does not give native FFVII characters a new stock or Junction system. A target without an authored Draw pool cannot supply spells. Scan descriptions and Draw capability do not assert that every original FFVII AI script or encounter is playable in the host.

FFVIII guests who equip Card or Devour can use either command on the 182 eligible ordinary enemy IDs. The 37 Death-immune ordinary species have a normal victory card drop. Across these groups, each of the 219 collectibles has its own FFVII identity and a Card Mod recipe for a native FFVII or FFVIII item. Bosses, scripted parts, and uncatalogued actors are excluded. Automatic mapped battles can use these actions with the active package even when the campaign's broader enemy scaling has not been activated.

The package contains [enemy extensions](ff7/gameplay/enemy-extensions/enemies.json) and [guest balance](ff7/gameplay/guest-balance.json). See [FFVII enemy extension documents](../../../docs/modding/ff7-enemy-extensions.md) for the schemas and override rules. No original game archives, models, textures, executable data, or native enemy record copies are included.
