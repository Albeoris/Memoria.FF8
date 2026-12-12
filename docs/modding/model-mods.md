# Model browser and model import

[Documentation](../README.md) / Modding

Open **F2 → Model browser**. The catalog discovers field characters, battle actors and weapons, battle stages, world characters and static world models from the selected game installation. Discovery is incremental. Selecting an entry decodes only that model; unsupported resources show their decoder error while the rest of the catalog stays available.

Click the search field or press Tab, then type a case-insensitive substring. `*` matches any sequence and `?` matches one character. Search includes names, resource addresses, category, identifiers and installed variant names. Arrow keys select entries; Enter or the configured Confirm opens the full viewer. Clicking an already selected row also opens it.

In the viewer:

| Control | Action |
| --- | --- |
| Arrows / movement stick | Rotate the model. |
| Left or middle mouse drag | Orbit the preview freely. |
| Shift + left or middle mouse drag | Pan the preview. |
| Right mouse drag | Roll horizontally; dolly vertically. |
| World camera rotation buttons | Zoom. The mouse wheel also zooms. |
| Front / Side / Top | Select a camera direction while keeping pan and zoom. |
| Reset camera | Restore front view, centered framing and default zoom. |
| Battle escape left / right buttons | Previous / next model in the filtered list. |
| Card / Alternate or the Variant button | Cycle Original, Resolved and individual installed providers, including disabled packages. |
| Confirm or Commands | Open the command menu. |
| Cancel | Close commands, return to the catalog, then return to Debug Room. |

On-screen hints follow the current keyboard/controller bindings. Opening the browser pauses game simulation. In a field-model preview, **Previous action** and **Next action** select an existing embedded slot. The action label shows its exact field entry, bank, slot and clip provider. Play it, step by native frames, or scrub the timeline. **Spring Bones** toggles the simulation for comparison when the effective rig has springs. The **Resolved** variant uses the same active mesh, clip and springs as the field renderer. **Original** uses stock resources. A package variant shows that package's model and clip components before activation.

To choose a starting variant, select it in the viewer and open **Commands → Set … as default**. The preference applies across models and game restarts. Cycling **Variant** only changes the preview. If the default package has no replacement for the selected model, the browser starts that model on **Resolved**. To restore the initial behavior, select **Original** and choose **Set Original as default**.

## Export

**Export to Blender** opens the asset selection panel before the Windows save dialog, where you can choose any destination folder. Objects select geometry; Clips select independent skeletal tracks. Selecting a clip does not select its mesh. Required rigs, materials and textures are dependencies. A clip-only file retains editable rigs without geometry.

The panel discovers loader-proved weapon alternatives and animation banks, including supported external banks. Field main-character movements retain their separate field/entry replacement addresses. Unsupported or unavailable sources appear as diagnostics; the status never claims complete animation coverage for unresolved banks. Exporting before discovery finishes requires confirmation.

Click a row label to preview an object or clip group, and its checkbox to select export content. Select all includes filtered-out rows; Select visible selects only matching rows; Clear all clears user selections. Group checkboxes show partial selection. Filtering leaves selection unchanged, and manual selection prevents later discoveries from becoming selected automatically. Only one weapon alternative is visible in preview, independently of export selection. Tab switches list/preview focus; arrows navigate the list or rotate the preview. Space toggles the focused checkbox. Playback provides pause, frame stepping, scrubbing, loop and speed controls. Preview speed and loop do not edit exported data.

The result is one self-contained GLB with standard meshes, skins, embedded textures and editable skeletal animations. Body and standard weapon retain independent rigs and synchronized clip components with their own durations. Reduced weapons share the owner's rig and retain the replaced body-part relationship. Selected weapon alternatives can overlap in Blender; hide unused alternatives while editing.

Use the verified [Blender settings and round-trip helper](../developers/model-linked-glb.md). Enable Custom Properties, preserve the metadata root, native joint identifiers and qualified action/NLA tokens, and use NLA Tracks without merging separate clips. Set the native sample rate before importing: field/battle clips use 30 samples per second; world character clips use 30.5. The helper derives this rate from exported timing. Blender is not required to run Memoria.

To create entirely new motion, author new keys in an exported slot's action or replace its NLA strip with your own action while keeping the qualified track identity. Follow the [authored-motion workflow](../developers/model-linked-glb.md#author-a-new-motion-for-an-existing-slot). This replaces an existing animation slot; it does not add a gameplay action or automatically coordinate a multi-character fight's events.

## Import your own model

1. Export a self-contained binary glTF 2.0 file (`.glb`) or VRM. Include the meshes, materials, texture images, armature and clips you want to ship. A model may have its own hierarchy, proportions and bone names. Use a single logical model per import. It can contain several meshes. For an assembly that addresses multiple FFVIII objects, use the linked export workflow above.
2. Open **F2 → Model browser** and select the field occurrence, battle model, weapon, world model or stage that should use the result. Choose **Import model (GLB / VRM)** and open the file. The selected catalog entry supplies the destination for a file created independently. A linked FFVIII export carries its destination.
3. Review **Model binding**. Memoria matches retained FFVIII joint IDs, stable IDs, recognized humanoid roles and unique names. It suggests a uniform scale from model size. Under **Joints**, choose a source joint and its counterpart on your model in the viewport or the list. Map the joints that should carry game motion. Additional visual joints can inherit from their parents, use authored animation channels, or use field springs. Adjust **Scale** and **Alignment** if the feet, facing or size need correction.
4. Under **Actions**, select a gameplay slot and keep **Use native motion**, assign one of the model's clips, or choose **Rest pose**. A completely different creature can reuse one authored clip for several slots. A rigid object can use **Rest pose for unmapped actions**. The game controls action selection and timing. Memoria samples the selected clip over that action's phase, including loops. For a party combatant, choose **Animation bank** to check other actions used by the installed game. **Weapon attachment** selects the visual node and local offset for the weapon.
5. Play or scrub the selected action. Toggle **Show original** to compare poses. For field spring chains, include the VRM spring extension, select **Spring Bones** and compare the preview with springs enabled and disabled. For a quick fit test, try an idle and an action that moves the extremities.
6. Select the geometry and install into a Memoria package. The browser writes the binding and the authored clips into the geometry GLB. Independent game-slot clip replacements and field spring components keep their own package addresses. For a new scripted field NPC, select **Save for individual field actors** and use the package-local asset in its actor definition. [Field script actors](field-mods.md#new-script-actors-and-handlers)
7. After editing the source in your preferred 3D tool, choose **Update from source file** on the same entry. Memoria remembers the source and choices locally. Keep stable node and action identities when reordering the file. A missing or ambiguous identity is reported in the review so you can select its replacement. The installed package can be distributed independently of the source project.

For an unrigged mesh with a similar shape to a rigged reference, Blender users can install the [Memoria Model Tools add-on](../../tools/blender/memoria_model_tools.py) with **Preferences → Add-ons → Install from Disk**. Align the two meshes in the same scene. In Object Mode select the unrigged mesh, choose the rigged mesh as the reference under **3D Viewport → Sidebar → Memoria**, then click **Create rigged copy**. The copy uses the reference armature and up to four normalized bone weights per vertex from the nearest surface triangle. Check the result in a bent pose, particularly where limbs touch or layers overlap.

A geometry binding changes the displayed model. For a new interaction, script action or NPC placement, author the corresponding field script contribution. Battle stages and static world models use their calibrated rest geometry. Field spring simulation uses `VRMC_springBone` 1.0. Export procedural rigs and constraints as sampled node animations. Use the import diagnostics to check material and animation features for the selected target.

For both Classic and Remastered, distribute model-only packages with their GLB payloads under `models/`. The package may also contain `mod.ini`, `mod.json` and `README.md`. Packages that add field scripts and package-local actor visuals use the Classic gameplay mod contract.

The binary file limit is 256 MiB. Use triangle primitives and up to four skin influences per vertex. Shape keys can supply position and normal deltas, and their weights can be animated. Materials can use an embedded base-color texture. The browser reports unsupported required extensions during import.

## Import as a mod

**Import model (GLB / VRM)** accepts a self-contained binary GLB or VRM up to 256 MiB. The review shows geometry and springs on one tab and clips on the other. Each component has a separate checkbox, target and compatibility detail. Select a row to read why it is unavailable. The rig checks report the original FF8 joint IDs and the local transform or parent that failed. For example, you can select only Spring Bones when geometry is incompatible.

An independent visual takes the selected catalog entry as its destination. A clip-only file without a destination prompts for explicit mapping. Linked assemblies use their recorded object and clip destinations. Classic and Remastered files can cross editions when their target slots and binding agree. Unchecked components keep their current provider. The installer validates the selection and stages it as one write.

The package folder picker creates the default `Mods/Memoria` directory if needed and opens there. You can navigate freely and choose or create any package folder, including an external or nested folder. To use a package saved elsewhere, place it directly inside a discovered mod root such as `Mods/Memoria`. Existing replacements require overwrite confirmation. All dialogs use the current monitor's DPI context.

Geometry, clip slots and Spring Bones are written as independent payloads in the selected package. Unchanged-rig geometry and clip outputs retain version 1 destination metadata. Example addresses follow.

```text
Mods/Memoria/<Package>/models/battle/<original-filename>.geometry.glb
Mods/Memoria/<Package>/models/battle/<original-filename>.clips/embedded/<slot>.glb
Mods/Memoria/<Package>/models/battle/<original-filename>.clips/<external-bank>/<slot>.glb
Mods/Memoria/<Package>/models/field/<field-name>/<entry>.geometry.glb
Mods/Memoria/<Package>/models/field/<field-name>/<entry>.clips/embedded/<slot>.glb
Mods/Memoria/<Package>/models/field/<field-name>/<entry>.springs.glb
```

Each mod is a package folder directly below `Mods/Memoria`, with `mod.ini` and its `models` directory **beside each other**. Do not place `mod.ini` inside `models`: that would make the discovered addresses `field/...` instead of `models/field/...` in older versions.

Global model discovery accepts renamed `.glb` files throughout the package. The `visuals/` and `scene3d/` directories are reserved for explicitly referenced assets. Exported linked GLBs retain their `memoria_ff8` manifest and can be placed directly in the package. Installed single-model GLBs retain `memoria_import` metadata. Embedded destinations take precedence over filenames. Each geometry or clip slot accepts one contribution per package. Files without destination metadata load from recognized legacy paths with a warning. Invalid global contributions report the package and file.

### Create or edit a destination manually

In Blender, keep **Custom Properties** enabled during import and export. On the exported metadata root, create or edit a string custom property named `memoria_import`. Its value is JSON, for example:

```json
{"Version":1,"ModelId":"field/bghoke_2/1","Mode":"geometry","Bank":"embedded","ClipSlot":null}
```

For an animation-only replacement of slot 3:

```json
{"Version":1,"ModelId":"field/bghoke_2/1","Mode":"clip","Bank":"embedded","ClipSlot":3}
```

`ModelId` is the logical model address, excluding `models/` and the filename suffix. Versions 1–3 use `geometry` for mesh-only replacements. Version 4 `geometry` includes the visual model, its authored clips and the `VisualMapping` written by the browser. `clip` carries one animation for an existing gameplay slot. `model` selects the legacy whole-model replacement. `Bank` defaults to `embedded`. A slot is an index from 0 to 65535 within an existing bank. Geometry and whole-model replacements use the embedded bank and omit `ClipSlot`.

When editing GLB JSON directly, store that JSON **as a string** in `asset.extras.memoria_import` or a node's `extras.memoria_import`. Exports write both copies for editor compatibility. If both survive, update both to the same destination or remove one; conflicting destinations are rejected. Preserve the rest of the GLB and its binary chunk. The linked `memoria_ff8` manifest follows the [linked GLB schema](../developers/model-linked-glb.md); use it for multiple objects or clips instead of attaching a single-model destination to an assembly.

World targets use `models/world/<shape-id>` or `models/world/static/<shape-id>` with the same suffixes. Legacy full-model `<target>.glb` replacements remain supported. Per-slot replacements retain the other slots. Version 4 geometry carries the visual rig, authored clips and their gameplay bindings. Battle stages accept version 4 rest geometry. The field-specific rest rotation policy below covers compatible edits on the same rig.

Installation stages and validates all selected files, shows conflicts and rolls back touched files on failure. Unselected assets, unrelated files and package enable/priority settings are retained. Original game archives are never rewritten. A field occurrence's clip affects that exact entry, including every actor using that entry; it does not replace identical clips in other fields.

When an FFVIII guest appears in the FFVII field, an embedded clip replacement applies to motions that the appearance profile binds to that donor slot. For example, Cloud's mapped Squall idle uses `field/bghall_1/0`, embedded slot 0. This crossover binding needs the original mesh and rig. A geometry replacement for that donor keeps the FFVII appearance on the original donor clips. The FFVII actor still supplies the playback phase, loop limits and script completion.

## Edit field rest rotations

Export the exact field occurrence and its native actions. Keep every joint's exported `FF8_bone_index` or unambiguous original name, its native parent, and its local rest translation and scale. The translation and scale distance tolerances are each `0.001`; equivalent quaternion signs are accepted and the rotation comparison uses `1 - abs(dot(q1, q2)) <= 0.00001`. Use a complete mesh and skin export with the intended inverse bind matrices. Apply transforms on intermediary exporter helpers before import. For new branches, use the field geometry workflow below.

Geometry with changed rest rotations starts unchecked. Selecting it explicitly in the review keeps those rotations and enables **joint-local stock motion** for slots with no replacement. Give a replacement clip its exact native slot identity when authoring another motion. A supplied clip wins its slot and its absolute local keys play on the edited rig. Missing channels use the edited local rest values. Global package priority still resolves each slot independently.

For a manually authored geometry payload, use this version 2 import destination on the geometry GLB.

```json
{"Version":2,"ModelId":"field/bghoke_2/1","Mode":"geometry","Bank":"embedded","ClipSlot":null,"FieldRestRotation":"local-delta"}
```

Set `FieldRestRotation` to `replacement-clips` when you intend to supply every existing embedded slot through the active mod stack. The engine rejects this policy if any required slot is missing. Both policies are stored in the geometry payload and revalidated when the package reloads. Supply separate clips with the version 1 per-slot format. A winning edited-rig policy requires separate components instead of a lower-priority legacy whole-model replacement. Full package resolution selects the active geometry and the winning clip sources before applying stock motion to uncovered slots. Test the same resolved action before and after reload.

Native field exports write absolute local rotation samples. For System.Numerics row-vector matrices, the engine evaluates `Rsample * inverse(RstockRest) * ReditedRest`. The joint-local delta therefore precedes the edited rest orientation in a point transform. With Hamilton quaternion multiplication the order is `QeditedRest * inverse(QstockRest) * Qsample`. A neutral stock pose maps to the edited rest pose. An identity edit retains the stock motion. Root translations remain in the native track.

## Add weighted bones to a field model

For a two-sided garment, the [Blender helper](#create-both-cardigan-panels-in-blender) performs steps 2 and 3 from two painted masks and one attachment joint.

1. In Model Browser export the geometry for the field entry you want to replace. The game supplies its existing actions. You can leave clips unchecked throughout a geometry and physics edit.
2. In Blender, add uniquely named bones under an exported joint. For Rinoa's cardigan, attach one bone per side to the coat or waist joint. Paint each panel onto its own bone, blending with the original weights near the seam. Keep at most four influences per vertex. Keep the original joint IDs and parents. When duplicating a native bone, clear the copied `FF8_bone_index` and `memoria_joint` on the new bone. A new bone with a unique name needs neither property.
3. Give each driven bone a terminal child pointing toward the hem. Configure a separate VRM 1.0 spring chain for each side, with the terminal child last. At zero gravity the spring follows the currently animated parent and the authored local direction. In field coordinates a downward force uses glTF world direction `[0, -1, 0]`.
4. Export the mesh and armature together with custom properties, skin weights and the spring extension. Open **Import model (GLB / VRM)**. The review matches the native bones and identifies the additional joints automatically. Select **Geometry** and **Spring Bones**. In the field preview, play a native action and toggle springs to compare both panels. Install the package and reload the field.

The browser writes version 3 geometry metadata automatically. A hand-authored destination can use `{"Version":3,"ModelId":"field/bghoke_2/1","Mode":"geometry"}`. The existing rest-rotation policies are optional for this version. Geometry owns the additional joint hierarchy and skin. Each new joint inherits its local rest transform under the animated parent and can be driven by a spring. Native clip slots and independent clip packages continue to control the original joints. Use an independent visual binding to animate extra joints with authored clips.

A separate spring file can refer to an additional joint by its unique name, or by matching `memoria_joint` IDs on the two assets. Use the exact field entry for a profile that needs that geometry. A shared `main_chr` profile also has to bind to the installed character. Installation checks the selected geometry and reports the missing joint if another package supplies an incompatible rig.

### Create both cardigan panels in Blender

The [garment panel helper](../../tools/blender/garment_panels.py) creates both bones, their terminal children, skin weights and two VRM springs. Enable the VRM Add-on for Blender. On the imported mesh, paint two disjoint vertex groups named `Cardigan.L` and `Cardigan.R`. Include each panel from its attachment seam to its hem. Make the mesh active in Object Mode, add the product's `tools/blender` folder to the Blender console path and run:

```python
import sys
sys.path.insert(0, r"<product>/tools/blender")
import garment_panels
garment_panels.add_panels(18, "Cardigan.L", "Cardigan.R")
```

Joint 18 is the native coat joint on Rinoa's d024 rig. For another garment, supply its attachment joint. The helper uses the painted masks and distance from that joint to preserve the seam and transfer progressively more weight toward the hem. Existing bone weights retain their relative proportions. A vertex needing a fifth influence is reported before the helper edits the mesh. The resulting bones, weights and spring settings remain editable in Blender. Export as VRM 1.0 using the add-on's non-humanoid rig option for a field armature.

## Spring bones for field models

A Memoria package can apply spring motion to a field rig using the [VRMC_springBone 1.0 glTF extension](https://github.com/vrm-c/vrm-specification/tree/master/specification/VRMC_springBone-1.0). The engine uses the configured joint chain, stiffness, drag, gravity, optional center and sphere or capsule colliders. Each actor has its own spring state. The field updates that state on committed callbacks and interpolates it at higher presentation rates.

For wide surfaces such as coats, set `extras.memoriaSpringSurfaceCenter` at the GLB root to the index of a node bound to the rig's interior. The posed mesh faces attached to the spring joints can then move away from triangles attached to the collider bones or their descendants. The center orients the cloth's outward side in the model's first pose. Surface contact limits how far each vertex can move from its spring pose to 75% of the longest adjacent cloth edge, scaled by the vertex's movable skin weight. Fixed attachments and collider faces keep their animated positions. A pose that requires more travel can retain a local intersection. FFVII field appearances carry contact offsets across simulation ticks and interpolate them for rendering. The same profile uses the VRM shapes for spring-tail contacts. Omit the extra to use only VRM spring-tail collision.

To import springs, select the exact destination field model, then choose **Import model (GLB / VRM)** and open a binary VRM or GLB containing `VRMC_springBone` version 1.0. Select **Spring Bones** in the review. Select it on its own to leave the active mesh and actions in use, or select compatible geometry and clips in the same pass. The installer writes one spring-only GLB for that exact entry. An existing field geometry GLB can carry the extension directly when it identifies one exact field model. Keep one spring definition per selector in a package.

A linked export can retain several field addresses for the same rig. The review uses the single surviving geometry destination when the spring nodes belong to that rig and any surviving clips target the same entry. For a linked file with several possible destinations, export the spring rig separately or specify its exact field destination.

In a package, `models/field/<field>/<entry>.springs.glb` applies the extension to one entry. Use `models/field/main_chr/<dNNN>.springs.glb` for all entries using that installed character model source. A binary VRM file can use the same paths with the `.springs.vrm` suffix. Both selectors use package priority, with an exact entry taking precedence within the same package. Preserve bone names or the exported `FF8_bone_index` properties so the importer can bind the chain to the selected rig. In VRM 1.0 the final node is the endpoint of the last simulated segment. Place it below the last simulated joint in the scene hierarchy. For a coat, weight its vertices to the driven joints on the active geometry and use the mesh preview to check that the cloth follows them. The animation of a spring joint only deforms vertices influenced by that joint or by affected descendants. Attach a sphere or capsule collider to a matched native bone or a uniformly scaled helper below it, and tune the size and position with the intended actions playing.

**Rinoa Hair Physics** is an opt-in example for Classic and Remastered. To edit one of its spring-only GLBs, export the matching field model to Blender, import it and select its armature in Object Mode. In Blender's Python Console, add the product's `tools/blender` directory to the Python path and load the profile with the [spring-bone helper](../../tools/blender/spring_bones.py). The [VRM Add-on for Blender](https://extensions.blender.org/add-ons/vrm/) must be enabled.

```python
import sys
sys.path.insert(0, r"<product>/tools/blender")
import spring_bones
spring_bones.load_profile(r"<path>/d025.springs.glb")
```

Tune the values in **Spring Bone** and turn on **Enable Animation** to preview them. Then return to the console and write the edited extension to a package GLB:

```python
spring_bones.save_profile(r"<path>/d025.springs.glb", r"<mod>/models/field/main_chr/d025.springs.glb")
```

The helper saves edits to existing chains, including stiffness, drag, gravity and hit radius. Use the VRM export workflow when authoring new chains, centers or colliders. Reload the field to apply the updated package.


The normal mod precedence and enable settings apply. Disabled packages can be previewed without activation. Reload an already loaded scene or battle to apply a changed model to existing actors.

Supported GLB data includes triangle meshes, PNG/JPEG textures, up to four bone influences per vertex and translation/rotation/scale animation channels. External resource files, morph targets, unsupported required extensions, sheared node transforms and additional skin influences are rejected. Secondary material maps generate a compatibility warning; rendering uses base color textures and vertex color. Original eye, part and attachment data remains metadata: edited topology must preserve compatible bindings, and native per-vertex skin translations do not drive imported geometry. Game scripts continue to use their original animation and attachment identifiers.

Field geometry and texture mods can be enabled together. A material with a retained `memoria_native_texture` slot uses the active replacement for that slot, including the current eye variant when available. The embedded GLB image is used when the slot has no active replacement or the material has no slot binding. Older geometry-only files with a complete texture list matching the original slot dimensions use the original slot order.

Older whole-model packages remain available, but ambiguous battle geometry without current native part, texture and material identities requires a fresh export before import. Existing package files are preserved. Current exports retain these identities through the supported Blender workflow.

Native battle geometry additionally requires one retained joint per vertex, original part/material bindings and render flags, unchanged vertex colors, and original-size indexed eight-bit texture slots. Native coordinate, UV and index limits are validated before installation. Field/world skinning support does not expand these battle limits. Arbitrary native per-vertex control or attachment changes are unsupported.
