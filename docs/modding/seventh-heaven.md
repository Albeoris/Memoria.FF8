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

Static `ActiveWhen` expressions select folders in declaration order. The first active folder providing a path wins within a package. When no folder is active, only files outside the declared folders are candidates. The first enabled package providing a path in the library's load order wins across packages. The importer currently requires English or `ANY` in a declared language list. Packages without a declaration and those with language-dependent folder selections target English. For other installations, a language-independent selection must also declare the selected language or `ANY`.

## Resource coverage

| Files | How they are applied |
| --- | --- |
| `kernel/kernel.bin`, `kernel/kernel2.bin`, `kernel/window.bin`, `battle/scene.bin`, supported battle and world data, `sound/audio.dat` and `audio.fmt` | Read through the selected FFVII installation. |
| LGP archives and members | Replace a whole archive such as `field/char.lgp` or individual members such as `char/aaaa.hrc` or `field/char.lgp/aaaa.hrc`. Supported roots include field, character, battle, magic, world, menu, movie camera, MIDI, credits and minigame archives. |
| `flevel/<field>.chunk.1` through `.chunk.9` | Replace one section of the decompressed field. Other sections retain their selected contents. |
| Menu portraits | Read native TEX files or matching DDS and PNG portraits, including the `_00` suffix. |
| External textures | Select DDS, PNG or uncompressed Windows BMP images by resource name and palette. Consumers include battle stages, enemy models, supported magic textures, the world map, minigames, western field fonts, the title background, the Coin panel, Game Over, opening credits and ending credits. |
| Music and movies | Resolve OGG or WAV tracks and AVI, MP4, MKV or WebM clips on demand. A matching `movies/opening.ogg` or WAV supplies audio for the selected movie, including after a seek. A movie pack can also replace `moviecam.lgp` or individual CAM members. Playback requires the normal media tools. |

The two digits at the end of `world/dfx_01.dds` select palette 1. Other palettes continue to use their selected images or the original TEX. Battle pages use names such as `battle/STAGE01_T00_00.dds` and `battle/ENEMY166_T00_00.dds`. For western field glyphs, select the original FFVII text font to use `menu/usfont_a_l` and `menu/usfont_b_l` pages. The common interface font and Japanese character banks have separate layouts.

**Compare** reads the original from the selected FFVII installation. It can show portrait images, polygon geometry, changed field dialogue, kernel text and enemy rewards, and compare supported media. Files added by a mod have no original side. Other formats and large files may show only file information. The comparison covers the selected package, independently of other enabled packages.

## Unsupported packages

## Opening credits

Starting FFVII at the title plays the installed publisher movies, Prelude credits, explosion and logo. The sequence repeats from the Square movie. A release that omits a publisher movie can still play a replacement supplied by a mod. Loading a save, transferring between worlds or launching directly into a new game bypasses the opening.

Press **Cancel** (Escape) to go straight to the menu, even while a movie is loading. **Confirm** (Enter) advances one publisher movie or skips the credits and logo. The action also works with the configured controller buttons. Holding a button through the transition does not select New Game. The title menu uses its own music setting.

Enable one Prelude Credits variant at a time. The library can compare the six backdrop tiles and sixteen name atlases. During playback the original layout determines how the images move and fade. A package can also replace the four logo tiles. Supported examples include `cr/opback_a_00.dds`, `cr/name1_a_00.dds`, `disc/ff7logo_a_00.dds`, `music/vgmstream/pre.ogg` and `movies/explode.avi`.

## Limits

Each image appears only where the corresponding original resource is used. Some minigame screens and battle effects still lack a renderer.

The importer rejects ReShade presets, shader programs, executable patches, HEXT, plugins and scripts. It also rejects unsupported dynamic conditions, driver settings, external texture layouts without a matching reader and unknown selected resource paths. A missing required mod prevents activation. File replacements require no compatibility package. Support for a resource address does not guarantee that every scripted event in a custom campaign can run.
