# Installation and first launch

[Documentation](../README.md) / Players

## Requirements

- Your own installed copy of FINAL FANTASY VII (current Steam or GOG, or English Steam 2013) or FINAL FANTASY VIII (English Steam 2013 or English Remastered).
- A writable directory for the extracted Memoria package and write access to your user data directory for the downloaded media tools.

The release includes the .NET runtimes it needs. Remastered support is experimental. The English edition has a verified opening route from New Game into the classroom. See [Remastered resources](../developers/remastered-resources.md).

## Experimental FINAL FANTASY VII gameplay

Switch to **FINAL FANTASY VII**, select your installed copy, then choose **Start FFVII debug**. You can play with FFVII alone. To [download or select a translation](../modding/ff7-localization.md), open **Language** on the FFVII Play page or title screen. For [Cross-world play](../developers/cross-world.md), select the other installations in their own tabs before launching. See [FFVII gameplay and setup](../developers/ff7-experiment.md) for the validated route and current limits.

## Launcher language

The launcher follows your system language by default and uses English if that language is unavailable. Open **Settings → Interface language** to choose English, French, German, Spanish, Italian, Japanese, or Russian. The launcher saves your choice and applies it the next time it opens. Select **Restart launcher now** to apply it immediately.

To change the game's language or install a translation, use the language selector on **Play**.

To edit a field, select a Classic installation and open **Tools → Field editor**. See the [editor walkthrough](../modding/field-editor.md) to edit the training-center corridor and test it with a chosen party.

## Manage storage

Open **Maintenance** in the launcher to see how much space Memoria uses. Expand a section to inspect locations, and use **Open folder** to browse them in the file manager. Close the game before clearing files through Maintenance. To uninstall an individual mod during play, open **Mods > Installed**.

- **Disposable files** includes old logs, downloaded installers, and unused mod installation files. Clearing downloads removes the offline copies.
- **Rebuildable caches** includes extracted resources, previews, and the Junction catalog cache. The next launch or catalog refresh may take longer.
- **Review untracked files** opens a folder tree with no items selected by default. Select files or folders you recognize and want to remove permanently.
- **Installed mods** and **Delete specific saves** show individual choices and ask for final confirmation. Mods required by other installed mods stay protected until their dependents are removed, even when those dependents are disabled.
- **Protected storage** includes engine files, preferences, original saves, official catalog records, and files still needed for recovery. Memoria retires mod rollback files after the associated operation finishes.

## Choose your platform

- [Windows x64](#windows-x64)
- [Linux x64](#linux-x64)
- [Steam Deck](#steam-deck)
- [macOS Intel and Apple Silicon](#macos-first-launch)

For manual installation, choose a versioned release or the `nightly` prerelease from [GitHub Releases](https://github.com/Albeoris/Memoria.FF8/releases).

### Install or update from a terminal

Close Memoria and its launcher before updating. Open a terminal in your Linux desktop session, Konsole in Steam Deck Desktop Mode, or Terminal on macOS 26 or later, and run the installer.

```sh
sh -c 'installer=$(curl --disable -fsSL --proto "=https" --proto-redir "=https" https://github.com/Albeoris/Memoria.FF8/releases/latest/download/install.sh) && sh -c "$installer"'
```

GitHub's **Latest** release supplies the installer and the update manifest pointer. The installer uses the stable version selected by that pointer, which can be newer than the GitHub **Latest** release. It verifies the download before installing or updating Memoria, then opens the launcher. Run the same command again when you want to check for and install a newer stable build. The Unix ZIP packages use `unzip`.

For nightly builds, download `install.sh` from the rolling prerelease and run `sh install.sh`. That script reads the nightly channel from the same pointer. [Nightly prerelease](https://github.com/Albeoris/Memoria.FF8/releases/tag/nightly)

### RecompLauncher

RecompLauncher support begins with Memoria 1.0.0. When Memoria appears in the RecompLauncher Catalog, install it there for launcher-managed updates.

To try a local build, download the archive for your platform from [Memoria Releases](https://github.com/Albeoris/Memoria.FF8/releases) and extract it to a writable folder.

| Platform | Archive |
| --- | --- |
| Windows x64 | `Memoria-FF8-windows-x64.zip` |
| Linux x64 | `Memoria-FF8-linux-x64.zip` |
| macOS Apple Silicon | `Memoria-FF8-macos-arm64.zip` |
| macOS Intel | `Memoria-FF8-macos-x64.zip` |

RecompLauncher currently distributes its macOS launcher for Apple Silicon. Memoria itself requires macOS 26 or later. See [macOS first launch](#macos-first-launch) for standalone instructions.

1. In RecompLauncher, open **Settings → Developers** and turn on **Developer tools**. This section is available to verified developers and users who already have a developer-mode local build.
2. Select **Add a build** and choose the extracted folder containing `recomplauncher.json`. Keep the `.app` bundle intact on macOS. Local builds are updated manually.
3. Open the entry for your game in **Library**. In **Easy Setup**, choose its installation folder. For FFVIII, select English Steam 2013 or English Remastered. For FFVII, choose **Final Fantasy VII (experimental)** for current Steam (app `3837340`) or GOG, then set **FFVII resource language**. Choose **Final Fantasy VII (English Steam 2013, experimental)** for Steam 2013 (app `39140`). That entry selects English automatically.
4. Press **Play** to start the selected game. The game page also offers VSync, the FPS counter, and music and sound effects volume. If Memoria offers to download optional FFmpeg tools, it asks for permission first.

Both FFVII entries offer **Final Fantasy VIII for world travel and mixed saves** as an optional input. For those features, select the FFVIII folder containing `FF8_EN.exe` (Steam 2013) or `main.zzz` (Remastered), then restart FFVII. You can keep playing FFVII if the folder is missing.

If you choose **Skip Easy Setup**, **Play** opens Memoria's native launcher so you can select the game and its installation folders there. If you have configured a game directory through custom launch options or the environment, **Play** uses that directory.

Each RecompLauncher installation keeps its saves, settings, mods and logs in `recompdata` within the installed build folder. Use **Open Mods Folder** on the game page to open `recompdata/Mods`.

The in-game save and transfer menus use separate original-format banks in a RecompLauncher session. These start empty. To bring in an existing compatible save, close the game and copy the save file into the appropriate managed bank folder. Keep Steam profile metadata such as `metadata.xml` in its original Steam folder. See [save compatibility](saves.md).

| Original-format bank | Managed folder |
| --- | --- |
| FFVIII Steam 2013 | `recompdata/saves/ff8-original/classic` |
| FFVIII Remastered | `recompdata/saves/ff8-original/remastered` |
| FFVII PC | `recompdata/saves/ff7/original` |

## Windows x64

1. On Windows 10 or later, extract `Memoria-FF8-windows-x64.zip` into a new writable folder. The 0.10.3 bridge release uses `Memoria-FF8-win-x64.zip`. Keep `Data/` beside `Memoria.Launcher.exe`.
2. Open `Memoria.Launcher.exe`.
3. Select **FINAL FANTASY VIII** in the game selector, then choose your installation on the **Play** page or use **Browse** to select its folder.
4. Approve [FFmpeg setup](#ffmpeg-setup) when prompted, wait for validation, then press **Play**.
5. On the title screen, choose **New Game** or **Continue** to load a [compatible save](saves.md).

Under **Settings → Graphics backend**, **Auto** starts with Direct3D 12 on compatible Windows systems and can retry with Vulkan if graphics initialization fails. After an update, an existing Direct3D 11 preference changes automatically to Direct3D 12 when Windows provides the required graphics APIs, or to Vulkan otherwise. You can change the selection in the launcher. For missing game data or an unsupported event, see [startup troubleshooting](#if-startup-fails).

## Linux x64

The [terminal installer](#install-or-update-from-a-terminal) installs or updates Memoria in `~/Games/Memoria-FF8`, adds **Memoria FF8** to the applications menu and opens the launcher. It also creates a shortcut in your configured desktop folder when available. You can also use the launcher's **Updates** page to switch releases.

Select FFVII or FFVIII in the launcher. Choose the installation for that game or use **Browse** if it is missing. Start the game and approve FFmpeg setup if prompted. The Linux package requires Vulkan graphics and working desktop and audio libraries.

### Manual Linux installation

1. Use an x64 desktop session with working Vulkan graphics, fonts and fontconfig, X11 or Wayland libraries, and audio. Ubuntu 24.04 x64 is the project's Linux CI baseline. Dependency package names may differ on other distributions.
2. Extract `Memoria-FF8-linux-x64.zip` into a new writable folder with an archive tool that preserves executable permissions. Run these commands from the download directory.

   ```bash
   mkdir -p "$HOME/Games/Memoria-FF8" &&
   unzip Memoria-FF8-linux-x64.zip -d "$HOME/Games/Memoria-FF8" &&
   cd "$HOME/Games/Memoria-FF8" &&
   ./Memoria.Launcher
   ```

   The 0.10.3 bridge release ships `Memoria-FF8-linux-x64.tar.gz`. For that archive, use `tar -xzf Memoria-FF8-linux-x64.tar.gz -C "$HOME/Games/Memoria-FF8"`. Use a fresh destination for each manual installation and keep `Data/` intact. If a file lost its executable permissions, re-extract with a tool and filesystem that preserve them.

3. Select **FINAL FANTASY VIII** in the game selector, then use **Browse** to select your installed game. This also works for Steam libraries or Wine/Proton installations that the launcher does not find automatically.
4. Approve [FFmpeg setup](#ffmpeg-setup) for native Linux `ffmpeg` and `ffprobe`, wait for validation, then press **Play**.

Run `sh Data/Desktop/install-desktop.sh` from the extracted package to create the applications menu entry and desktop shortcut. Run it again after moving the package.

If startup reports a missing shared library, install the matching Linux runtime package through your distribution's package manager. Run `./Memoria.Launcher` from a terminal to retain the immediate startup error. The native Memoria package runs without Proton. GPU, audio and gameplay acceptance require testing on the target hardware.

## Steam Deck

Install your copy of FFVII or FFVIII through Steam. Select **Steam → Power → Switch to Desktop** and make sure Steam is running with the account you want to use. Open **Konsole** and run the [terminal installer](#install-or-update-from-a-terminal).

The installer opens the native Linux launcher and registers **Memoria FF8** in the KDE application menu and your configured desktop folder, if available. When Steam is running and the SteamOS helper is available, the installer also asks Steam to add **Memoria FF8** as a non-Steam game. If Steam was closed, open it and run `sh Data/Desktop/install-desktop.sh` from the package folder.

1. Select the installed game in Memoria. If you need its path for **Browse**, open the game's **Properties → Installed Files → Browse** in Steam.
2. Finish FFmpeg setup and try **Play** in Desktop Mode.
3. In desktop Steam, look for **Memoria FF8** in your library. Leave forced Steam Play compatibility off for this native shortcut. If the shortcut is missing, use the steps below.
4. Return to Gaming Mode and open **Memoria FF8** in the **Non-Steam** library. Use a gamepad layout. In the launcher, navigate with the D-pad or left stick, press **A** to confirm and **B** to go back. See [launcher controller controls](#launcher-controller-controls).

For a manual archive install, follow the [Linux archive instructions](#manual-linux-installation) and run the desktop registration command from the extracted package. If the shortcut is missing after registration, open Steam in Desktop Mode and choose **Add a Game → Add a Non-Steam Game**, select **Memoria FF8** and click **Add Selected Programs**. If it is missing from the list, use **Browse** to select the extracted `Memoria.Launcher` and set **Start In** to its containing folder. See [Valve's Desktop Mode FAQ](https://help.steampowered.com/en/faqs/view/671A-4453-E8D2-323C).

If you moved the package, remove the old shortcut from Steam first. To request a shortcut again after a move, deletion or Steam account switch, sign into the intended account in Desktop Mode and run `sh Data/Desktop/install-desktop.sh --add-to-steam` from the current package folder.

To remove the shortcuts, remove **Memoria FF8** from the Steam library and delete `org.memoria.ff8.desktop` from your configured desktop folder and `${XDG_DATA_HOME:-$HOME/.local/share}/applications`. Delete `.org.memoria.ff8-steam-requested` from the same `applications` folder to clear the recorded request.

In the game, try **Borderless** window mode and choose frame rate limits that suit your display. Actual frame rates may fall below the configured cap. If the game fails to start in Gaming Mode, try the same launch in Desktop Mode and keep the error output for a report. There is no tested Proton fallback for this setup.

## macOS first launch

The [terminal installer](#install-or-update-from-a-terminal) selects the stable Intel or Apple Silicon build, verifies its checksum and app signature, and installs or updates `~/Applications/Memoria.FF8.app`. In the launcher, select your local FFVII or FFVIII PC installation and start the game. Approve FFmpeg setup if prompted. If macOS asks for approval, follow step 3 below.

### Manual macOS installation

1. Use macOS 26 or later on a Metal-capable Mac. Download `Memoria-FF8-macos-x64.zip` for Intel or `Memoria-FF8-macos-arm64.zip` for Apple Silicon. The 0.10.3 bridge release uses `Memoria-FF8-osx-x64.tar.gz` and `Memoria-FF8-osx-arm64.tar.gz`.
2. Extract the archive, move the complete `Memoria.FF8.app` to a writable location such as `~/Applications`, and open it.
3. The app has an ad hoc integrity signature and ships without Apple Developer ID notarization. If macOS blocks the first launch, go to **System Settings → Privacy & Security → Open Anyway**, if offered. See [Apple's instructions](https://support.apple.com/en-us/102445).
4. Select your game in the game selector, then use **Browse** to select its complete PC installation. For FFVIII, keep **Model resources** on **Same as game** for the first launch.
5. Approve [FFmpeg setup](#ffmpeg-setup) for the native prebuilt LGPL package. If that fails, the launcher can offer a source build. If prompted, install the Xcode Command Line Tools, then start setup again.
6. After validation, press **Play**.

If **Open Anyway** is unavailable, use `shasum -a 256` with the archive filename and compare the result with the SHA-256 shown for the matching GitHub release asset. If you trust the release and the digests match, you can remove quarantine from that app alone. Substitute the actual app location:

```bash
xattr -dr com.apple.quarantine "$HOME/Applications/Memoria.FF8.app"
```

If the app still fails, keep the error and check the signature with `codesign --verify --deep --strict --verbose=4 "$HOME/Applications/Memoria.FF8.app"`. Keep the bundle intact and store saves and user mods outside it.

## After the first launch

The launcher remembers the selected folder after a successful start and offers it as the last-used installation on later launches. It reads the game data from the selected folder. On Windows, the selection is saved in `%LOCALAPPDATA%/Memoria/FF8/launcher.json`.

## Launcher pages

**Play** selects the installed game; the header also offers experimental FINAL FANTASY VII. The Play button stays in the upper-right corner, beside the game selector. Progress and cancellation appear on the relevant Settings or Updates page.

**Mods** provides Installed and Catalog views with search, category filters, component enablement, details and download controls. Missing official components can be queued together. Use the in-game manager for advanced options and load order; see [Downloading mods](mod-library.md).

**Settings** saves renderer, language, achievement connection and close-after-launch preferences. Appearance follows the system or uses Dark/Light immediately. Model resource overrides, FFmpeg setup and the Encoding Editor are under Advanced resources & tools.

Open **Language** under launcher **Settings** or on the game title screen. Expand a language to see the original edition and translations. Each translation shows its source and availability. Review the native game data and any required downloads before confirming. The launcher and game remember the same choice. Selecting **Original** switches back to the installed game text for that language. Manage language packages from **Language**.

Classic uses the installed native text resources. Choose a Junction translation under **Language** without changing the installed resource language. Remastered lists the native languages found in the selected installation. You can browse saved listings and select available local editions offline.

**Updates** has one download action. It uses GitHub's Latest release by default. Enable **Choose another release** to select another published tag, including prereleases and nightly. Tags appear newest first by update time, with their timestamp and time-zone offset. Packages are verified before installation; installing an older tag can downgrade the engine.

## Launcher controller controls

Use the D-pad or left stick to move focus to a nearby control in that direction. The south face button (**A** on Xbox and Steam Deck, **Cross** on PlayStation) activates it. The east face button (**B** or **Circle**) backs out of an open list or dialog. Hold a direction to repeat it.

Use the right stick to scroll and the shoulder buttons to change tabs in the Encoding Editor. To use a list, press the south button to enter it, move up or down, then press the south button again to accept. In the Encoding Editor, activating an editable text field opens an on-screen keyboard.

The launcher switches to controller navigation when you use the controller, and returns to keyboard or mouse navigation as soon as you use either.

## Model resources from another installation

The launcher's **Model resources** selector is independent of the game installation. **Same as game** keeps the default. Use its **Browse** button to select another complete installed edition when a texture pack requires that edition's models and UV layout. The choice is remembered and takes effect on the next start.

This selects matching visual model resources, including geometry, materials and model-part definitions. Scripts, text language, battle rules and native registration remain with the game installation. Models are matched by their logical resource identities and validated skeleton, animation and script-control contracts. Missing counterparts and incompatible contracts produce resource diagnostics rather than a guessed conversion. A PNG's name or dimensions alone cannot identify its intended geometry.

Direct engine launches can use `--model-source-dir <installed-game-folder>`; see [command line](../reference/command-line.md).

## FFmpeg setup

FFmpeg and FFprobe provide movie playback and replacement audio decoding. The launcher checks that both tools run, asks before downloading, verifies the download against a SHA-256 checksum and keeps license notices alongside the tools. The launcher and game share the managed directory across releases:

| Platform | Default media tools directory |
| --- | --- |
| Windows | `%LOCALAPPDATA%/Memoria.FF8/media-tools/` |
| Linux and Steam Deck | `$XDG_DATA_HOME/Memoria/FF8/media-tools/` (defaults to `~/.local/share/Memoria/FF8/media-tools/`) |
| macOS | `~/Library/Application Support/Memoria/FF8/media-tools/` |

Download progress shows received bytes and, when the server supplies a file size, a percentage. Verification, extraction and executable checks have separate stages.

After 60 seconds waiting for response headers or more data, the launcher reports a possible stall and keeps waiting. Use **Cancel setup** or close the launcher to stop. Setup failures show the reason and manual installation instructions.

For manual setup on Windows or Linux, use the matching x64 LGPL static archive. Copy `ffmpeg.exe` and `ffprobe.exe` on Windows or the executable `ffmpeg` and `ffprobe` files on Linux from the archive's `bin/` directory to the managed directory. Keep the archive's license and copyright notices there and restart the launcher to validate the tools. See [BtbN/FFmpeg-Builds](https://github.com/BtbN/FFmpeg-Builds/releases/latest).

On macOS, setup checks the architecture-specific prebuilt LGPL FFmpeg package against a pinned SHA-256. If the download or its validation fails, setup can offer a build from the official FFmpeg source release. If prompted, install the Xcode Command Line Tools, then start setup again. The build takes several minutes. If it fails, see `ffmpeg-build.log` beside the tools. The launcher requires an LGPL build, so Homebrew's GPL-enabled `ffmpeg` is rejected.

Set `MEMORIA_FF8_MEDIA_TOOLS` to select another media directory for both the launcher and engine. Direct engine launches can override it with `--media-tools`; see the [command line](../reference/command-line.md) and [environment reference](../reference/environment-variables.md). The launcher requires ready media tools before starting a game. A direct engine launch may continue without them, but movie-dependent scenes can then fail to continue.

## New Game battle options

**Limit once per turn** is Off by default. When enabled, each character gets one Limit availability check per ATB cycle. Switching allies or reopening the command menu keeps the first result, including a failed check. Another check becomes available after the gauge resets and fills again, such as after acting or being defeated and revived. Saving and loading preserves the result. The option belongs to the saved game and can also be changed under Settings → Game & Battle → Battle rules between battles; enabled saves use the Memoria format.

**Selphie card Slots** replaces Selphie’s ordinary Slot rerolls with one choice from 3, 5, 7 or 9 cards, according to her current Crisis Level. Each card independently starts revealed with a 50% chance; hidden cards can also be chosen. Confirm one card to cast its stored spell and count. You cannot cancel or reroll the deal. Enable it before **Begin** in New Game or under **Settings → Game & Battle → Battle rules** between battles. It defaults to **Off** on Normal and Hard; Hardcore always enables and locks it. The choice belongs to the save, requires Memoria format when enabled, and applies to subsequent battles.

**Draw once per spell** is Off by default. When enabled, successful Draw Stock or Draw Cast exhausts that spell on that enemy for the whole party until battle ends; a failed Draw does not. Choose it in New Game or change it outside battles under **Settings → Game & Battle → Magic and Guardian Forces**. The choice belongs to the saved game, enabled saves use Memoria format, and Title edits set the default for future games. See [Magic rules](magic-system.md) for details.

## Start from source

Follow [Build and test](../developers/building-and-testing.md) to create the same package locally. For a direct development launch, set `MEMORIA_FF8_GAME_DIR` to your installation and run from the source root:

```powershell
dotnet run --project src/Memoria.FF8.App -c Release -- --game-dir "$env:MEMORIA_FF8_GAME_DIR"
```

The direct engine has additional launch and diagnostic modes documented in the [command-line reference](../reference/command-line.md).

## Config

Config contains **Graphics, Audio, Controls, Interface, Gameplay and Mods**. Graphics groups the four scene frame limits; Interface groups text/fonts and battle cursor memory. Gameplay separates Combat, Magic and Guardian Forces, and Exploration and saving. Mods provides a searchable package table with independent status and format filters, full-page navigation, and selected-package details. Click a row or press Confirm to open its card. Choose **Enable** or **Disable** to change the requested setting. Runtime status separately shows what is currently in use, including failed or blocked changes. Actions includes diagnostics, package settings and the automatic enablement policy. Open **Workshop** for lighting, 3D field scenes, GF abilities and translations.

Presentation, audio, bindings and controller preferences are shared across saves and saved when accepted. Game rules during play belong to the current session: save the game normally to retain them. At Title, supported rule defaults configure future games; Shared magic stock, Infinite magic and Smart Attack are choices for the next New Game. Pending magic changes wait for a safe boundary and may require review. Quick-save retention has a draft and deletion confirmation; see [saves](saves.md).

## Difficulty

Choose **Difficulty** before pressing **Begin** in New Game, or change it later under **Settings → Game & Battle → Battle rules**. The choice belongs to the current save; changing it at the title screen sets the default for future games.

- **Normal** preserves reduced enemy magic damage and hidden random idle turns.
- **Hard** removes the enemy magic damage reduction and hidden random idle turns. Explicit scripted do-not-attack actions and state-dependent waits remain.
- **Hardcore** includes the Hard rules and enables its required gameplay rules. You can change difficulty before **Begin**; after the game starts, Hardcore and its required rules are locked. GF Transformations, ATB mode and rare-card markers remain editable. Smart Attack is always available through the character’s Attack command choice.

All difficulties use the same initial ATB calculation for party members and enemies, including each participant's current Speed. Status restrictions and equipped initiative abilities still apply. Hard and Hardcore require a Memoria save slot so the choice survives loading.

Outside New Game+, Hardcore raises the enemy level cap to 110 and adds 10 levels to the party average used for enemy scaling. Normal and Hard cap enemies at 100 and use the party average directly. All three difficulties cap character levels at 100. [New Game+](new-game-plus.md) lets you choose these values for each run.

## If startup fails

| Symptom | Check |
| --- | --- |
| Missing engine or dependency | Extract the whole archive. Keep `Data/` alongside the Windows or Linux launcher. On macOS, move the complete `.app` bundle. |
| No installation found | Use Browse. Verify the selected folder contains the supported original installation. |
| Media setup fails | Check network and write access. Read the installation error or use manual setup above. |
| Game exits unexpectedly | The launcher shows the exit code, recent error output and the saved log path. Keep the log when reporting the issue. |
| A scene or feature is unsupported | Record the error and an independently loadable save when available. Do not assume a different resource provider makes the edition playable. |

Memoria is still in development. Current rendering, battle and event support has limitations; a successful launch does not establish complete game coverage. See [controls](controls.md), [saves](saves.md) and [Debug Room](debug-room.md) for everyday use.

The launcher captures game output in a UTF-8 log and shows the log path after a failure. Windows uses `%LOCALAPPDATA%/Memoria/FF8/logs/`. Linux and Steam Deck use `$XDG_STATE_HOME/Memoria/FF8/logs/` (defaults to `~/.local/state/Memoria/FF8/logs/`). macOS uses `~/Library/Logs/Memoria/FF8/`. If the normal path cannot be written, the launcher tries `Memoria.FF8/logs/` in the system temporary directory. For direct engine launches, capture the output from its own console.

In the launcher, use **Mods → Install mods in** to choose where new mods are installed. **Memoria folder** uses the `Mods` directory beside the launcher or macOS app bundle. **Game folder** uses `Mods` inside the selected game installation. **AppData** on Windows uses `%LOCALAPPDATA%/Memoria/FF8/Mods`. **User data** uses `~/Library/Application Support/Memoria/FF8/Mods` on macOS and `$XDG_DATA_HOME/Memoria/FF8/Mods` on Linux, with `~/.local/share` as the Linux default for `XDG_DATA_HOME`. **Custom folder** uses the directory you select as the mod root.

Windows and Linux default to the Memoria folder. macOS defaults to User data. The launcher and direct game starts read the same saved choice. Installed mods stay available in their original directories until you update or remove them. A verified update moves the mod to the selected destination. Removal uses the directory that owns the installed mod. You can override the saved choice for a single direct launch with `--mods-dir <directory>`.
