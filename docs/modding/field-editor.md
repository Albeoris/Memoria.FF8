# Field editor

Open **Tools → Field editor** in the launcher with a Classic installation selected. Search by map name or number. Choose **Open mod** and select the package folder containing `mod.json`, or choose **Create mod**, select a mods directory and give your package a stable ID. A package can contain changes to several fields.

## Edit an existing event

1. Open `bgroad_3` (226), the corridor outside the training center. Under **Objects and scenes**, select `s1`, the first student, then **On entry** and **Moving destination**. The other student, `s2`, has a separate handler. Editing one route leaves the other available for independent changes.
2. Select the movement destination in the inspector. Drag the target onto the walkmesh or enter its coordinates. With a turn selected you can set the direction or turn the actor toward the player. Select a model or animation instruction to change the value used by the script. **Preview pose** lets you try a model and clip on a live actor.
3. Keep the movement selected and choose **Add → Ask a question after this action**. Enter the prompt, two choices and their replies. The student can now speak when he reaches the new destination. **Mod changes** lists the edits and lets you return to their handlers. **Undo** and **Redo** work on the field draft. The **Code** tab opens the field program in the same workspace. Apply edited source to compile it and return to **Scene** to inspect the result.
4. Choose **Save field** to write the field contribution. A field script package stores anchored edits under `field-scripts/`. Memoria applies them to the corresponding program in the player's installation. Contributions that touch distinct instructions can share a field. Incompatible anchors or overlapping edits produce a diagnostic naming the package and field.

To borrow a model from another field, open the actor's presentation settings in the inspector. Choose its source field, model and animation. You can also choose a battle enemy, adjust its scale and restrict the replacement to a value of a world variable. Switch between the original and modified scene to compare. Use **Copy mod** to make a writable copy when starting from a bundled example.

## Try a world state

Choose **Test profiles** to create, edit or copy a profile. Choose the active party and the original game variables read by the scene. The early corridor encounter uses the story value at word 256 and the students' progress flags. Selecting an actor in the editor does not cause the game to execute that actor's event during play.

A standalone Memoria save or an original PC `.ff8` slot can supply a profile's world state. Resume it to inspect the saved field, or select **Enter the selected field with the save's progress** and change the party, variables or starting position for a fresh entry. An original PC slot uses the game's normal save-load initialization. The editor runs from a temporary copy and preserves the selected file.

To reproduce the first student encounter, create a fresh profile on `bgroad_3`. Set the story to **17**, select **Squall** as party leader and set byte **434** to **16**. For a reproducible starting point, use triangle **186**, coordinates **1234, 76, −242** and direction **192**. Save the profile and run it again to try the other reply. A value of **24** at byte 434 represents a visit after the students' original escape. On that visit both students are already standing in the corridor.

**Play** starts the game using the selected profile and a staged copy of the draft. Click inside the viewport to use game controls. **F11** toggles fullscreen. **Stop** returns to the editor. Save your changes when you want them available outside the editor.

## Give the mod its own state

Under **Mod changes → Add**, choose **Declare a variable**. Give it a name, an initial value and a scope. Choose **World** for progress shared between fields or **Field instance** for state used during a visit. The package ID namespaces both scopes, so two packages may both declare `rescueStage`. Keep the ID stable when distributing updates.

Use **Set a variable on entry** for a handler assignment or **Run this action conditionally** to test a value before a selected action. To work through a cross-field example, open the bundled **Training Center Rescue** package. Follow the first student's request in `bgroad_3`, then open `bgmon_6` (219) for the encounter and card handover. The package keeps its translations beside its event changes. It is disabled by default for ordinary play.

In the clearing's **Code** view, look for `StartBattle` to find the encounter. The script starts formation **61**, calls `ReadBattleResult` and checks for native result **4** before calling `AddCard` with card **35**. If the inventory is full, the package remembers the pending card. Speaking to the student after freeing a slot completes the handover. The two operations and the inventory result check can be reused with different encounter and card IDs in another field.

See the [native field package format](field-mods.md) for actor presentation, mod discovery, ordering and refresh.
