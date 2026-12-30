# Cross-world play in VII, VIII and IX

Select each installed game in the launcher before starting. Open **Cross-world** in the VIII New Game settings or on the VII or IX title screen. During play use **F2** and choose **Cross-world** in the Debug Room in any of the three games. VII also offers this action in the party menu.

1. Choose a destination with Left or Right. A check mark identifies a world with saved state. Choose the current world to edit its party without leaving the story.
2. Optionally select **Choose one save**. Supported sources include a combined session, a Memoria VIII gameplay save, a Memoria IX save, a supported VIII PC save or a supported VII PC bank. Select one of the 15 slots for a VII bank. Original IX platform saves are outside this importer.
3. Pick a story role. Left and Right cycle through guests. **Confirm** or a click opens a gallery of portraits from the installed worlds. Move with the arrows and switch between games with Tab or Page Up and Page Down. Confirm a portrait or click it to assign the guest. Choose **Original** to restore a single role. Cancel returns to the list without changing that role.
4. Open **Guest inventory** to edit the owner’s loadout or use a field item or spell. Select a visiting character, then the native action. Cross-party recovery also lets you select another guest. A group action shows its eligible recipients. Confirm once. Changes stay in the draft until you apply the party.
5. Choose **Apply**. The first visit starts the native opening. Later visits resume that world's own event and map state. **Cancel** discards the draft. **Reset this party** only clears the destination's substitutions.
6. Save with the active game's Memoria save action. The resulting file contains the whole journey. Continue with the most recently written file. Older slots remain independent snapshots. To open another world's file, use **Choose one save** on the title screen.

The list shows each story role on the left and its visitor on the right. The small second portrait in the gallery shows the role the visitor already occupies. Reassigning a visitor releases that role in the destination world. Characters from both other games can join the same party. With VII selected, press Tab **from the list** to prepare the VIII roster and open its detailed portrait and animation review.

For example, use Squall and Cloud in IX. Choose VIII in the editor, acquire a Guardian Force and junction it in VIII, then return to IX and save. Squall uses the updated source record. A new Guardian Force contributes through supported junctions and growth. Compatible summons in IX use the Guardian Force’s own HP, charge and growth. In VIII, the Card binding switches single and group targeting for a compatible guest spell. A finite All counter is spent only on a group cast.

Importing a separate VIII or IX save into an active VII game keeps VII's turn-based battle setting. Automatic enemy integration records a crossing when you travel directly from an active VIII game to VII. Preparing the VIII roster, importing its save or returning from IX does not count as that crossing. Visiting combatants can still require the integration package independently.

## Naming a visitor

When Barret takes Steiner’s role in IX, the introduction offers Barret’s saved name. Confirm it to keep that name, or type another name to use in IX. **Default** restores the visitor’s name from VII. Character tags in dialogue, party menus and combat show the chosen name. Literal names embedded in authored text stay as written.

The combined save keeps a visitor’s chosen name with the destination role and its specific visitor. Changing that assignment clears the name for that role. A visit to another world leaves this choice intact. The visitor’s home record keeps its own name. Visitor names can contain up to 20 text elements. Native characters retain their game’s naming rules, including the eight-character input limit in IX.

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

Rendering uses the host scene and the visitor’s meshes and textures. In IX field scenes, VII and VIII visitors follow the current pose of the story actor. The renderer maps the sampled joints onto the visitor’s skeleton, preserving its limb lengths and the host’s attachment axes. This keeps scripted gestures and held props in step with the event animation, including a held frame. The host runs the event script.

## Compatibility register

The entries describe supported behavior and the remaining boundaries. A condition without a shared mechanic retains its source identity. The editor never grants a second independent inventory to fill a missing capability.

| ID | Area | Coverage and remaining boundaries |
| --- | --- | --- |
| CW-01 | Elements | Fire, ice, lightning, earth, water, wind and holy share identities. Poison as an element belongs to VII and VIII. VII gravity and IX shadow have no universal counterpart. A fractional HP operation can exist without a matching element. Multi-element selection and defense stacking follow the host. |
| CW-02 | Status identities | Direct reversible maps connect each pair, including zombie and float for VIII and IX. Each provider writes only its own persistent bits. Equipped attack rates, immunities and persistent bits are distinct. |
| CW-03 | Source-only conditions | VII Sadness modifies damage taken and Fury modifies accuracy in VIII and IX. They also affect the source Limit gauge. IX Virus still affects eligibility for rewards. Other conditions without an equivalent timer, reaction or cure include IX Venom, Trouble, Heat and Freeze, VII Frog and Shield, and VIII Curse. Unmapped persistent bits remain with the owner. |
| CW-04 | Abilities | Host profiles bind source operations, elements, status masks and ranks. Cures can omit unsupported conditions. An offensive status must be representable in full. Different spells can use the same installed operation with independent prices, targeting and counters. Missing host operations, unsupported formulas or exhausted host command slots can still prevent a cast. The menu shows unavailable commands. |
| CW-05 | Special processes | See the command table below. Individual transformations, interactive VII Limit minigames, some support reactions and missing monster data still restrict commands. Enemies without MP cannot supply MP Absorb. Angel Wing tactics in IX score compatible spell contacts. The forecast gives no credit for a reflected spell's possible destination. |
| CW-06 | Progression and defenses | Native awards update characters, materia and GFs. Spending VIII stocks in IX refreshes junction stats. GF caps are applied per contact. VIII party replacements retain the guest's HP, MP, gauge, statuses and remaining charges. Retired party members do not gain AP. VIII junction defense uses the source's first-element or average rule in all three worlds. In IX, a scripted affinity change or an element absent from VIII uses host defenses. Reach, reward scales, damage and status timing remain host-dependent. |
| CW-07 | Menus and inventories | Guest inventory exposes equipment, materia, commands, abilities, supports, GFs, junctions and recovery where the owner supports them. Cross-party recovery debits the source once and keeps unmapped status bits. VII field items restore a visitor's HP and, for IX, MP. Order changes the IX visitor's own row. VIII has no MP pool. When preparing VIII guests for VII, recovery uses the HP limit from the equipped bracelet or the starting equipment before the first visit. Group use requires a supported group item or spell. Key items, currency, shops and crafting stay local. |
| CW-08 | Presentation | The source provides poses, gear, portraits, selected action gestures and the IX Trance body where available. Host contact timing drives gesture playback. VII supports visiting riders on the highway and snowboard. The snowboard keeps the VII board and transfers its rider's motion to the visiting model. Vehicles with a baked-in driver, some minigame attachments, embedded dialogue names and actions without a corresponding clip still use local presentation. |
| CW-09 | Save boundaries | Switching waits during battle. Save after results. The IX quick slot and VII and VIII banks keep their own paths. Independent copies do not synchronize or merge. Live combat is outside the portable player-save contract. |
| CW-10 | Roster availability | The editor can prepare an unvisited world for selection. Temporary actors sharing a native slot follow that role. Additional VIII roster rows require the extended roster option in the source. |

## Visiting battle commands

| Source and host | Player actions and resource ownership |
| --- | --- |
| VII in VIII and IX | Learned Limits use the same source gauge, activation and payment rules. Supported summon and spell records use their own MP, All and Quadra Magic counters. Linked theft, HP Absorb and Added Cut use committed contacts. Weapon commands include Sense, Mug, Steal, Deathblow, Slash-All, Flash, Double Cut and Four Cut where their operations are available. |
| IX in VII and VIII | Trance can replace normal commands with Jump, Cook or Dyne variants. Double Magic can select two different spells and targets. In VIII choose the first target, then the second spell and target. Each completed cast pays its own MP. Throw debits the shared IX weapon stack once. Jump uses the source delay and returns the actor on landing. Eligible weapon skills, Scan and counter-based attacks read IX records. |
| VIII in IX | Compatible GF summons use charge, Boost, mixed ally and enemy contacts and Howl. Crisis selection, learned Blue Magic and Combine read VIII progress. Renzokuken uses VIII trigger windows before impact. Duel and Shot use timed input. Shot consumes VIII ammunition on firing. Slot supports rerolls and the source card mode. A deal advances the saved RNG once. Canceling a started selection spends the turn without learning a spell. Angel Wing supports stock, weapon tables and tactics without consuming stock. KO ends the mode and its added immunities. |
| Angel Wing tactics in VII and IX | Both hosts use the VIII planner. They sample their own damage, healing, revival and status changes on detached targets, then recheck the next spell after impact. Forecasts leave the encounter RNG, inventory and queue untouched. |
| VIII in VII and IX | Inventory, junctions, magic stocks, GF state and learned actions stay in the VIII continuation. Combine and Angel Wing each require their own known story flag. Draw in IX uses a living monster's Blue Magic entry only if an VIII spell matches its operation, element, statuses and tier. The monster has no additional Draw resistance slot. Draw Stock and Draw Cast are separate choices. This mechanism cannot invent a GF reward. |

In VII, IX weapon attacks respect Healer and Long Reach. Steiner can use Magic Sword with Vivi's learned spells when both are deployed and able to act. If Vivi becomes unavailable before impact, the attack is canceled without spending MP. Successful Steal and Mug actions by IX visitors add to the IX theft count at settlement. Thievery reads the updated count on entry to the next battle.

Eat and Cook require an eligible monster record and the correct remaining HP. The host checks immunity and the formation's Devour rules. A monster without an IX ability assignment cannot teach Blue Magic. VII supplies no independent Flying category for Throw. Attacks based on IX counters read the counters on entry to battle.

The host owns the action queue. A proportional attack carries its exact numerator and denominator until the target's HP is known. A pure status change has no implicit weapon damage. A spell slot identifies a menu choice, while the installed action identifies the operation that executes it. Internal continuations retain choices, targets, airborne delays and resource debits. At settlement each inventory accepts only debits available to actual participants. A story role grants neither its weapon bonuses nor a copy of its magic stocks.
