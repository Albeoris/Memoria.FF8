# FINAL FANTASY IX

The experimental FFIX runtime reads a Windows x64 Steam installation in place. Select the directory containing `StreamingAssets` and `x64/FF9_Data`. Keep the original data, managed metadata and effect plugin together. The distribution contains no FFIX data or effect library.

## Play and save

Open **FINAL FANTASY IX** in the launcher. Select the game folder, choose **New game language** and start the game. The launcher can detect installed copies and set up the media tools used for movie playback.

On the title screen, use up or down and **Confirm** to choose **New Game**, **Continue** or **Cross-world**. **New Game** starts the opening in the selected language. **Continue** opens the save browser. Choose a quick save, a numbered Memoria slot or an original Steam record. **Cancel** returns to the title. The launcher's **Continue from the FFIX quick save** checkbox skips the title and opens the save directly.

Use the configured movement, confirm, cancel, menu, pause, speed and save bindings. The Save action writes the active journey, including any linked worlds. The default destination is `ff9/quick.ffsave` under the application's saves directory. Keep backups before trying different routes. Use **Cross-world** on the title screen or **F2** → **Cross-world** in the Debug Room during exploration to [choose other worlds and visiting characters](cross-world.md).

At a moogle, choose **Save** to open the same browser in save mode. The **Save Menu** and **Load Menu** bindings open it during play. Use left and right to switch between 100 Memoria slots and two groups of five original banks with 15 slots each. Confirm again to overwrite an occupied slot. Use **Transfer** to copy a standalone game between formats.

- Memoria slots retain the exact event position, random state, battles and any linked worlds. The quick save remains separate.
- Original Steam records resume at map entry. Use a regular field save point or the world map. Save linked worlds to Memoria. To bring an original game into Cross-world, transfer it to a Memoria slot first.
- Native access requires the original save API in a recognized Steam player assembly. The browser uses the Steam save file under the current Windows profile. Replacing a bank retains the previous file with a `.bak` suffix. Slots with extra mod data cannot be overwritten.

During story movies, press **Confirm** to show the skip prompt. Hold **Cancel** for one second to skip the movie.

### Party menu

The command column contains **Item**, **Ability**, **Equip**, **Status**, **Order**, **Card** and **Config**. Press **Select** for help. Shoulder buttons turn list pages or change the selected character on a character screen.

- **Item** opens **Use** when you have items. Press **Cancel** for **Arrange** and **Key**. Manual arrangement takes two selections. Read a key item's description to clear its new marker.
- **Ability** lets you use field magic and equip support abilities. For spells that allow it, toggle the entire party with a shoulder button. **Card** switches between the command rows of **Ability** and **Equip**.
- **Equip** shows the effect of replacing gear. Choose **Off** to remove a piece of armor. **Status** opens additional sheets with **Confirm**. Close the sheets to change characters.
- **Order** swaps two positions, including vacant slots. Select the same member twice to change rows.
- **Card** displays the album. Cycle through duplicates with the shoulder buttons. Discarding a card requires confirmation.

At a shop choose **Buy** or **Sell**, select an item and confirm the quantity. Left and Right adjust it by one, Up and Down by ten. **Cancel** steps back through those choices. Synthesis shops open on the recipes. Weapon shops show the comparison for each available party member.

### Party settings

Open **Config** in the party menu. Use Up and Down to select a row and Left or Right to adjust it. On **Controller**, choose the keyboard or gamepad and press **Confirm** to edit the bindings.

Music and effects have separate mute switches for IX. Turning a muted channel back on restores its volume. If the shared volume was zero, enabling the channel sets it to 100%. The movement setting chooses the default pace. Hold **Cancel** to switch between walking and running when the field permits it. The field message slider affects newly opened pages unless the script supplies an explicit speed.

Cursor memory, battle speed, vibration and input bindings use the shared host settings. Loading a slot keeps the current settings.

**ATB** in Wait mode suspends the battle clock while you select an ability, an item or a target. Actions already in progress can finish. **Battle Camera** controls optional camera angles. **Skip Battle Camera** shortens the opening of random encounters. **HERE Icon** controls the automatic field marker. You can still press **Select** to locate the character. **Window Color** switches between the gray and blue window sets immediately.

Use **Confirm** to open the controls or combat tutorial and advance through it. The controls tutorial displays your current bindings. Returning to the title screen and quitting the game both ask for confirmation. Choose **No** or press **Cancel** to keep playing.

Press Up on the first row or Down on the last row to select the boosters. Move Left or Right to choose one and confirm the warning to apply it. Master Abilities teaches abilities from available equipment. Select it again to stop automatic learning. Learned abilities remain. Max Level raises the party to level 99 with 99 magic stones. Max Gil sets the balance to 9,999,999. These changes become part of your game progress when you save.

### Tetra Master

Use the direction buttons to move across the board. When a card can attack several opponents, move to a highlighted target and press **Confirm**. On a mouse, select a card in the collection and click its preview to add a copy. Drag a card from the hand to an empty cell. Click a prize to select it and click it again to take it. Right-click to cancel a selection.

### Battle controls

The button names below refer to actions in the controls profile. The on-screen hints follow the active keyboard or controller bindings.

| Situation | Input |
| --- | --- |
| A party member is ready | Move up or down the command list. Left selects Change and right selects Defend. |
| Spell or item | Select the command and press **Confirm** to open its list. Pick an entry and confirm the target. |
| Choosing a target | Move between targets with the direction buttons. Confirm to act or cancel to go back. |
| Another party member is ready | When the next character's name appears beside **Menu**, press **Menu** to switch without spending a turn. |
| Reading a command, ability, item or target | Press **Select** to toggle help. Use the shoulder buttons to page through a list. |
| Automatic attacks | Press **Camera Right** (F or right trigger by default) during battle. Press again to resume manual control. |
| Hiding the interface | Hold **Card** when it is not assigned to a group target. |
| Choosing a target from the list | Press **Card** or one shoulder button to toggle single and group targeting for a compatible spell. Press **Cancel** to return to the list. |
| Attempt to flee | Hold both shoulder buttons together during an encounter that allows escape. |

After a victory, use **Confirm** to start or speed up EXP and AP, advance to items and gil, and finish the payout.

### Pause

Press **Pause** or **Cancel** to resume. The pause screen shows the active bindings for four toggles. The right shoulder controls speed, the left shoulder enables battle assistance, the left trigger enables 9,999 damage and the right trigger disables random encounters. Their default keyboard equivalents are G, H, D and F respectively. Some scripted battles prohibit assistance. F2 still opens the Debug Room.

## Command line

These PowerShell commands run from the distribution root. Set `MEMORIA_FF9_GAME_DIR` to the installation directory or pass `--game-dir` to each command. For a build from source, replace `.\Data\Memoria.FF8.exe` with `dotnet run --project src/Memoria.FF8.App -c Release --`. Keep standalone saves outside the source tree. They can contain data from the selected game.

```powershell
.\Data\Memoria.FF8.exe --ff9 --language US
.\Data\Memoria.FF8.exe --ff9 --new-game --language FR
.\Data\Memoria.FF8.exe --ff9 --resume "$HOME/field.ffsave" --output "$HOME/next.ffsave"
.\Data\Memoria.FF8.exe --ff9 --title --capture-frame "$HOME/title.png" --capture-after 2 --exit-after 3
```

An interactive launch opens the title. Use `--new-game` to skip straight to the opening or `--resume` to load a specific save. For interactive play, `--output` sets the quick save path available in **Continue** and used by **Save**. Timed runs, frame captures and automatic play start directly. Add `--title` to capture the title instead.

With a new game, `--language` selects US English (`US`, the default), British English (`UK`), French (`FR`), German (`GR`), Italian (`IT`), Spanish (`ES`) or Japanese (`JP`). With `--resume`, an explicitly specified language must match the save.

Both the graphical host and unattended runs accept `--mods-dir`. Add `--isolated-mods` to restrict mod discovery to that directory. For a run with just the installed game resources, select an empty directory and use both options. Use the same selection when resuming the save.

## Automatic play

For an unattended run, place `--auto-play` before `--ff9`. This runs without a window, using the installed event scripts, combat data and command timing. The controller sends gameplay input. It can stop at an unsupported operation or on defeat. A step budget limits the number of game ticks. Without a budget the controller runs until the session ends or the process stops.

```powershell
.\Data\Memoria.FF8.exe --auto-play --ff9 --language US --output "$HOME/route.ffsave"
.\Data\Memoria.FF8.exe --auto-play --ff9 --resume "$HOME/route.ffsave" --output "$HOME/next.ffsave" --max-steps 10000
```

Use a separate output file. The engine updates that file at field transitions and when the requested budget ends, including during battle. It retains the preceding save on defeat. The console reports the tick, field, battle and ending phase. Exit code 0 also covers reaching a step limit. Check the ending phase to distinguish completion. Exit code 2 reports a data or execution error during play and 3 reports game over.

The save preserves the game state. Automatic play plans a fresh path from that position after loading. During a chase, the new path can change which encounters occur.

To watch a run, place `--auto-play` **after** `--ff9`. This opens the graphical host, where pause, focus and speed settings apply.

```powershell
.\Data\Memoria.FF8.exe --ff9 --auto-play --resume "$HOME/route.ffsave"
```

## Compatibility

The automated story route targets the US resource set. Other languages have their own message banks and script offsets. Optional events and alternative party builds can lead to different encounters. The command line accepts Memoria saves. To use an original Steam record, first copy it to a Memoria slot through the save browser.

The engine reads Unity assets in `Memoria.Unity.Formats`, game-specific records in `Memoria.FF9.Formats` and installation catalogs in `Memoria.FF9.Resources`. `Memoria.FF9.Events` and `Memoria.FF9.Runtime` run the scripts and game state. Presentation uses the shared host and renderer. The original effect plugin is loaded from the selected installation for battle effects and camera commands.

## Developer checks

The [portable test selection](building-and-testing.md) runs the synthetic FFIX checks on all platforms. Run the same checks from the source root with the following command. The switch keeps the run independent of any installed game, even when the environment variable is set.

```powershell
dotnet run --project tests/Memoria.FF9.Runtime.Tests -c Release -- --synthetic
```

For a complete story check on Windows x64, select the game installation and opt in to the long run. The test starts a new US session, waits for the end of the credits, then resumes the completed save and verifies that the state no longer changes. A step limit bounds the run. Reaching the limit before the ending fails the test.

```powershell
$env:MEMORIA_FF9_TEST_STORY = '1'
dotnet run --project tests/Memoria.FF8.App.Tests -c Release -- --filter-method Memoria.FF8.App.Tests.Ff9CommandTests.InstalledStoryReachesTheEndingAndRemainsCompleteAfterResume
```
