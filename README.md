<h1 align="center">Memoria for Final Fantasy VII/VIII/IX</h1>

<p align="center">
  <strong>An independently written C# engine for <em>FINAL FANTASY VII</em>, <em>FINAL FANTASY VIII</em> and <em>FINAL FANTASY IX</em>.</strong>
</p>

<p align="center">
  <a href="#about"><img src="https://img.shields.io/badge/FFVIII-playable-green" alt="FFVIII status: playable"></a>
  <a href="https://github.com/Albeoris/Memoria.FF8/actions/workflows/build.yml"><img src="https://github.com/Albeoris/Memoria.FF8/actions/workflows/build.yml/badge.svg" alt="Desktop distributions"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue" alt="License: MIT"></a>
  <br/>
  <a href="docs/players/getting-started.md#windows-x64"><img src="https://img.shields.io/badge/Windows_x64-blue" alt="Windows x64"></a>
  <a href="docs/players/getting-started.md#linux-x64"><img src="https://img.shields.io/badge/Linux_x64-blue" alt="Linux x64"></a>
  <a href="docs/players/getting-started.md#steam-deck"><img src="https://img.shields.io/badge/Steam_Deck-blue" alt="Steam Deck setup"></a>
  <a href="docs/players/getting-started.md#macos-first-launch"><img src="https://img.shields.io/badge/macOS_Intel_and_Apple_Silicon-blue" alt="macOS Intel and Apple Silicon"></a>
</p>

<p align="center">
  <a href="https://recomplauncher.com"><picture><source media="(prefers-color-scheme: dark)" srcset="https://recomplauncher.com/assets/press/launcher/badge-light.svg"><img alt="Get it on RecompLauncher" src="https://recomplauncher.com/assets/press/launcher/badge-dark.svg" height="48"></picture></a>
</p>

<p align="center">
  <a href="https://github.com/Albeoris/Memoria.FF8/releases">Download</a> ·
  <a href="#about">About</a> ·
  <a href="#build">Build</a> ·
  <a href="#documentation">Documentation</a> ·
  <a href="https://github.com/Albeoris/Memoria.FF8/issues">Report a bug</a>
</p>

<p align="center">
  <a href="https://www.patreon.com/Albeoris/join"><img src="https://img.shields.io/badge/Support_on-Patreon-FF424D?style=for-the-badge" alt="Support on Patreon"></a>
  <a href="https://boosty.to/albeoris"><img src="https://img.shields.io/badge/Boosty-F15F2C?style=for-the-badge" alt="Support on Boosty"></a>
</p>

> [!IMPORTANT]
> This project ships **no game files**. You need your own legally acquired copy of the game you want to play. Each game runs independently. Switching between VII and VIII or loading their mixed saves requires both installations. Memoria is an independent fan project and is not affiliated with or endorsed by the games' rights holders.

Experimental FFVII supports the English Steam 2013 release and the current Steam/GOG release. The current release supports English, French, German, Spanish and Japanese.

## Legal Notice and Rights-Holder Information

This is an unofficial, non-commercial, independently developed game engine for FINAL FANTASY VII, FINAL FANTASY VIII and FINAL FANTASY IX. It is a fan-led software project, provided free of charge to support interoperability, preservation, and continued use of legally acquired copies of the games. It is not affiliated with, sponsored by, endorsed by, or approved by Square Enix or any other rights holder.

### Independent implementation

The engine is written from scratch in C#, using its own implementation to reproduce the original engines' behavior and read compatible game data. It is not a recompilation of the original executables or a translation of the original games' source or machine code. The implementation does not incorporate copied original engine code.

### Original game required; no game content distributed

This repository and its official releases do not include or redistribute original game executables, proprietary engine code, or game assets, including data archives, scripts, dialogue, maps, textures, models, fonts, music, sound effects, and video. The engine reads the necessary game content from files supplied locally by the user.

To play FINAL FANTASY VII, FINAL FANTASY VIII or FINAL FANTASY IX with this engine, users must own a legitimate copy of the relevant game and supply the required data from a supported edition. Copies obtained through Steam, GOG, or original physical media may be used where the corresponding edition is supported. The project does not provide the games and is not a substitute for acquiring them legally.

The project does not provide unauthorized game downloads, cracks, or activation keys. Nothing in this notice grants permission to redistribute game content or circumvent DRM or other access controls.

### Ownership and licensing

All rights in FINAL FANTASY VII, FINAL FANTASY VIII and FINAL FANTASY IX, their content, names, characters, artwork, and associated trademarks remain with their respective rights holders. References to the games and storefronts identify compatibility and acquisition sources only; they do not imply affiliation or endorsement.

The project's software license covers only material its contributors are entitled to license. Third-party components remain subject to their respective licenses. No license to the original games, their content, or their trademarks is granted. The description of this project as non-commercial states the maintainers' purpose and distribution model; it does not add restrictions to the applicable software licenses.

### Rights-holder contact

Rights holders or their authorized representatives with a specific concern are invited to contact **albeoris@gmail.com**. Please identify the material in question, its location in the repository or a release, the rights concerned, and your authority to act.

We will review concerns promptly and in good faith and address confirmed issues appropriately. Where practical, please contact us before submitting a takedown request so that misunderstandings or isolated issues can be resolved without unnecessarily affecting independently developed code. This is a voluntary request and does not limit any rights or remedies.

## About

FINAL FANTASY VII is the current development focus. Experimental gameplay is available from the launcher's **FINAL FANTASY VII** tab, with a validated story route from New Game to the world map after leaving Midgar. See [FFVII gameplay and setup](docs/developers/ff7-experiment.md).

The FINAL FANTASY VIII gameplay baseline is **English Steam 2013 on Windows x64**. Native Linux and macOS packages are available for testing. English Remastered has a verified opening route from New Game into the classroom. Further Remastered gameplay remains experimental, with an explicit error at unsupported boundaries.

The experimental **FINAL FANTASY IX** tab uses the Windows x64 Steam installation. See [FFIX setup, saves and automatic play](docs/developers/ff9.md). See [Cross-world play](docs/developers/cross-world.md) for mixed parties, shared saves and the current limits in VII, VIII and IX.

Watch the [gameplay video](https://youtu.be/QnqDSBLkN58).

## Play

Download the archive for your system and follow its setup guide. On Linux, Steam Deck and macOS, the same terminal command installs or updates to the current stable build. See [GitHub Releases](https://github.com/Albeoris/Memoria.FF8/releases) and [installation and first launch](docs/players/getting-started.md#choose-your-platform).

In RecompLauncher, open the entry for your game and edition, then select its installation folder in Easy Setup. When playing FFVII, you can leave the FFVIII folder empty until you want to use both worlds. See the [RecompLauncher setup guide](docs/players/getting-started.md#recomplauncher) for details.

FFmpeg setup shows download progress and keeps waiting if the connection pauses. After 60 seconds without response headers or download data, it reports that the transfer may be stalled. Use **Cancel setup** to stop; closing the launcher cancels setup and waits for temporary files to be removed.

The Memoria launcher checks the stable and nightly update channels at startup. Existing launchers using the original update feed can update to the 0.10.3 bridge release. The bridge and newer launchers read the current channel information from GitHub Releases. Use **Latest release** or **Nightly** to download and install the selected build, including while the game is running. Installation shows its version and download size before confirmation. Switching channels can install an older build. After downloading and verifying the package, the launcher asks whether to restart for installation. Choose **No** to keep playing and retain the package. Selecting the same channel again checks for a newer package and reuses the verified download when unchanged. Play remains available if an update check fails.

**Official mod details** shows new downloadable official mods, installed versions, updates, sizes and compatibility for the selected installation. Use **Manage mods in game** to go directly to the Mods menu. While Memoria is running, open **Mods** in that game. The game handles downloading, verifying and installing mods. Engine and mod checks run independently, and public downloads require no GitHub account.

If you accept a restart while playing, Memoria asks the game to create one separate save with a unique name under `%LOCALAPPDATA%/Memoria.FF8/auto-update/`. Only after the game confirms that save does the launcher close it, install the update, and automatically start the new version with that save. Ordinary save slots are untouched, and the automatic save remains available afterward. If the game cannot save at the current event boundary or does not answer, the launcher displays the game's reason or the timeout, keeps the download, and asks you to finish and close the game yourself before installing.

Updates verify the archive's GitHub SHA-256 digest and its complete file inventory before installation. A separate copy of the launcher waits for the current process to close, backs up existing distribution files, installs new files, removes obsolete distribution files, and restarts Memoria. Mods, saves, settings and files outside the distribution inventory are preserved; conflicting unowned application files stop installation. Bundled native mod files update only while unchanged from their previous defaults; edited or pre-existing native mod files are preserved. Run the launcher from a writable extracted folder and close any game processes started outside this launcher before updating. No administrator rights are requested.

The distribution inventory is `Data/distribution.json`. Older archives without this inventory must first be extracted into a new folder. Do not unpack an archive over an existing installation: obsolete files would remain. Failed installation restores the previous files; after interruption, startup attempts recovery from `.memoria-update`. Keep that folder if recovery reports an error, close processes using the installation, and start the launcher again. The next update removes the previous completed transaction's temporary files and backups.

If the Linux launcher closes after you confirm an update and the version stays the same, manually extract a build with the updater fix into a new folder. This issue affects releases 0.7.17 and 0.7.20. Move your mods, saves and settings as needed. You can install later updates from the new launcher.

Use **Report error** after a failure to prepare a public diagnostics ZIP and open a filled GitHub draft. Attach the ZIP in your browser before submitting. See [error reporting](docs/error-reporting.md) for contents, recovery actions and reproduction saves.

## Build

From a source checkout, use Windows, PowerShell 7 and the .NET 10 SDK:

```powershell
./Build.ps1
```

This validates and packages the distribution. Run focused tests for the changed contract separately; see [Build and test](docs/developers/building-and-testing.md). The optional `-Test` switch runs broader checks, including the entire Runtime.Tests project and its battle-effect tests.

Release CI builds native distributions for Windows x64, Linux x64, and macOS on Intel and Apple Silicon. See [cross-platform packaging and validation](docs/developers/cross-platform.md). Windows developers can run Linux checks through WSL2 or a configured SSH hardware target. See [Linux testing](docs/developers/linux-testing.md).

GitHub Actions serializes packaging by commit SHA. Main pushes, version tags and manual reruns reuse the same tested archives for each platform, including when a tag is pushed after its main build finishes. Release and nightly publication use those archives. Failed builds can be retried and successful builds are reused after an upload or publication failure.

Distribution artifacts are retained for 90 days. If an original archive expires or is deleted, publication fails. Use the corresponding original archive from an existing release for manual publication in that case. CI caches NuGet packages and uploads the distribution archives with their existing compression.

On Windows, the build produces `artifacts/Memoria-FF8-win-x64.zip` with this layout:

```text
Memoria.Launcher.exe
Data/
  BundledMods/
    Memoria/
      Depixelation/
Mods/
  Tonberry/
  Demaster/
  Junction/
```

For FFVII and crossover games, open **Mods** and search for `7th Heaven`. The [FFVII package guide](docs/modding/seventh-heaven.md) covers downloads, comparison with the installed game and manual setup under `Mods/SeventhHeaven/`.

Tonberry, Demaster and Junction directories are empty and ready for user-installed mods. The mod manager groups the built-in components and optional official downloads under **Memoria**. Open it to configure individual components and game rules. Game-directory and selected user mods take priority over bundled files with the same package ID and relative path. Bundled files fill missing paths and stay under `Data/` so existing launchers can install future releases. See [Memoria settings](docs/modding/behaviors.md) and [official downloads](docs/players/official-mods.md).

Choose **Game resource language** in the launcher when a file replacement uses language-specific game resources. **Auto** keeps the installed source's default. The choice applies on the next launch; it changes neither the executable profile nor the interface language. A matching resource must exist in the installation or enabled mods; another language is never used as a fallback. The direct game command accepts `--resource-language en|fr|de|es|it` (or `auto`).

The required Albeoris.Frameworks source is [vendored](vendor/Albeoris.Frameworks/README.md). No sibling repository or submodule is needed. See [Build and test](docs/developers/building-and-testing.md) for development builds, test projects and optional local inputs.

## Documentation

The [documentation index](docs/README.md) is the starting point for players, mod authors and engine developers.

| Topic | Guides |
| --- | --- |
| Playing | [Controls](docs/players/controls.md), [saves](docs/players/saves.md), [magic rules and Smart Attack](docs/players/magic-system.md), [Debug Room](docs/players/debug-room.md). |
| Mods | [Textures](docs/modding/texture-mods.md), [file replacements](docs/modding/file-replacements.md), [native field mods](docs/modding/field-mods.md), [menu appearance presets](docs/modding/menu-appearance.md). |
| Engine development | [Architecture](docs/developers/architecture.md), [UI](docs/developers/ui-framework.md), [rendering](docs/developers/rendering.md). |
| Tools and automation | [Command line](docs/reference/command-line.md), [environment variables](docs/reference/environment-variables.md), [control API](docs/reference/control-api.md), [automatic exploration](docs/players/automatic-exploration.md). |
| Other resource formats | [Experimental Remastered provider](docs/developers/remastered-resources.md); bounded opening-route support and remaining limitations. |
| FINAL FANTASY VII | [Experimental gameplay](docs/developers/ff7-experiment.md), including launcher setup, the validated route and current limits. |
| FINAL FANTASY IX | [Installation, controls, saves and automatic play](docs/developers/ff9.md). |

## Automated releases

Successful pushes to `main` update the `nightly` prerelease. Tags matching `v*` publish versioned releases. GitHub Actions uses the .NET 10 SDK supplied by its Windows runner.

The source is MIT licensed. See [LICENSE](LICENSE) and [third-party notices](THIRD-PARTY.md).

Live scenes use GPU rendering by default. The `--software-renderer` option selects CPU rendering explicitly for controlled debugging; headless previews keep their software renderer. See [rendering and shader development](src/Memoria.FF8.Rendering/README.md#live-gpu-rendering-and-software-diagnostics).
