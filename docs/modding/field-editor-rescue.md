# Build a two-field encounter in the editor

The early visit to Balamb Garden's training center spans two fields. `bgroad_3` (226) owns the running students and their invitation. `bgmon_6` (219) owns the clearing, the battle and the handover. Open **Tools → Field editor**, then **Menu → File → New mod**. Give the package its own stable ID.

## Plan the entrances

Open field 226 and find the entry handlers of `s1` and `s2`. Follow their movement actions in **Cutscene**. Keep the existing story and first-visit checks. Insert the invitation at the end of the first student's run. Give the second student's arrival its own condition so that only one student comes running. Preserve the stock behaviour outside the changed visit.

In the package, declare a **World** variable called `rescueStage` with initial value 0. Both fields can read it. A useful set of values is 0 for the invitation, 1 for refusal, 2 for the escort, 3 for a reward waiting for inventory space and 4 for a completed handover. A separate value can record a retreat. **Field instance** variables suit temporary actions that reset when the player enters again.

## Write the invitation and its branches

1. In the corridor's dialogue bank, create keys for the invitation, question, acceptance and refusal. In the question put the prompt on its first line, acceptance on the second and refusal on the third. Fill in the language versions in the same order. Keep the same keys when revising the wording.
2. Select the arrival action in the student's handler. Choose **Insert action** and set the insertion point relative to the selected action. In the scene composer you can insert commands using the palette or type their text. The following fragment selects between two answers. The four numbers after the question key mean first option, last option, initial cursor and cancel option.

   ```text
   say invitation
   ask question 1 2 1 2
   if-result eq 1 decline
   say agree
   set global rescueStage 2
   jump endChoice
   label decline
   say refuse
   set global rescueStage 1
   label endChoice
   ```

   The last argument of `if-result` is the **otherwise** destination. Here an answer of 1 continues to `say agree`. The other answer jumps to `decline`. The same convention applies to the battle and inventory checks below.

3. Give each branch its own movement before it rejoins the handler. For refusal, send the student towards the instructor's exit, hide him on arrival and return player control. For acceptance, have the student start running and request the leader's escort handler. **Continue** lets the two move together. **Wait for return** lets a subsequent action depend on the target reaching its destination. Transfer to field 219 from the escort branch.
4. Open **Field** to place characters and adjust their movements against the walkmesh. To introduce another participant, right-click the ground and choose **Add NPC here**. A new character can have its own Talk handler even if the donor model belongs to an existing student.

## Stage the clearing and pay once

Enter the clearing scene when `rescueStage` equals 2. Position the rescuer, the trapped student and the enemy. Use actor presentation to pick the model for each role. For the dinosaur, choose battle enemy model **51**. Use **Start battle** to launch formation **61**. The actor visible on the field and the enemy used by the battle are separately selectable resources.

After the battle, read its result before issuing the reward. A normal victory returns **4**. A successful **Give card** returns **0**. Card **35** is T-Rexaur. In the following fragment, the dialogue keys refer to the current field's dialogue bank.

```text
battle 61 0
native BATTLERESULT
if-result eq 4 retreat
give-card 35
if-result eq 0 collectionFull
set global rescueStage 4
say reward
jump returnToHall
label collectionFull
set global rescueStage 3
say collectionFull
jump returnToHall
label retreat
set global rescueStage 5
say retreat
label returnToHall
```

Add the field transfer or continuation at `returnToHall`. In the corridor student's Talk handler, offer the pending card only while the stage equals 3. On success, advance to 4. In the Russian version of `reward`, give the student's reason for handing over the card: «Видеть её не могу».

## Test each path

Save both field contributions. Create a test profile on field 226 with story 17, Squall as leader, byte 434 set to 16, and triangle 186 at (1234, 76, −242), facing 192. Run **F5**. First refuse, check where the student runs and confirm that Squall can move. Repeat from the same start with **Ctrl+F5** and accept. Follow both characters to the clearing, win the battle and check the card inventory. Re-enter the corridor and speak again to check that the handover only happens once.

Also test the original return visit with byte 434 set to 24 and the authored invitation both before and after the story gate. For a multilingual release, verify the patches against each applicable original script. Japanese and English can have different anchors for the same event. Keep translated dialogue under shared keys. When carrying a change into a new resource variant, review the target handler and operation in the editor. An ambiguous match needs an explicit anchor in that resource.

Open **Menu → File → Mod properties** to enter the descriptions players see in the launcher. Each language can have its own description. In **Mods**, enable the authored package before trying it in an ordinary game. Enable one version of the training center encounter at a time because they edit the same original events.

See the [field editor overview](field-editor.md) and [package format](field-mods.md).
