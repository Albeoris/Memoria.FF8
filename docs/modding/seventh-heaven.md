# 7th Heaven file replacements for Final Fantasy VII

Select FFVII, your installation and resource language in the launcher. Open **Mods** and search for `FF7`, `FFVII`, `7H` or `7th Heaven`. In FFVII's in-game Mods menu, choose **Mod library**.

The FFVII view shows the [Qhimm and Sega subscriptions](https://tsunamods-codes.github.io/7th-Heaven-Catalogs/) and compatible Memoria components. The FFVIII view shows [Junction VIII](file-replacements.md), other FFVIII formats and compatible Memoria components. This selection also applies to installed packages and downloads. Switching views keeps transfers running. Only the in-game library in a cross-world session with guests shows both games together. A catalog entry can still describe a package that requires features outside the current importer.

Download a package and inspect its contents before installing it. The library uses the normal download queue, version checks, installation on restart, enable switch, updates and removal. A downloaded package must pass inspection before it can be applied. Configure any required dependencies, then restart the game to use the new selection. An active scene keeps its selected files until the next FFVII scene is opened.

In crossover games, FFVII reads its own replacements and FFVIII continues to use its own packages. Matching IDs, archive members and paths in the two games remain independent. Switching off a 7th Heaven package leaves the files in the original installation intact.

## Manual installation and configuration

Create `SeventhHeaven` under a selected mods directory, such as `Mods` beside the launcher. A direct application start can select the parent directory with `--mods-dir`. Place a standalone IRO or an unpacked directory with a root `mod.xml` there. The adjacent settings files are optional.

```text
Mods/
  SeventhHeaven/
    Music.iro
    Music.iro.ini
    Portraits/
      mod.xml
      mod.ini
      menu/
```

The package switch controls the whole mod. To change a static option, edit the settings file beside the IRO or the unpacked package's `mod.ini`. For a package declaring a `Track` option with value `1`, use the following settings.

```ini
[Mod]
enabled=1
option.Track=1
```

Use the exact `ConfigOption` ID from `mod.xml` and an integer value. Bool accepts 0 or 1. List accepts the declared option values. Missing options use their manifest defaults. If all replacement folders are off by default, the installer initially leaves the package disabled. Set an option, enable the mod and refresh the library. The installed preview uses the saved selection.

Static `ActiveWhen` expressions choose which folders participate. Within a package the first matching `Conditional` folder wins, followed by the first matching `ModFolder`. When no folder is active, only files outside the declared folders are candidates. The first enabled package providing a path in the library's load order wins across packages. The importer currently requires English or `ANY` in a declared language list. Packages without a declaration and those with language-dependent folder selections target English. For other installations, a language-independent selection must also declare the selected language or `ANY`.

## Conditional replacements

A package can select a different file for each field, story state or equipped weapon. This example overrides the base model on fields 120 through 125 when Cloud has weapon 0 or 1.

```xml
<ModInfo>
  <ModFolder Folder="Base" />
  <Conditional Folder="Alternate">
    <And>
      <RuntimeVar Var="FieldID" Values="120..125" />
      <RuntimeVar Var="CloudWeapon" Values="0,1" />
    </And>
  </Conditional>
</ModInfo>
```

Put the models in `Base/char/aaaa.hrc` and `Alternate/char/aaaa.hrc`. **Compare** lists the variants by their package paths and compares each one with the same installed file.

* `FieldID`, `PPV` (story progress), `CloudWeapon`, `BarretWeapon`, `AerisWeapon` and `CidWeapon` accept integers, comma-separated lists and inclusive ranges. Expressions can use `And`, `Or` and `Not`. An expression with `ApplyTo="char/aaaa.hrc"` takes precedence over the folder-wide expression for that file.
* The session selects field sections on entry. A save retains the selection that loaded the running field script. Older saves use their recorded field, story progress and equipment. Models and portraits can change while the field is active. The battle model archive stays fixed through the current battle.
* State-dependent sources include field, character, battle, world model, Chocobo, Highway and portrait assets and OGG movie soundtracks. OGG and WAV music can also depend on `FieldID` and compatibility markers. Changing fields keeps the current track playing when its source stays the same.
* Some mods need an option selection before they supply any resources. For cmh175 Battle Models, choose a model such as `option.Cloud=1`. For Cosmos Limit Break, use `option.UNCROP=0` under `[Mod]` and enable the package.

## Compatibility markers

Install the original packages directly. On a verified FFVII PC installation the loader recognizes three reviewed HEXT files by their complete SHA-256 digests. It makes their flags available to manifest conditions before selecting any files from enabled FFVII packages. A marker under a selected `ModFolder` follows that option. A marker in the package's root `hext` folder applies whenever the package is active. Disabling the last provider restores the original value on the next mount.

| Package | Effect on resource selection |
| --- | --- |
| [Tsunamods] Arranged Soundtrack, [Tsunamods] EDMusic FF7 Soundtrack, Deet's XG Music, OST Music Remastered, Symphonic Remasters: Redux | When the opening option is active, Cosmo Memory leaves `movies/opening_va.ogg` to the soundtrack. The main movie soundtrack follows normal load order. The music cue keeps its original timing. |
| Hardcore Mod | Conditions can select files for Hardcore. Gameplay changes come from the package's resources. |
| New Threat 2.0 Vanilla Combat | Conditions can select New Threat files, including Wizard Staff's spell names. The marker leaves battle formulas unchanged. |

Choose one campaign. New Threat 2.0 Vanilla Combat declares a conflict with Hardcore. The importer checks all executable content, including inactive options. Any additional unrecognized patch blocks the package. The loader never writes to the original executable, executes patch instructions or exposes HEXT files as resources.

## FFNx package settings

The importer reads supported settings from the active package. Each FFVII installation has its own selection. You do not need a separate FFNx installation or a compatibility mod for these features.

* **Field backgrounds.** Static PNG and DDS pages use names such as `field/md1stin/md1stin_00_00.dds`. Animated variants append a hexadecimal frame identifier. The renderer keeps field geometry, animation and palette changes from the selected field data. Compare shows the original page for the base palette. The viewport uses the original 4:3 framing. Widescreen camera files and uncropping are unavailable.
* **Expressions.** Universal Blink Fix can use its advanced setting. Compatible FFVII field models can display separate eyes and mouth textures, including during movies with field actors. FFVIII guests retain their own expressions. To visit The Test Room, import slot 1 of the supplied `save09.ff7` separately. Installing the mod leaves your saves untouched.
* **Music.** A PSF package supplies its own `music/hebios.bin`, tracks and sibling libraries under `music/psf/`. The importer checks the configured PSF, miniPSF and OGG priority, library names and optional per-track `relative_speed`. An external opening soundtrack follows the field script's music cue. Manual skip remains available. A changed decoder or soundtrack, or a long seek that times out, can restart the music on load.
* **Sounds.** With `use_external_sfx`, the engine reads numbered OGG samples and `sequential` lists from `sfx/config.toml`. Rules can select sounds by field, triangle, menu, world or battle actor. Footsteps can use the current surface. Field and battle ambience uses `ambient/config.toml`, with optional `fade_in` and `fade_out` in seconds. Missing SFX replacements keep the installed sound. Playing SFX retain their selected sample across saves. Ambience and sequence order restart when the scene is reloaded.

External world meshes, FFNx shader programs, global display presets and voice plugins require other engine features. A package that relies on them may be unavailable even if its archive contains textures or sound files.

## Resource coverage

| Files | How they are applied |
| --- | --- |
| `kernel/kernel.bin`, `kernel/kernel2.bin`, `kernel/window.bin`, `battle/scene.bin`, supported battle and world data, `sound/audio.dat` and `audio.fmt` | Read through the selected FFVII installation. |
| LGP archives and members | Replace a whole archive such as `field/char.lgp` or individual members such as `char/aaaa.hrc` or `field/char.lgp/aaaa.hrc`. Supported roots include field, character, battle, magic, world, menu, movie camera, MIDI, credits and minigame archives. |
| `flevel/<field>.chunk.1` through `.chunk.9` | Replace one section of the decompressed field. Other sections retain their selected contents. |
| Menu portraits | Read native TEX files or matching DDS and PNG portraits, including the `_00` suffix. |
| External textures | Select DDS, PNG or uncompressed Windows BMP images by resource name and palette. Consumers include battle stages, enemy models, supported magic textures, the world map, minigames, western field fonts, the title background, the Coin panel, Game Over, opening credits and ending credits. |
| Music and movies | Resolve OGG or WAV tracks and AVI, MP4, MKV or WebM clips on demand. A matching `movies/opening.ogg` or WAV supplies audio for the selected movie, including after a seek. A separate `movies/opening_va.ogg` mixes over the selected audio at three times its recorded amplitude. The same naming rule applies to other movies. A movie pack can also replace `moviecam.lgp` or individual CAM members. Playback requires the normal media tools. |

The two digits at the end of `world/dfx_01.dds` select palette 1. Other palettes continue to use their selected images or the original TEX. Battle pages use names such as `battle/STAGE01_T00_00.dds` and `battle/ENEMY166_T00_00.dds`. For western field glyphs, select the original FFVII text font to use `menu/usfont_a_l` and `menu/usfont_b_l` pages. The common interface font and Japanese character banks have separate layouts.

**Compare** reads the original from the selected FFVII installation. It can show portrait images, polygon geometry, changed field dialogue, kernel text and enemy rewards, and compare supported media. Files added by a mod have no original side. Other formats and large files may show only file information. The comparison covers the selected package, independently of other enabled packages.

## Opening credits

Starting FFVII at the title plays the installed publisher movies, Prelude credits, explosion and logo. The sequence repeats from the Square movie. A release that omits a publisher movie can still play a replacement supplied by a mod. Loading a save, transferring between worlds or launching directly into a new game bypasses the opening.

Press **Cancel** (Escape) to go straight to the menu, even while a movie is loading. **Confirm** (Enter) advances one publisher movie or skips the credits and logo. The action also works with the configured controller buttons. Holding a button through the transition does not select New Game. The title menu uses its own music setting.

Enable one Prelude Credits variant at a time. The library can compare the six backdrop tiles and sixteen name atlases. During playback the original layout determines how the images move and fade. A package can also replace the four logo tiles. Supported examples include `cr/opback_a_00.dds`, `cr/name1_a_00.dds`, `disc/ff7logo_a_00.dds`, `music/vgmstream/pre.ogg` and `movies/explode.avi`.

## Limits

Each image appears only where the corresponding original resource is used. Some minigame screens and battle effects still lack a renderer.

The importer rejects ReShade presets, shader programs, plugins, scripts and all executable patches except the [reviewed compatibility markers](#compatibility-markers). It also rejects unsupported dynamic conditions, driver settings, and unknown selected resource paths. Exporter notes, model source files, preview art and renamed backups do not replace game assets. A diagnostic identifies unaddressable external font pages, including extra mini-avatar palettes. A missing required mod prevents activation. File replacements require no compatibility package. Support for a resource address does not guarantee that every scripted event in a custom campaign can run.
