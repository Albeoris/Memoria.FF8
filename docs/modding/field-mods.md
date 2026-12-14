# Native field mods

For executable field changes and their authoring format, see [native field scripts](field-scripts.md).

Native Memoria packages change field scripts, dialogue, actor presentation and player movement projection using resources from the selected game installation. The currently supported edition is Classic. Remastered packages remain visible in the Mods menu as incompatible until their field contract is supported. Use the [standalone field editor](field-editor.md) to select an original event, preview a draft and save its changes to a package.

## Install and configure

Place an unpacked package in `Memoria/<package-name>` under a [mod root](../players/getting-started.md). Launcher and direct starts discover the selected and previously used mod directories. An explicit `--mods-dir <directory>` overrides the saved destination for a direct start. The selected game directory's `Mods` also participates.

Native packages use the [shared mod enablement, ordering and refresh policy](texture-mods.md). Missing `mod.ini` inherits `auto_enable_new_mods` from `mods.ini`, which defaults to enabled. Optional `enabled = 0` or `enabled = 1` in the package's `mod.ini` overrides that policy. Game-directory copies win duplicate package IDs. Distinct packages merge their changes; the first contribution in case-insensitive alphabetical package order owns a matching background address or actor object ID.

The bundled `Depixelation` package uses the original Cid model already available in the Garden hall and hides his background image during the speech. It also hides the seated background student in the Garden classroom (`bgroom_1`), leaving the scripted departing student intact, and replaces two uniformed background characters at the Deling City bus stop (`gltown1`) with the uniformed model from `glstaup1`. The same scene file replaces the three background Galbadian soldiers with original soldier models while preserving the other background characters and the original interaction objects and story conditions. Each fix lives in its own field JSON file. It distributes scene configuration only. Ordinary development builds copy missing bundled files beside both executables without overwriting edits. Release archives include the package under `Data/BundledMods/Memoria`, which remains compatible with existing automatic updaters. The engine discovers these defaults after the user mod roots, including when `--mods-dir` selects a custom directory. A user package with the same ID supplies its configuration and overrides matching file paths; bundled defaults fill missing paths. Empty directories and settings left by an older release therefore retain access to current defaults. Ordinary game-directory versus selected-root duplicate packages still use whole-package precedence. Global mod preferences are stored in the user configuration. Per-package settings stay with each package. Launcher updates refresh untouched bundled defaults while preserving edited and pre-existing native mod files.

## Script contributions

Put each script contribution in `field-scripts/<field-name>.json`. Its `schemaVersion` is `1`. Its numeric `fieldId` and installed `fieldName` identify the field. The editor creates these documents when you save a field. Package authors can also edit them directly.

- Use `edits` for one layout. Each edit identifies the original `scriptPointer` and `operation`. A replacement supplies the exact encoded words it expects in `expect`. An insertion supplies the original instruction at that point in `anchor`. Use `baseProgramSha256` to target a particular installed program.
- Use `variants` when different resource languages have different program layouts. Each variant specifies its original program fingerprint or fingerprints, its optional resource languages and its edits. Select addresses from the corresponding original program. The linker resolves jumps as it combines edits.
- Declare a variable in `variables`, for example `{ "name": "rescueStage", "scope": "global", "initial": 0 }`. A script action can push that variable with `{ "read": { "scope": "global", "name": "rescueStage" } }` or pop a value into it using `write`. A declaration with `"scope": "field"` belongs to the current field instance. World-scoped declarations with the same package and name share a value across fields and must agree on their initial value. Optional `states` labels map signed 24-bit values to distinct display names, for example `"states": { "0": "Invited", "1": "Accepted" }`. Use up to 4096 names of 1–120 characters each, without control characters or surrounding whitespace. Names are unique ignoring case. Game bindings and saves use the integer values.
- Add translated message records to `dialogue`. Each message key maps language codes to strings. Use `{Line}` for a new line and `{End}` for the end of a record. Reference the key from an action with `{ "text": "plea" }`. The linker assigns the message number against the effective field text. The base resource language must have a translation.

The [corridor script](<../../Mods/Memoria/Training Center Rescue/field-scripts/bgroad_3.json>) and [clearing script](<../../Mods/Memoria/Training Center Rescue/field-scripts/bgmon_6.json>) are complete examples with choices, party movement, a field transition, battle and reward.

### New script actors and handlers

A new actor can have its own imported appearance. Select **Save for individual field actors** during [model import](model-mods.md#import-your-own-model). In the actor's script definition, add the package-relative file to the same `model` object that selects its gameplay model. For example, an actor using model slot 3 from its current field can use this model member:

```json
"model": {
  "modelId": 3,
  "visualAsset": "visuals/visitor.glb",
  "idleAnimation": 0
}
```

The optional `fieldId` selects a gameplay model from another field. The model slot provides script animation timing and game controls. Only actors referencing the visual asset acquire that appearance. A companion `visuals/visitor.springs.glb` supplies its spring settings. Package refresh picks up presentation edits to the same asset. The actor name, placement and handlers belong to the script contribution.

The optional `actors` list in a field script contributes independent field objects. Each actor has a stable `name` within its package, an optional `displayName`, a `model` and a `placement`. Choose `modelId` from the installed field, or supply `fieldId` in the model object to borrow a model from another field. The model's `idleAnimation`, `walkAnimation` and `runAnimation` select its installed clips and default to zero. Set `placement` to the installed walkmesh `triangle` and its integer `x`, `y`, `z` coordinates. Optional `direction` uses native headings from 0 through 255. The package stores these references and the compiler reads the resources from the installation.

An optional `visibility` applies during field initialization. Use inclusive `storyMinimum` or `storyMaximum` bounds, `partyMember` for a native character ID, or `variable` for a declared package global with optional `equalsValue` (default 1). The actor is visible when all supplied conditions pass. An authored script can later use ordinary `HIDE`, `SHOW`, `TALKOFF` and `TALKON` actions to respond to events.

Give each entry in `handlers` a stable `name` and an `actions` list. An optional `event` of `initialize`, `update`, `talk` or `contact` reserves the corresponding native slot. The initialization handler runs after model and position setup. The update handler starts with the field's native default scripts and can yield or loop. Ordinary interaction dispatch selects the talk handler, and physical push contact dispatch selects the contact handler. Omit `event` for an explicitly called handler. Local jump labels in a new handler belong to that handler. Message and variable references use the same definitions as guarded edits.

An existing guarded edit or a new handler can call a package actor by name. For example, `{ "opcode": "REQEW", "call": { "actor": "pupil", "handler": "greeting", "priority": 4 } }` dispatches the handler and waits for it to finish. `REQ` starts a request and `REQSW` waits for it to start. To target an installed handler, supply its logical `objectId` and local `slot` in place of `actor` and `handler`. Use `GJMP` with a named handler declared with `"subroutine": true` to run a body in the caller's actor context and return to it. Native global jump targets use the original RET9 return contract.

An actor handler can include an optional `authoringSource` string up to 65536 characters long. The editor preserves the command text and comments when parsing that text gives exactly the stored `actions`. Otherwise it displays the actions directly. The engine executes the validated actions.

Enabled packages can use the same actor name independently. The linker resolves each named reference within its package and preserves the raw object references and script-pointer ordinals of the installed field. Authored actors and handlers receive generated runtime IDs for the current package composition. Use their names for references in package files. To continue a save taken with an active modified field, enable the same field script and actor bindings. Start a fresh field entry when testing a structural edit to those bindings.

## Scene files

Use `fields/<field-name>.json`. Each file declares its target field ID and name, with `schemaVersion` set to `1`. JSON uses camelCase member names; unknown members and unsupported values are rejected. A package becomes usable when it supplies a valid scene patch. A README or unrelated JSON file does not make a package usable.

```json
{
  "schemaVersion": 1,
  "fieldId": 175,
  "fieldName": "bghall_6",
  "backgrounds": [
    { "layer": 0, "moduleId": 5, "state": 0, "visible": false }
  ],
  "actors": [
    {
      "objectId": 8,
      "model": { "fieldId": 175, "modelId": 9 },
      "animationId": 0,
      "when": { "moduleId": 5, "state": 0 }
    }
  ]
}
```

Background selectors identify an exact layer (0–3), module (0–255) and state (0–255). Optional `depth` (0–65535) restricts the selection to the original MAP depth, allowing overlapping tiles at different depths to be selected independently. It can be combined with `region`. Actor entries bind an existing script object to a model and animation loaded from the installed game's field resources. An optional `direction` supplies the actor's presentation direction from 0 up to, but excluding, 256. An optional `when` restricts the presentation to an animated background module (0–254) and state (0–255). An optional background `region` object (`x`, `y`, `width`, `height`) restricts a selector to tiles whose original MAP origins lie inside that rectangle, including its left/top and excluding its right/bottom edges. Coordinates are independent of output size and texture resolution; the selector hides or shows whole tiles, so inspect their pixels before choosing a region. Origins must fit signed 16-bit coordinates and dimensions must be in 1..65536. A selector must match at least one installed tile. Background addresses including their depths and regions, and actor object IDs, must each be unique within the file. Overlapping background selections use the first contribution for each tile. Scene inspector group overrides take precedence over mod selections. These changes affect presentation without replacing event scripts or writing installed archives.

Choose an animation that matches the object's role. Cid's model uses animation `0` for its stationary idle pose; animation `1` is a walking cycle. A presentation animation does not move the script object's position.

A scene actor can also use a decoded battle enemy as its field model. Keep the required `model` field reference and add `battleEnemyId`, a clip in `animationId` and an optional positive uniform `scale`. Set `whenVariable` to an object such as `{ "name": "rescueStage", "equals": 2 }` to apply the presentation while that package's world variable has the requested value. Declare the variable in the field's script contribution. The [training-center clearing](<../../Mods/Memoria/Training Center Rescue/fields/bgmon_6.json>) shows a battle enemy and two models borrowed from another field under the same condition.

Reload prepares a complete new generation before publication. Malformed changes retain the last committed generation and report package/file ownership in the Mods menu. Use Refresh after correcting a file.

## Movement projection

A scene file can contain `movement` on its own or alongside background and actor changes:

```json
{
  "schemaVersion": 1,
  "fieldId": 687,
  "fieldName": "ggkodo1",
  "movement": { "rotationDegrees": -47.8125 }
}
```

`rotationDegrees` is required when `movement` is present. It accepts finite numbers from -180 through 180, including fractions. The engine adds this rotation to ordinary player input after the original field's INF/AXIS angle. Positive values increase the native heading clockwise in the field's X/Y plane; negative values decrease it. Camera perspective and ground slope determine the resulting screen direction. The value is rounded to the nearest of the original 256 headings (1.40625 degrees per step; exact half steps round to the even step). Zero explicitly selects the original input projection.

An optional `movement.cameraIndex` selects one zero-based installed field camera, for example `"movement": { "rotationDegrees": 45, "cameraIndex": 0 }`. Omit it or use null to apply the rotation to every camera. The index must be nonnegative and identify an existing camera. Camera changes refresh the active rotation before the next player movement.

The first matching movement contribution for the current field and camera in package priority order wins, including zero. Background-only or actor-only patches do not override movement. A file must contain at least one background change, actor change or movement object. Field ID and name must identify the same installed field.

The rotation applies to keyboard and stick player movement, including field movie callbacks. It leaves stationary facing, scripted movement, original INF/AXIS values, saved positions and world controls unchanged. Disabling the package restores original projection for the next movement without migrating a save. Reloading a saved game uses the currently enabled mod configuration. Target-based field guidance accounts for the active rotation.

The bundled `Memoria/Reorientation` package corrects the diagonal keyboard projection in the Galbadia Garden lobby (`ggkodo1`). Toggle it in the Mods menu to compare its screen directions with the original behavior. Each corrected field has its own JSON file, as in the bundled `Depixelation` package.

## Inspect a field

While a field is running, press **F2**, then select **Scene inspector** in Debug Room. Inspect the active field, background layers and script actors before writing selectors. Left/right changes categories, up/down selects entries, Confirm toggles the selected entry, and Tab moves focus through the entries, filter, Reset all and Back controls. Alternate cycles all/enabled/disabled filters; page controls navigate long lists and details. Pointer controls are also available. Temporary overrides clear on Reset all or a field change. Save lasting changes in the package's JSON file, and toggle the package in the Mods menu to compare the original and modded scene.
