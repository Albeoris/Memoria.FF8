# FFVII Enemy Integration

This bundled Memoria package enriches original Final Fantasy VII encounters for parties travelling from Final Fantasy VIII. Its content belongs to FFVII and binds to native enemy IDs, independently of translated names, models, and formation placements.

The campaign preference is Automatic, Enabled, or Disabled. Automatic requires and locks the built-in component after entry from FFVIII. An ordinary FFVII campaign starts inactive in Automatic mode. Explicit Enable uses the setting saved for the component, and explicit Disable turns the behavior off for the campaign. Changes apply at an encounter boundary, preserving the active encounter's captured profiles and outcomes.

Open the FFVII menu and choose **Mods** to change the campaign preference. To set the component preference, open **Installed packages > Memoria > FFVII**.

The package supplies 352 English Scan descriptions written as short pieces of world and creature prose. Names and combat measurements belong to their separate inspection fields; the prose does not repeat a resistance table. Related encounter variants may share a description. The descriptions are authored English content, without a localization layer.

The package declares each channel independently: level promotion for 339 IDs, statistic growth for 336, FFVIII Draw pools for 336, native-unit FFVII reward multipliers for 335, and consumable replacements for 125. Multipart and scripted encounters receive applicable changes too. Untargetable controllers and the scripted one-HP final duel preserve their specific roles. Some hidden companions retain fixed HP while their level and earned rewards can grow independently. A missing Draw pool never disables growth or rewards.

Chocobo quality remains an encounter-table property, Mystery Ninja recruitment remains a field-script outcome, and Magic Pot still requires an actual Elixir item. Captures, multipart HP ratios and earned reward eligibility retain their native owners. Unique acquisitions and Morph outcomes are not replaced by this package.

Growth uses the active encounter's captured party reference level. At or below an enemy's resolved baseline level, native statistics, rewards, and item channels remain unchanged. Draw tiers and item improvements use growth above that baseline. The package does not contain a second copy of the native enemy database.

Draw belongs to a genuinely Draw-capable FFVIII actor and its authoritative magic inventory. Installing this package does not give native FFVII characters a new stock or Junction system. A target without an authored Draw pool cannot supply spells. Scan descriptions and Draw capability do not assert that every original FFVII AI script or encounter is playable in the host.

FFVIII guests who equip Card or Devour can use either command on the 182 eligible ordinary enemy IDs. The 37 Death-immune ordinary species have a normal victory card drop. Across these groups, each of the 219 collectibles has its own FFVII identity and a Card Mod recipe for a native FFVII or FFVIII item. Bosses, scripted parts, and uncatalogued actors are excluded. Automatic mapped battles can use these actions with the active package even when the campaign's broader enemy scaling has not been activated.

The content is authored in [ff7/gameplay/enemy-extensions/enemies.json](ff7/gameplay/enemy-extensions/enemies.json). See [FFVII enemy extension documents](../../../docs/modding/ff7-enemy-extensions.md) for delta composition and the schema. No original game archives, models, textures, executable data, or native enemy record copies are included.
