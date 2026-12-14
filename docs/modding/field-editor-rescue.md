# Build a two-field encounter in the editor

The early visit to Balamb Garden's training center spans two fields. `bgroad_3` (226) owns the running students and their invitation. `bgmon_6` (219) owns the clearing, the battle and the handover. Open **Tools → Field editor**, then **Menu → File → New mod**. Give the package its own stable ID.

## Plan the entrances

Open field 226 and find the entry handlers of `s1` and `s2`. Follow their movement actions in **Cutscene**. Keep the existing story and first-visit checks. Insert the invitation at the end of the first student's run. Give the second student's arrival its own condition so that only one student comes running. Preserve the stock behaviour outside the changed visit.

In the package, declare a **World** variable called `rescueStage` with initial value 0. Both fields can read it. A useful set of values is 0 for the invitation, 1 for refusal, 2 for the escort, 3 for a reward waiting for inventory space and 4 for a completed handover. A separate value can record a retreat. **Field instance** variables suit temporary actions that reset when the player enters again.

## Write the invitation and its branches

1. In the corridor's dialogue bank, create keys for the invitation, acceptance and refusal. Select the arrival action in the student's handler and choose where to insert the invitation. In the scene composer add the invitation, then choose **Question…**. Enter the prompt and name the answers **Help** and **Decline**. Under **Help**, add the acceptance line and set the World variable `rescueStage` to 2. Under **Decline**, add the refusal line and set it to 1. Select **Help** as the initial answer and **Decline** for cancellation.
2. Expand **Dialogue key** to name the question `question`. Confirm the form to generate the branches. Translate the question in the dialogue bank, keeping the prompt on the first line and the two answers in the same order. The following equivalent example uses short labels for readability.

   ```text
   say invitation
   ask question 1 2 1 2
   if-result eq 0 decline
   say agree
   set global rescueStage 2
   jump endChoice
   label decline
   say refuse
   set global rescueStage 1
   label endChoice
   ```

   In the command view, the four numbers after the question key specify the first answer line, last answer line, initial cursor and cancel line. The prompt occupies line 0. **Help** is on line 1 and **Decline** is on line 2. The result counts from the first selectable line, so **Help** returns 0 and **Decline** returns 1. The last argument of `if-result` is the **otherwise** destination. Here **Help** continues to `say agree`. **Decline** and cancellation jump to `decline`. The battle and inventory checks below use the same **otherwise** convention.

3. Give each branch its own movement before it rejoins the handler. For refusal, send the student towards the instructor's exit, hide him on arrival and return player control. For acceptance, have the student start running and request the leader's escort handler. **Continue** lets the two move together. **Wait for return** lets a subsequent action depend on the target reaching its destination. Transfer to field 219 from the escort branch.
4. Open **Field** to place characters and adjust their movements against the walkmesh. To introduce another participant, right-click the ground and choose **Add NPC here**. A new character can have its own Talk handler even if the donor model belongs to an existing student.

In the Cutscene view, select an answer by name to inspect its actions in script order. Use **Edit question and answers…** to reopen a generated question while its branch structure is intact. A diamond marks checks that need game state or a later choice. The preview includes both possible outcomes of those checks. For an original two-answer question that offers **Add answer**, you can enter an optional opening reply and add actions from the same palette. Choose whether to finish the conversation, continue along the named original route or transfer to a different field. The original options and cancel behaviour stay in place.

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
