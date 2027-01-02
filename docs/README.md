# Memoria for Final Fantasy VII/VIII documentation

Memoria reads game data from your own installations. FINAL FANTASY VII is the current development focus and is available through the launcher's experimental mode. The FINAL FANTASY VIII gameplay baseline is **English Steam 2013 on Windows x64**. See the [legal notice](../README.md#legal-notice-and-rights-holder-information) before using or distributing the project.

## Play

Start with [installation and first launch](players/getting-started.md), then use the guides below as needed.

| Guide | What you will find |
| --- | --- |
| [Experimental FINAL FANTASY VII gameplay](developers/ff7-experiment.md) | Launcher setup, validated story route, world switching and current limits. |
| [Controls](players/controls.md) | Keyboard, controller, remapping and shortcuts. |
| [Mod library](players/mod-library.md) | Browse Junction, download with recovery, check packages and prepare safe installations. |
| [Magic rules and Smart Attack](players/magic-system.md) | Shared stock, limited uses, automatic attacks and save compatibility. |
| [GF transformations](players/guardian-forms.md) | Playable Ifrit and Brothers, level progression, GF HP and finishing attacks. |
| [GF ability editor](players/gf-ability-editor.md) | Create native GF mods or save-local changes from inside the game. |
| [Localization projects](players/localization.md) | Create/convert translation projects, choose active stacks and review resource-coverage gaps. |
| [New Game+](players/new-game-plus.md) | Completed saves, carryover, custom starting choices and continuing rules. |
| [Saves](players/saves.md) | Save locations, standalone snapshots and loading limitations. |
| [Error reporting](error-reporting.md) | Privacy-filtered diagnostics ZIP and manual GitHub attachment. |
| [Debug Room](players/debug-room.md) | Service tools, names, fixture previews and the battle laboratory. |
| [Automatic exploration](players/automatic-exploration.md) | Start, pause, resume and reproduce an experimental automated run. |

## Use mods

| Guide | What you will find |
| --- | --- |
| [Texture mods](modding/texture-mods.md) | Package discovery, manifests, adapters and supported replacements. |
| [Texture authoring](modding/texture-authoring.md) | F2 catalog, PNG/ORA export, native texture import and repeated editing. |
| [Enemy portraits](modding/enemy-portraits.md) | Portrait PNGs for enemies in the Turn-Based turn order. |
| [Menu appearance presets](modding/menu-appearance.md) | Custom menu colors, window textures, border thickness, row spacing and navigation position. |
| [Model browser and model import](modding/model-mods.md) | Import GLB and VRM models, map joints and actions, preview changes and install a package. |
| [File replacements](modding/file-replacements.md) | Junction packages and the movie AVI/CAM replacement boundary. |
| [Status mods and Memoria settings](modding/behaviors.md) | Native status definitions, editable percentages and mod priority. |
- [Native gameplay and startup rules](modding/gameplay-rules.md)
- [Draw point definitions](modding/draw-points.md)
| [Angel Wing rules](modding/angel-wing.md) | Status-conditioned spell sequences, targeting preferences and incoming status immunity. |
| [Guardian Force definitions](modding/gf-definitions.md) | Create GFs, change the original roster and combine battle effects. |
| [GF ability payload](modding/gf-abilities.md) | Declarative gameplay patches, guards, ordering and producer dependencies. |
| [GF form payload](modding/gf-forms.md) | Native model and action bindings, level progression, and form package compatibility. |
| [Controller vibration profiles](modding/vibration-profiles.md) | Two-motor envelopes, bank selection, and package overrides for both PC editions. |
| [Encounter documents](modding/encounters.md) | Atomic semantic encounter patches, stable identities, dependencies and runtime capability boundaries. |
| [FFVII enemy extensions](modding/ff7-enemy-extensions.md) | ID-bound deltas for FFVII growth, English Scan prose, Draw and reward policies. |
| [Field editor](modding/field-editor.md) | Edit an existing event, test a world profile and save incremental changes in a mod. |
| [Native field mods](modding/field-mods.md) | Scene configuration, the bundled Cid fix and Scene inspector. |
| [3D field scenes](modding/field-scenes-3d.md) | Blender reference export, scene import, calibration, cameras and background replacement. |
| [Translator guide](modding/localization.md) | JSON/XLSX packages, stable keys, source/context metadata, choice contracts and CLI validation. |

## Develop

| Guide | What you will find |
| --- | --- |
| [Build and test](developers/building-and-testing.md) | A clean checkout, distribution layout, test projects and optional local inputs. |
| [New Game+ ownership](developers/new-game-plus.md) | Completion purpose, detached setup, starting definitions, reward policies and migrations. |
| [Excluded runtime ownership](developers/gameplay-runtime-ownership.md) | Nested state classification, restoration sources and required save regression checks. |
| [Cross-platform migration](developers/cross-platform.md) | Portable projects, launcher/audio contracts and remaining native host gates. |
| [Desktop graphics hosts](developers/graphics-backends.md) | Direct3D 12 and Vulkan payloads, backend selection and initialization diagnostics. |
| [Shader artifacts](developers/shaders.md) | Reproducible backend profiles, manifests and shipped-payload checks. |
| [Native graphics packages](developers/native-graphics-packages.md) | MonoGame binary selection, release pins, provenance and source builds. |
| [Linux testing from Windows](developers/linux-testing.md) | One-command WSL2 or SSH testing, reusable builds, Vulkan diagnostics and setup. |
| [Shared music and sound](developers/audio.md) | Common x64 SGT/DLS/PCM implementation, device ownership and validation harness. |
| [Architecture](developers/architecture.md) | Project responsibilities, state ownership and engine extension points. |
| [Chocobo World](developers/chocobo-world.md) | Integration modes, import formats, shared rewards and save compatibility. |
| [Achievements](developers/achievements.md) | Typed gameplay facts, local progress, delivery, save recovery and extension points. |
| [Battle system](developers/battle-system.md) | Combat state, lifecycle, rewards, presentation and diagnostics. |
| [Battle validation preparation](developers/battle-effects-validation.md) | Direct graphical initialization, bounded two-invocation diagnostics and remaining acceptance blockers. |
| [GF ability architecture](developers/gf-abilities.md) | Canonical definitions, identity-based progression and legacy projection. |
| [GF form architecture](developers/guardian-forms.md) | Ownership, native presentation, snapshots and the extension boundary. |
| [Settings placement](developers/settings-placement.md) | Complete setting, binding and service-tool ownership map. |
| [UI framework](developers/ui-framework.md) | Retained views, layout, input, canvas adapters and previews. |
| [Rendering](developers/rendering.md) | Rendering layers, shaders, presentation and component documentation. |
| [Remastered resource providers](developers/remastered-resources.md) | Experimental resource APIs and their compatibility limits. |
| [Localization audit](developers/localization-audit.md) | Private multilingual field comparison and cached location-name graphs; current limitations. |

## Reference

| Reference | What you will find |
| --- | --- |
| [Command line](reference/command-line.md) | Engine modes, parameters, defaults and examples. |
| [Environment variables](reference/environment-variables.md) | Runtime configuration and optional developer inputs. |
| [Control API](reference/control-api.md) | External commands, observations and graphical/headless host differences. |

Source-build examples run from the repository root: the directory containing `Build.ps1` and `Memoria.FF8.slnx`. Packaged-executable examples run from the extracted release directory, as noted on their pages. Examples use user-selected game directories and local output paths. Original game data, saves and mod payloads are supplied separately and are not distributed with these docs.
