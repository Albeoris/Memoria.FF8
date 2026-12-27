# Cross-world play in VII, VIII and IX

Select each installed game in the launcher before starting. Open **Cross-world** in the VIII New Game settings or on the VII or IX title screen. During play use **F2** and choose **Cross-world** in the VII or VIII Debug Room. In IX the same binding opens the editor directly. VII also offers this action in the party menu.

1. Choose a destination with Left or Right. A check mark identifies a world with saved state. Choose the current world to edit its party without leaving the story.
2. Optionally select **Choose one save**. Supported sources include a combined session, a Memoria VIII gameplay save, a Memoria IX save, a supported VIII PC save or a supported VII PC bank. Select one of the 15 slots for a VII bank. Original IX platform saves are outside this importer.
3. Move to a story role and use Left or Right to select a guest. Assigning a guest to another role releases the old assignment in that world. Characters from both other games can join the same party. With VII selected, Tab prepares the VIII roster and opens the detailed portrait and animation review.
4. Open **Guest inventory** to edit the owner’s loadout or use a field item or spell. Select a visiting character, then the native action. Cross-party recovery also lets you select another guest. A group action shows its eligible recipients. Confirm once. Changes stay in the draft until you apply the party.
5. Choose **Apply**. The first visit starts the native opening. Later visits resume that world's own event and map state. **Cancel** discards the draft. **Reset this party** only clears the destination's substitutions.
6. Save with the active game's Memoria save action. The resulting file contains the whole journey. Continue with the most recently written file. Older slots remain independent snapshots. To open another world's file, use **Choose one save** on the title screen.

For example, use Squall and Cloud in IX. Choose VIII in the editor, acquire a Guardian Force and junction it in VIII, then return to IX and save. Squall uses the updated source record. A new Guardian Force contributes through supported junctions and growth. Compatible summons in IX use the Guardian Force’s own HP, charge and growth. In VIII, the Card binding switches single and group targeting for a compatible guest spell. A finite All counter is spent only on a group cast.

## State ownership

| State | Owner and update |
| --- | --- |
| Story, event instructions, RNG, map, progression flags, role membership | Each native continuation. Story commands refer to local roles. A visitor never follows a second world's substitutions. |
| Characters | A pair of game and native roster slot. The same guest can visit two different worlds. HP, MP where applicable, supported persistent conditions and awarded growth update the source record. |
| Equipment and resources | The owner's equipment, learned abilities, materia, junctions, magic stocks and Guardian Forces stay with their native records. The guest inventory opens supported owner actions in the draft. The existing VIII party interface in VII remains available. |
| Loot, gil, key items and ordinary consumables | Kept by game. A host potion spent on a guest reduces that host's stack. Native inventory numbers from different games are unrelated. Special VII/VIII transactions keep their existing explicit payment rules. |
| Saves | A single container carries up to three continuations. A journey with one active world may attach one disjoint source. A source containing the current world can be opened from the title as a whole. Loading a separate save during play does not merge it with the current party. |

A role assignment can initialize an unvisited world to obtain its native roster before the opening event advances. This counts as adding the world. Choose an existing file **before** applying the first mixed party if its progress is needed. The editor cannot merge a second independent save, even for one additional recruit.

A world change requested in battle waits for the first safe point after results. Request it again to cancel. The pending request carries no snapshot, so the editor sees the settled rewards. Replacing the session discards the request. A transfer prepares a new process and waits for it to be ready before retiring the current one. Save explicitly to keep a durable copy. Exporting a platform-native save projects only the representable native world.

## Engine boundaries

The shared application owns selection, the directed roster, preparation, saved-world routing and transfer. The combined codec reads earlier VII/VIII envelopes and uses version 2 for IX, new mapping directions or an attached source. Older builds cannot safely read those files. Native providers retain ownership of archives, field event instructions, battle timing, target rules and growth. A guest adapter reads the native record, supplies the host's combat interface and publishes the resulting state back to the owner.

Memoria.Battle defines the common elements, condition identities and masks, target scopes, spell tiers, contact operations, gauges, field recovery, timing and damage helpers. Runtime providers decode their own records. For example, VIII and VII send a CombatContact directly to the IX provider. An operation can be unavailable even when the host has a similar animation. The host owns the roster, target selection, contact execution, RNG, reaction order, and presentation timing. The source owns loadouts, costs and growth. A story slot does not grant its junctions or weapon mechanics to the replacement. An internal simulation fork preserves remaining charges and actor identities.

Rendering uses the host scene and the source provider’s meshes, textures, attachments and motions. A visiting character does not run a second event interpreter in the host.

## Compatibility register

The entries describe supported behavior and the remaining boundaries. A condition without a shared mechanic retains its source identity. The editor never grants a second independent inventory to fill a missing capability.

| ID | Area | Coverage and remaining boundaries |
| --- | --- | --- |
| CW-01 | Elements | Fire, ice, lightning, earth, water, wind and holy share identities. Poison as an element belongs to VII and VIII. VII gravity and IX shadow have no universal counterpart. A fractional HP operation can exist without a matching element. Multi-element selection and defense stacking follow the host. |
| CW-02 | Status identities | Direct reversible maps connect each pair, including zombie and float for VIII and IX. Each provider writes only its own persistent bits. Equipped attack rates, immunities and persistent bits are distinct. |
| CW-03 | Source-only conditions | Conditions such as IX venom, virus, trouble, heat and freeze, VII sadness, fury, frog and shield, and VIII curse retain their bits where persistent. A foreign host has no equivalent timer, reaction or cure for every condition. Source-specific rules such as Limit gain can still read them. Trance has its own gauge. |
| CW-04 | Abilities | Matching uses the source catalog, operation, element, conditions and rank. Removing a weaker spell does not change the rank. Actors pay MP or stock in the command transaction. VIII and VII can only present spells with a compatible action slot. Missing tiers, alternate formulas and collisions for a single host slot can leave commands unavailable. |
| CW-05 | Special processes | IX supports compatible VII Limits, Enemy Skill, summons, linked materia and weapon commands, and VIII Blood Magic, GF charge, selectable and random contacts. IX visitors can use Trance and double magic in VII and VIII. VII accepts two different supported spells. VIII repeats the selected spell and retains queued commands across activation. Compatible VII spells in VIII support All, MP Turbo, Quadra Magic, HP Absorb and linked theft. VIII uses Mug for armed theft. Standalone Steal needs a host theft command. VII visitors earn Limit gauge in VIII but cannot yet invoke their Limit menu there. Interactive Limits, Boost, Draw without a native loot table, Howl, mixed-target summons, Jump, Eat, Throw, some Dyne actions and linked follow-ups such as Added Cut in VIII still lack host operations. Enemies without MP cannot supply MP Absorb. |
| CW-06 | Progression and defenses | Native awards update characters, materia and GFs. Spending VIII stocks in IX refreshes junction stats. GF caps are applied per contact. Reach, reward scales, damage and status timing remain host-dependent. Fractional VIII elemental defense in IX is exact for single elements. |
| CW-07 | Menus and inventories | Guest inventory exposes equipment, materia, commands, abilities, supports, GFs, junctions and recovery where the owner supports them. Cross-party recovery debits the source once and keeps unmapped status bits. VII field recovery covers individual HP, MP and revival. VIII has no MP pool. Group use requires a supported group item or spell. Key items, currency, shops and crafting stay local. |
| CW-08 | Presentation | Field, battle and walking world-map actors use source poses and compatible clothing, equipment and portraits. Victory banks include the extended VIII roster. Save thumbnails reflect the saved roles. Unique gestures, transformations, vehicle and minigame actors, some attachments and embedded dialogue names remain local. Weapon contact timing can differ from the clip. |
| CW-09 | Save boundaries | Switching waits during battle. Save after results. The IX quick slot and VII and VIII banks keep their own paths. Independent copies do not synchronize or merge. Live combat is outside the portable player-save contract. |
| CW-10 | Roster availability | The editor can prepare an unvisited world for selection. Temporary actors sharing a native slot follow that role. Additional VIII roster rows require the extended roster option in the source. |
