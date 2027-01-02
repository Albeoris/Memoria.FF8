# Translating FINAL FANTASY VII

[Documentation](../README.md) / Modding

## Select a translation

Select the FFVII installation and its original resource language in the launcher. For the Russian FFRTT translation, choose English resources. The translation changes the displayed text while the game continues to use the original scripts. FFVIII keeps its own language selection.

Open the language picker in any of these places.

- In the launcher, select **FINAL FANTASY VII → Play → Language**. Choose the translation and confirm **Download and select…**.
- At the FFVII title screen, choose **Language**. Expand the target language, choose the translation and confirm **Download and apply**.
- From the same title screen, **Config → Interface & Language → Game language** opens the same picker.

Use **Refresh language catalog** if the list needs updating. Installed translations can be selected offline. To return to the original text, expand the resource language and select **Original game**. This keeps the translation installed.

You can also install a package through the Mod Catalog or place its package directory under `Mods/Memoria`. The package root contains `mod.json` and an `ff7` directory. When installing a catalog ZIP manually, use the contents of its `payload` directory. The FFVIII title screen still lets you switch installed translations under **Language → FINAL FANTASY VII**.

The next FFVII session reads the accepted translation. An existing session retains its text until you return to the title. A restored conversation can start its current page again if the text changed. The pending question and selected answer survive. Character names entered by the player and saved gameplay data stay intact.

The text layer keeps the standard fonts and current font preferences. Text drawn into a texture, a movie or a sprite is artwork. Changing a string does not redraw that artwork.

## Catalog translations

The client accepts FFVII language packages when the official language catalog and package descriptor declare the same offer. The catalog category and the native edition in the offer are both `FFVII`. The native language and locale must match the source and target languages in the FFVII localization manifest. For example, an English-to-Russian package declares the following offer.

```json
{
  "languageOffers": [
    {
      "locale": "ru",
      "label": "Russian translation",
      "option": "ru",
      "nativeVariants": [{ "edition": "FFVII", "language": "en" }]
    }
  ]
}
```

The catalog target still identifies the host and its supported editions. A standalone package installed locally only needs its FFVII manifest to identify both languages.

## Create and edit

With the FFVII installation selected, open **Mods → Create Mods → New FFVII localization**. Choose a target language, package name, output directory, format and layout. The exporter reads the original game data. New packages start disabled. Use **Convert** to switch between JSON and XLSX. Select the outer package folder.

You can also run the following PowerShell commands from the product root. Set `MEMORIA_FF7_GAME_DIR` to the installation directory and use a new output folder for each command.

```powershell
$tool = 'tools/Memoria.FF8.Localization'
dotnet run --project $tool -- export-ff7 --game-dir $env:MEMORIA_FF7_GAME_DIR --script-base en --target ru --name 'My FFVII translation' --format json --layout split --output ./MyTranslation
dotnet run --project $tool -- validate --input ./MyTranslation
dotnet run --project $tool -- convert --input ./MyTranslation --format xlsx --layout single --output ./Workbook
dotnet run --project $tool -- convert --input ./Workbook --format json --layout split --output ./Edited
```

The manifest lives at `ff7/Localization/localization.manifest.json`. Its mapping version is `ff7-1`. Use the source language selected for this installation. Keys include the language, resource group and original table identity. Preserve each key, including any controller suffix. For example, the first message of the English opening field uses `$en_ff7.field_md1stin.0`.

Edit **Target** in UTF-8 JSON or in the workbook. Keep **Source** for review. An empty target falls back to the original. A release can omit source columns and unchanged rows. Review the [package editing rules](localization.md) before distributing your translation. Do not distribute original game resources.

| Group | Contents |
| --- | --- |
| `ff7.field`, `ff7.world` | Field messages, location names, choices and world map messages |
| `ff7.tutorial` | Tutorial text commands, including separate controller variants where supplied |
| `ff7.kernel` | Names, descriptions, commands, items, equipment, materia, summons, battle messages and initial names |
| `ff7.scene`, `ff7.formation` | Enemy and attack names, inline messages from enemy or formation scripts when present |
| `ff7.character`, `ff7.exe` | Default names and fixed PC text tables, including menu, control and minigame labels |
| `ff7.credits` | Text from the ending credits |
| `ff7.ui` | Shared interface labels and help text. The catalog also contains entries used only by other screens. |

## Keep controls and substitutions

In field, world and tutorial text, use actual line breaks and tabs in spreadsheets. JSON represents them as `\n` and `\t`. Double literal braces as `{{` and `}}`. Preserve name and input tags such as `{CharacterName 0}`, `{PartyName 1}` and `{Button 2}`. Keep `{ChoiceTab}` and the order of answer lines so that each answer still selects its original branch. `{NewPage}`, `{Color 3}` and `{Wait 15}` control presentation.

Retain numeric and memory parameters in their original order, including both decimal values in `{MemoryString 512 6}`. Keep battle substitutions and color markers in order. Retain all numbered formatting placeholders in interface strings.

Unassigned native font cells appear as `�` in the source column. A directory entry pointing to undecodable data shows an `[Invalid FFVII text …]` diagnostic. Leave these diagnostics untranslated. The runtime still checks native controls when it reads a message.
