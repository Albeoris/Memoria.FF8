# Cross-world play in VII, VIII and IX

Select each installed game in the launcher before starting. Open **Cross-world** in the VIII New Game settings or on the VII or IX title screen. During play use **F2** and choose **Cross-world** in the VII or VIII Debug Room. In IX the same binding opens the editor directly. VII also offers this action in the party menu.

1. Choose a destination with Left or Right. A check mark identifies a world with saved state. Choose the current world to edit its party without leaving the story.
2. Optionally select **Choose one save**. Supported sources include a combined session, a Memoria VIII gameplay save, a Memoria IX save, a supported VIII PC save or a supported VII PC bank. Select one of the 15 slots for a VII bank. Original IX platform saves are outside this importer.
3. Move to a story role and use Left or Right to select a guest. Assigning a guest to another role releases the old assignment in that world. Characters from both other games can join the same party. With VII selected and VIII already present, Tab opens the detailed VIII portrait and animation review.
4. Choose **Apply**. The first visit starts the native opening. Later visits resume that world's own event and map state. **Cancel** discards the draft. **Reset this party** only clears the destination's substitutions.
5. Save with the active game's Memoria save action. The resulting file contains the whole journey. Continue with the most recently written file. Older slots remain independent snapshots. To open another world's file, use **Choose one save** on the title screen.

For example, use Squall and Cloud in IX. Choose VIII in the editor, acquire a Guardian Force and junction it in VIII, then return to IX and save. Squall uses the updated source record. A new Guardian Force contributes through supported junctions and growth. Calling its original summon sequence in IX remains a separate capability.

## State ownership

| State | Owner and update |
| --- | --- |
| Story, event instructions, RNG, map, progression flags, role membership | Each native continuation. Story commands refer to local roles. A visitor never follows a second world's substitutions. |
| Characters | A pair of game and native roster slot. The same guest can visit two different worlds. HP, MP where applicable, supported persistent conditions and awarded growth update the source record. |
| Equipment and resources | The owner's equipment, learned abilities, materia, junctions, magic stocks and Guardian Forces stay with their native records. Edit them in their own world. The existing VIII party interface in VII remains available. |
| Loot, gil, key items and ordinary consumables | Kept by game. A host potion spent on a guest reduces that host's stack. Native inventory numbers from different games are unrelated. Special VII/VIII transactions keep their existing explicit payment rules. |
| Saves | A single container carries up to three continuations. A journey with one active world may attach one disjoint source. A source containing the current world can be opened from the title as a whole. Loading a separate save during play does not merge it with the current party. |

A role assignment can initialize an unvisited world to obtain its native roster before the opening event advances. This counts as adding the world. Choose an existing file **before** applying the first mixed party if its progress is needed. The editor cannot merge a second independent save, even for one additional recruit.

The editor needs a resumable state. Finish battles, pending rewards and blocking interactions first. A transfer prepares a new process and waits for it to be ready before retiring the current one. Save explicitly to keep a durable copy. Exporting a platform-native save projects only the representable native world.

## Engine boundaries

The shared application owns selection, the directed roster, preparation, saved-world routing and transfer. The combined codec reads earlier VII/VIII envelopes and uses version 2 for IX, new mapping directions or an attached source. Older builds cannot safely read those files. Native providers retain ownership of archives, field event instructions, battle timing, target rules and growth. A guest adapter reads the native record, supplies the host's combat interface and publishes the resulting state back to the owner.

The renderer receives posed meshes from the source provider and submits them in the host scene. Field and battle resources, skeletons and animation identifiers remain game-specific. The existing VIII-in-VII retargeter continues to serve that pair. The new adapters share geometry submission and texture infrastructure with the host. There is no second simulation of a visiting character's home field.

## Temporary limitations register

| ID | Boundary | Current behavior |
| --- | --- | --- |
| CW-01 | Elements | Fire, ice, lightning, earth, water, wind and holy share identities. Poison as an element belongs to VII and VIII. VII gravity and IX shadow have no universal counterpart. Poison as a condition is independent. |
| CW-02 | Status identities | The VII/IX table pairs death, sleep, poison, confuse, silence, haste, slow, stop, mini, gradual petrify, petrify, regen, protect, shell, reflect, doom, berserk and blind. VIII uses the existing VII conversion and separate zombie and float handling with IX. Only persistent native bits are written back. |
| CW-03 | Conditions without a full translation | IX venom, virus, trouble, easy kill, auto-life, heat, freeze, vanish, trance and jump, VII sadness, fury, frog and shield, and VIII-specific conditions such as curse need individual rules. Host-local low HP, guarding and row state follow the host. Untranslated persistent data stays in the source. |
| CW-04 | Abilities | Ordinary attacks, host items and compatible spells use host timing and calculations. Where a host spell is selected, the operation, element, conditions and rank within the learned set determine the candidate. Missing tiers can change relative power. Source MP or stock is charged for a supported cast. Unsupported commands are omitted or disabled. |
| CW-05 | Special processes | New bridges do not reproduce the full set of Limits, Trance, Draw, Blood Magic, summons, linked materia, random targeting, multi-contact actions or character-specific commands. The established VIII-in-VII features are separate. |
| CW-06 | Progression and defenses | Host awards feed native growth rules. Reward scales, reach, status timing, target groups and fractional elemental resistance can differ. VIII stock spending can affect maximum HP immediately. Other derived combat stats may refresh at the next encounter. |
| CW-07 | Menus and inventories | Host consumables and recovery can target guests. There is no universal item conversion or guest equipment editor. Use the owning world for equipment, support abilities, materia, Guardian Forces and junctions. Field casting by guests and special recovery operations have partial coverage. |
| CW-08 | Presentation | Standard actors use source movement, attack, hit reaction and knockout clips where available. Host contact timing and clip duration can differ. Bespoke gestures, attachment visibility, costumes, world-map avatars and minigame actors have incomplete coverage. Dialogue, portraits and role names can still refer to local characters. |
| CW-09 | Save boundaries | Do not change parties inside a battle. Arbitrary live guest battles are outside the portable save contract. Use an ordinary field save after results. The IX quick slot and VII and VIII banks keep their own paths. Separate copies do not synchronize automatically. |
| CW-10 | Roster availability | The editor maps native slots. Temporary actors sharing a slot follow the native slot identity. Additional VIII roster rows require the extended roster option in the source. |
