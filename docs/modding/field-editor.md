# Field editor

Open **Tools → Field editor** in the launcher with a Classic installation selected. Under **Menu → File**, choose **Open field** and search by map name or number. **New mod** creates a package in a mods directory. **Open mod** takes the folder containing its `mod.json`. Use the same package for all the fields that take part in an event.

**Ctrl+O** opens the same field picker. With an empty search, your eight most recent fields from this installation appear first.

| Workspace | What to do there |
|---|---|
| **Field** | Click a character on the field or open **Objects** and filter its list. Drag a destination on the walkmesh with **W**, rotate with **E** and frame the selection with **F**. Hide **Properties** for a larger view. |
| **Cutscene** | Open the scene picker and search by an actor or a line of dialogue. Select an action to inspect its participants, conditions or source. Follow a choice to see what the selected answer runs. |
| **Code** | Work with the field source across the window. Use **Ctrl+F** to find a reference and **F5** to compile and play the current draft. |

## Add a character with a conversation

1. Open a field and right-click a walkable spot on the **Field** tab. Choose **Add NPC here**. You can start in a draft and choose the package later, when saving.
2. Enter a permanent ID and a display name. Search for the donor field by name or number, select a model by its thumbnail and play its idle, walking and running clips. You can also copy the appearance of an existing actor. Leave visibility unrestricted for a first test. The preview reloads and selects your new character.
3. In **Properties**, enter the first line under **Talk** and choose **Apply reply**. Saving, testing or selecting a different object also applies a pending reply. The editor creates the dialogue key and handler in a single undo step. If several actions use the same key, choose whether to copy the translations for this NPC or update the shared text. Edit other languages under **Translations**. Use **Advanced Talk** to add more actions, conditions or a question. Your commands and comments will be available when you reopen the handler.
4. Save the field with **Ctrl+S**. Start a test with **F5**, approach the new NPC and press the game's **Confirm** control. **Shift+F5** returns to the editor. After moving the NPC or revising its dialogue, **Ctrl+F5** repeats the test from the selected start.

## Edit an existing event

1. Open `bgroad_3` (226), the corridor outside the training center. Open **Objects**, select `s1`, the first student, and select the movement in its entry handler. The other student, `s2`, has a separate handler and route.
2. Select the movement destination in the inspector. Drag the target onto the walkmesh or enter its coordinates. With a turn selected you can set the direction or turn the actor toward the player. Select a model or animation instruction to change the value used by the script. **Preview pose** lets you try a model and clip on a live actor.
3. In **Cutscene**, search for a participant or a line of dialogue. Select a step and choose **Insert action**. Pick the anchor and choose whether to insert before it, replace it or insert after it. Check the surrounding steps and name the scene. **Question** opens a form for the prompt, answers and their actions. Choose the initial answer and the one selected on cancel by name. When a scene has multiple questions, select a question in the scene or search for the line to edit its answer paths. A diamond (◇) marks paths that depend on game state or a later choice.
4. To extend an existing question, choose **Add answer** in its inspector. Add an optional reply and actions. You can end the conversation, follow the original first answer or transfer to a different field. Choosing a destination again replaces the final transfer. Place any actions that should run before leaving above that transfer. For a question with unsupported control flow, open the code.
5. Under **Menu → Edit → Mod changes**, expand an actor's handler and the specific change to compare original instructions with the authored actions. Use **Go to change** or **Revert change**. Before reverting or removing an NPC, review the linked text keys. Unused translations are kept by default. In **Menu → Edit → Mod dialogue**, search for a key, text or reference and filter for unused keys to delete them. Links to other fields in the package open their changes. **Ctrl+Z** and **Ctrl+Y** undo and redo field edits. In the source editor they undo and redo typing.
6. **Save field** (Ctrl+S) writes the current field. If you change a shared world variable’s initial value, review the affected fields before confirming. They are saved together, including their other pending edits. Undo more recent edits on those fields before undoing the shared change. **Save all** (Ctrl+Shift+S) saves every modified field in the package together. The number beside **Save all** counts the unsaved fields. Closing the editor or switching packages lists them before you decide whether to save. A field script package stores anchored edits under `field-scripts/`. Memoria applies them to the corresponding program in the player's installation. Contributions that touch distinct instructions can share a field. Incompatible anchors or overlapping edits produce a diagnostic naming the package and field.

In **Code**, place the caret on a command or find a reference with **Ctrl+F**. Choose **Menu → View → Show selection on field** or **Show selection in cutscene**. The editor maps commands back to their actors and scene actions, including commands moved by a mod. Package NPC handlers open in the NPC properties. Use **Ctrl+Enter** to apply code. When switching fields, choose **Apply and continue**, **Discard text** or **Cancel**. Failed compilation keeps the text open. The error panel lets you copy the message and revisit the reported line or editing context. Use **Dismiss** to close the panel.

To borrow a model from another field, open the actor's presentation settings in the inspector. Choose its source field, model and animation. You can also choose a battle enemy, adjust its scale and restrict the replacement to a value of a world variable. Switch between the original and modified scene to compare. Use **Copy mod** to make a writable copy when starting from a bundled example.

For an existing multi-actor scene, try `bg2f_22` (142). Open **Cutscene** and look for the magic demonstration involving `walkman`. The two answers in message 70 have different consequences. The student's request to Squall lets his own script continue, while his request to the teacher waits for the teacher to finish. Choose a participant or an action to inspect the called handler. Conditions and unrecognised source fragments keep their script locations.

To edit another language's version of the same event, use **Menu → File → Field script resource**. Select the matching language and the installation containing its field resources. Review the proposed target operations when carrying the current variant across. The editor can use an installed Remastered archive as a source of localized scripts while you work on a Classic package. Save the variant and return to the installed Classic field for a gameplay test.

## Try a world state

Open the arrow next to **Test** to choose a profile. Use **Menu → Run → Test profiles** to create, edit or copy one. Choose the active party and the original game variables read by the scene. The early corridor encounter uses the story value at word 256 and the students' progress flags. During play the game starts events according to the profile's progress, party and entry point.

A standalone Memoria save or an original PC `.ff8` slot can supply a profile's world state. Resume it to inspect the saved field, or select **Enter the selected field with the save's progress** and change the party, variables or starting position for a fresh entry. An original PC slot uses the game's normal save-load initialization. The editor runs from a temporary copy and preserves the selected file.

To reproduce the first student encounter, create a fresh profile on `bgroad_3`. Set the story to **17**, select **Squall** as party leader and set byte **434** to **16**. For a reproducible starting point, use triangle **186**, coordinates **1234, 76, −242** and direction **192**. Save the profile and run it again to try the other reply. A value of **24** at byte 434 represents a visit after the students' original escape. On that visit both students are already standing in the corridor.

**F5** stages all open fields in an isolated copy and starts the game using the selected profile. Click inside the viewport to use game controls. **F11** toggles fullscreen. **Ctrl+F5** repeats from the same start. **Shift+F5** stops the game and returns to your edit. Use **Save all** before distributing a multi-field event.

Open the arrow next to **Test** and choose **Test dialogue language** to try the package's translated lines. For example, choose **Русский** to play Russian mod dialogue on an English field script. Repeating the test remembers the chosen dialogue language along with its starting state.

## Give the mod its own state

Under **Mod changes → Add**, choose **Declare a variable**. Give it a name, an initial value and a scope. Choose **World** for progress shared between fields or **Field instance** for state used during a visit. The package ID namespaces both scopes, so two packages may both declare `rescueStage`. Keep the ID stable when distributing updates.

Use **Add state** to label values such as “Invited”, “Accepted” and “Reward received”. In a scene, **Set variable** assigns a value and **Condition** provides two branches. Both forms let you select a state by name. Under **Cutscene → ⋯ → Variables**, expand the read and write counts to locate references. Reuse an existing world variable when declaring it on another field.

**Transfer** searches by location or number. Choose a point on the destination walkmesh, select a floor when several overlap and drag the ring to turn the arrival arrow. Check event-dependent locks in play. **Battle** searches by enemy name, model or formation number. Add separate actions for victory, defeat and retreat. A defeat branch runs only when the game returns to the field. For a reward, put **Give card** inside the victory branch. Choose **Give only once** and give the receipt flag a unique name. Use the same flag for a later retry. The flag changes only after a successful handover.

Use **Set a variable on entry** for a handler assignment or **Run this action conditionally** to test a value before a selected action. To work through a cross-field example, open the bundled **Training Center Rescue** package. Follow the first student's request in `bgroad_3`, then open `bgmon_6` (219) for the encounter and card handover. The package keeps its translations beside its event changes. It is disabled by default for ordinary play.

In the clearing's **Code** view, look for `StartBattle` to find the encounter. The script starts formation **61**, calls `ReadBattleResult` and checks for native result **4** before calling `AddCard` with card **35**. If the inventory is full, the package remembers the pending card. Speaking to the student after freeing a slot completes the handover. The two operations and the inventory result check can be reused with different encounter and card IDs in another field.

Follow [Build a two-field encounter in the editor](field-editor-rescue.md) to work through the invitation and the card handover in a new package. See the [native field package format](field-mods.md) for actor presentation, discovery, ordering and refresh.
