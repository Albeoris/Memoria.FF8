# Build and test

[Documentation](../README.md) / Developers

## A clean checkout

Use PowerShell 7 and the .NET 10 SDK pinned by `global.json`. Complete self-contained distributions target Windows x64, Linux x64, Intel macOS and Apple Silicon macOS; see [Cross-platform desktop migration](cross-platform.md) and [Linux testing from Windows](linux-testing.md). Run commands from the directory containing `Build.ps1` and `Memoria.FF8.slnx`. Package restore needs access to the configured public NuGet feeds.

Runtime and JIT binaries must come from .NET 10, either the installed shared framework or the SDK's self-contained runtime pack. Build rules reject native runtime assets from legacy NuGet runtime packages. Keep these rules shared across applications, libraries and tests so transitive project references cannot reintroduce them. See [NuGet package pruning](https://learn.microsoft.com/en-us/nuget/consume-packages/package-references-in-project-files#prunepackagereference).

Game hosts also build the standalone PSF codec with CMake 3.20+ and a native C compiler (Visual Studio C++ tools on Windows). Its GPL source, build recipe and notices ship beside every host in `licenses/psf-decoder-source/`; no BIOS is bundled. For a cross-publish, supply a target-native codec directory through `MEMORIA_FF8_PSF_DECODER_DIRECTORY`; the publisher validates its target ABI. Otherwise build on the target OS. Ordinary C# audio-library and launcher-only builds do not require this codec build.

The codec's incremental CMake build lives under `artifacts/native/psf/<key>`, keyed by host project and target runtime. Override it with the MSBuild property `MemoriaPsfBuildDirectory` when needed; choose a directory outside the system temporary directory to avoid Visual C++ warning MSB8029.

```powershell
./Build.ps1
./Build.ps1 -RuntimeIdentifier linux-x64
./Build.ps1 -RuntimeIdentifier osx-x64
./Build.ps1 -RuntimeIdentifier osx-arm64
```

The script publishes a self-contained launcher and dispatcher for the selected architecture, and isolated Windows Direct3D 12 and Vulkan engines built from the same source, plus the legacy music payload for update compatibility. Linux and macOS offer Vulkan. It checks the actual published dependency assemblies, native ABI and backend-specific embedded shaders before packaging, including embedded codepage and menu resources. Original game data, media tool binaries, saves and fixture inputs are not bundled. See [graphics host selection](graphics-backends.md) and [shader generation](shaders.md).

Release packages enable `MemoriaPrecompile`: game hosts use ReadyToRun assemblies and server GC with two heaps while retaining `QuickJit=false`. App.Tests imports the same policy for published host measurements. Ordinary `dotnet build -c Release` retains `QuickJit=false` and the default GC policy; Debug is unchanged. To publish a matching standalone host, pass `-p:MemoriaPrecompile=true` and an explicit runtime identifier during restore/build and publish.

Generated directories live under `artifacts/package/<RID>`. The default distribution format builds the standard ZIPs used by nightly and v1.0.0 onward, including the root RecompLauncher profile. Select `-DistributionFormat Bridge` to reproduce the v0.10.3 archive layouts accepted by older Memoria updaters.

| Target | Modern ZIP | Bridge archive |
| --- | --- | --- |
| Windows x64 | `Memoria-FF8-windows-x64.zip` | `Memoria-FF8-win-x64.zip` |
| Linux x64 | `Memoria-FF8-linux-x64.zip` | `Memoria-FF8-linux-x64.tar.gz` |
| Intel macOS | `Memoria-FF8-macos-x64.zip` | `Memoria-FF8-osx-x64.tar.gz` |
| Apple Silicon macOS | `Memoria-FF8-macos-arm64.zip` | `Memoria-FF8-osx-arm64.tar.gz` |

Modern ZIPs serve both Memoria and RecompLauncher and contain `recomplauncher.json` at the archive root. The profile sits beside the signed `Memoria.FF8.app` on macOS and is inventoried on Windows and Linux. Both Unix formats preserve executable modes. Complete macOS packages require a native macOS build host for ad hoc signing and verification. The pinned MonoGame Mac runtime requires **macOS 26.0**, and CI uses macOS 26 for both architectures.

For catalog publication, use the modern archive names as exact asset patterns. To check a local build in RecompLauncher, extract the archive and select its root in Settings → Developers → Add a build. [Checking your file](https://github.com/elripalda/RecompLauncher/blob/main/docs/DEVELOPERS.md#checking-your-file)

Use `./Build.ps1 -ArtifactsDirectory /path/to/isolated-build` to place the build graph, native graphics outputs, package staging, archive validation and archives under another artifact root. Relative paths resolve from the caller's working directory. Omitting the option retains the default layout.

Allow space for the existing package and archive, the incremental build, the new package and archive, and one extracted copy. The archive checker removes its extraction before the updater test extracts its own copy in the system temporary directory. If a build fails, the script removes its staging directory unless it may contain local mods during package replacement. After a forced termination or a failed rollback, check staging and `package/<RID>.previous-*` for local mods before removing any files.

### Release size and build times

Windows game hosts ship the SkiaSharp and HarfBuzz native DLLs. Their external debugging symbols, `libSkiaSharp.pdb` and `libHarfBuzzSharp.pdb`, are available in the pinned native NuGet packages for debugging. Distribution validation checks the published Vulkan and Direct3D 12 host payloads for these two symbol files. The distribution inventory records the resulting files so existing launchers can remove previously shipped copies during an update.

Use the phase timings from a Release distribution build to compare native graphics preparation, managed build and publish, platform signing, archive creation, distribution validation and portable tests. Record the RID, source revision and cache state with a measurement. Publish includes ReadyToRun work where the selected host enables it. A platform's elapsed time includes its archive and updater checks. For a multi-platform release, use the slowest required runner and the final publication job to assess the critical path.

macOS bundles include the application icon in `Contents/Resources/application.icns`. Linux packages include the icon and desktop registration script under `Data/Desktop/`, within the updater-owned payload. After extracting a Linux package to its permanent location, run `sh Data/Desktop/install-desktop.sh` from the package directory. The script keeps its archived mode `0644` and sets the package as the working directory before running the launcher. It writes `${XDG_DATA_HOME:-$HOME/.local/share}/applications/org.memoria.ff8.desktop` in mode `0644`, using absolute launcher and icon paths. When `xdg-user-dir DESKTOP` provides an absolute directory distinct from the home and applications directories, registration creates the directory as needed and writes a copy in mode `0755`. Automatic updates preserve the package location and keep the bundled icon current.

On SteamOS, desktop registration sends the absolute menu entry path to `holo-add-to-steam` or `steamos-add-to-steam` when the helper is available and Steam is already running. The per-user `.org.memoria.ff8-steam-requested` directory next to the menu entry records successful dispatch. Failed requests can be retried by running the script again. Steam imports the launch paths, so rerun registration after moving the package and remove and re-add the Steam shortcut if present. See [Steam Deck setup and removal](../players/getting-started.md#steam-deck).

From the product directory, run `sh tools/packaging/tests/Desktop.Tests.sh` on Linux with `gio` and `flock`, and `sh tools/packaging/tests/Install.Tests.sh` on Linux or macOS. The tests mock SteamOS and the configured desktop directory.

### macOS toolchain

macOS distribution and launcher builds require Microsoft's .NET SDK (the `dotnet-sdk` Homebrew cask or the official installer). Homebrew's source-built `dotnet` formula publishes a runtime linked against Homebrew libraries, so the build stops early when it is active. The Homebrew `powershell` formula depends on that formula, so install PowerShell 7 as a .NET tool or from its official package instead:

```bash
brew uninstall powershell dotnet   # only if the formulae are installed
brew install --cask dotnet-sdk
hash -r
dotnet --info | grep "Base Path"   # expect /usr/local/share/dotnet/sdk/...
dotnet tool install --global PowerShell
echo 'export PATH="$PATH:$HOME/.dotnet/tools"' >> ~/.zprofile
export PATH="$PATH:$HOME/.dotnet/tools"
pwsh ./Build.ps1
```

The official `powershell-<version>-osx-arm64.pkg` (or `-osx-x64.pkg`) from the [PowerShell releases](https://github.com/PowerShell/PowerShell/releases) is a self-contained alternative to the .NET tool. Use `Build.ps1` for macOS packages.

Apple Silicon packages ship native arm64 executables. On a Mac, the default RID follows the hardware, including when the shell runs under Rosetta. CI and releases include both Mac architectures. FFmpeg and FFprobe must also be native arm64 (or universal) LGPL builds on Apple Silicon; Homebrew's `ffmpeg` enables GPL components and is rejected. On macOS the launcher's FFmpeg setup offers a pinned prebuilt LGPL FFmpeg 9.0.1 package first and, if that fails, offers to build FFmpeg 9.0.2 from the official source release (pinned SHA-256, signature checked against the FFmpeg release key when pinned) with LGPL-only, system-library configuration and only the encoders and muxers playback uses; it needs the Xcode Command Line Tools and writes `ffmpeg-build.log` beside the tools.

Release distributions restore a [pinned native graphics package](native-graphics-packages.md) for Vulkan on every RID. The Windows release workflow builds the BC7-capable Direct3D 12 runtime from its pinned source recipe. A local Release build without a source option restores the pinned Direct3D 12 package and uses its RGBA fallback. Each restore verifies the archive and build receipt before staging the backend's runtime and notices. Initial restore needs access to the producer's public GitHub Releases. The PSF codec still uses its own native build or a prepared target-native directory.

To reproduce the Windows release workflow locally, run `./Build.ps1 -RuntimeIdentifier win-x64 -BuildDirect3D12FromSource`. PowerShell resolves the Direct3D 12 compiler and Windows SDK through the source recipe. The Vulkan package still comes from its published pin.

Use `./Build.ps1 -BuildNativeFromSource` to reproduce the bundled [Vulkan](../../vendor/MonoGame.Native.Vulkan/README.md) and [Windows DX12](../../vendor/MonoGame.Native.DX12/README.md) source recipes. A Windows source build needs Git, CMake, Visual Studio C++ desktop tools and the Windows SDK. Linux Vulkan source builds can use a native toolchain or a configured WSL2 distro. `./tools/Test-Linux.ps1 -SetupDependencies` installs ordinary Ubuntu native build dependencies.

| Output | Purpose |
| --- | --- |
| `artifacts/package/win-x64/Memoria.Launcher.exe` | Start the local packaged application. |
| `artifacts/package/win-x64/Data/` | Engine, runtimes, audio host and distribution notices. |
| `Data/LauncherThirdParty/` | Notices published by launcher dependencies. The Windows launcher runtime stays inside the executable. |
| `artifacts/package/win-x64/Data/Memoria.FF8.exe` | Dispatcher; selects a backend and waits for the actual game. |
| `Data/FieldEditor/Memoria.FieldEditor.exe` | Independent desktop field editor. The launcher opens it from Tools with the selected installation and dispatcher. |
| `Data/Game/dx12/`, `Data/Game/vulkan/` | Isolated Windows graphics hosts sharing gameplay/rendering source. |
| `Data/BundledMods/` | Bundled native `Memoria/Depixelation` defaults, discovered after user packages. |
| `Mods/` | Slots for user mod packages beside the launcher. |
| `artifacts/Memoria-FF8-win-x64.zip` | The distributable archive; its root contains the launcher, `Data/` and `Mods/`. |

`Build.ps1` replaces the generated engine payload on a successful build and keeps the local `Mods/` directory and mod-library state at their original paths. Package validation uses a clean archive so local mods stay on the machine that installed them.

Use `./Build.ps1 -Configuration Debug` for a Debug package. `Release` is the default.

## Dependencies and project builds

Open [Memoria.FF8.slnx](../../Memoria.FF8.slnx) in your IDE, or build it directly:

```powershell
dotnet build Memoria.FF8.slnx -c Release
```

For the complete Native graph, including all tool and test assemblies without executing tests:

```powershell
dotnet build Memoria.FF8.Native.slnx -c Release -p:MemoriaTargetRuntime=linux-x64 -p:MemoriaGraphicsBackend=Vulkan -p:TargetFramework=net10.0 -m:1 --artifacts-path artifacts/native-linux
```

Use `osx-x64` for Intel Mac and `osx-arm64` for Apple Silicon. `MemoriaTargetRuntime` chooses native packages at solution level; individual publishes use `-r`. Compilation includes battle-effect test assemblies; execution still requires an authorized affected-effect selection.

The distribution script builds a complete RID-specific, self-contained graph with its final debug settings, then publishes Vulkan, dispatcher, music and launcher payloads with `--no-build` from that graph. Direct3D 12 uses its own backend output. The portable test step uses the same graph properties and binaries. This differs from the framework-dependent manual graph above: `MemoriaBuildRuntimeIdentifier` applies the selected RID during project evaluation, because the SDK rejects a solution-level `RuntimeIdentifier`. Run `Build.ps1` for the complete packaging contract; each `dotnet` call reports its elapsed time.

The required Albeoris.Frameworks source closure is included in [vendor/Albeoris.Frameworks](../../vendor/Albeoris.Frameworks/README.md), with its license, upstream revision and retained changes. No sibling checkout or submodule is needed. NuGet versions are centralized in [Directory.Packages.props](../../Directory.Packages.props).

Ordinary builds copy bundled native mod files into `BundledMods/Memoria` beside the app and launcher, updating changed source defaults. Edit source packages under `Mods/Memoria` to change future distributions. User preferences and behavior overrides stay in the writable `Mods/Memoria` overlay; builds do not overwrite them.

Ordinary builds use the checked-in compiled title shader. Shader regeneration and artwork preparation are component authoring tasks; see [Rendering](rendering.md) and the linked component READMEs.

A source build can open the field editor from the launcher's Tools tab. Build the launcher, `Memoria.FieldEditor` and the selected `Memoria.FF8.App` backend into the same artifacts directory, or set `MEMORIA_FF8_FIELD_EDITOR_PATH` and `MEMORIA_FF8_APP_PATH` to their executables. The optional `FieldEditorPlayHostTests` viewport checks use `MEMORIA_FF8_APP_PATH`, an installed `MEMORIA_FF8_GAME_DIR` and `MEMORIA_FF8_FIELD_EDITOR_GRAPHICS_TEST=1`.

Application icons are checked in as ICO, ICNS, alpha BMP and PNG sizes from 16 to 1024 pixels. Their [generator](../../Artwork/Application/README.md) uses the same silver lion vector contours as the title screen. Native game windows load the embedded alpha BMP; Windows additionally selects small and large ICO images for its window metrics. Linux game and launcher window classes default to `org.memoria.ff8`, matching the desktop entry; explicit SDL window-class environment overrides are preserved.

## Launcher localization

Keep user-facing launcher text in [the launcher resource catalogs](../../src/Memoria.Launcher/Localization). Add the same semantic key to all seven `.resx` files and use `Ui.Get` with numbered format arguments for dynamic text. Translators can reorder arguments. Store settings and selection keys as stable identifiers, and display mod-supplied text in its source language.

The launcher build checks that every catalog has the same keys as English, that translations have values, and that keys passed to `Ui.Get` exist. Pass constant keys or select between constants so the compiler can check each key. If a translation is unavailable at runtime, the launcher uses the English string.

The launcher embeds the catalogs in its main assembly to preserve the package layout on every platform. The launcher tests verify that the embedded catalogs contain the same keys and compatible formats.

## Distribution checks

```powershell
./Build.ps1
```

This compiles the complete Native graph, publishes every applicable process, creates the target archive, extracts it into a fresh directory and validates inventory hashes, target-native ABI and Unix modes. The Windows bridge archive also passes the immutable first-updater gate. macOS signs nested code and the final app after metadata stamping, then checks Info.plist, native imports/search paths, its bundled Vulkan/Metal provider and strict native signatures on the extracted archive. A signing or verification failure stops the build before a publication receipt can be issued.

Every target archive also passes `DistributionArchiveTests` through the launcher's actual update extractor, so files accepted by the inventory checker must also satisfy update path ownership. The Linux launcher embeds managed assemblies and localized resources in its executable and ships native `.so` libraries beside it. Released schema 2 updaters reject an extensionless `createdump` helper at the root, so the Linux launcher publish excludes it. The game and music runtime directories retain their own copies.

Linux installations whose existing inventory contains root `createdump` require one manual installation of the corrected release: the old launcher rejects its own inventory before downloading an update. Close Memoria and extract the corrected Linux archive into a new directory, preserving existing saves, mods and settings when moving to it. Subsequent updates from the corrected installation can use the launcher. Changing file permissions does not fix this inventory error.

`./tools/packaging/tests/MacSigning.Tests.ps1` requires macOS and exercises a real SDK apphost: signed CLR startup, inventory/archive roundtrip, launcher and nested-code tampering, resource/Info.plist tampering, missing or damaged signatures, outer re-signing and signed-version immutability. CI runs it on both Mac architectures before packaging. Other hosts report an explicit skip. The [distribution contract](cross-platform.md#distribution-layouts-and-prerequisites) describes the schema 3 canonical launcher hash and final-version receipts.

The optional `-Test` switch adds Remastered, launcher, selected App, UI, field pose/render interpolation, enemy AI reachability and compatibility cache checks, and the entire Runtime.Tests project. The App selection includes portable actor sampling regressions and the optional installed-resource opening presentation check at 30 and 60 FPS. Runtime.Tests includes battle-effect tests, so this switch is a broad test run rather than the default check for a focused change. Run focused tests separately when only part of that selection is relevant or authorized. It does not run every optional integration or gameplay acceptance check.

Use `./Build.ps1 -TestPortable` to build and validate a distribution and run the selected portable tests from the same graph. It builds the release payload, distribution checkers and portable test executables. The Steam achievement backend cases run in Platform.Tests. Use the complete Native solution when you need compile coverage for additional tools and tests.

GitHub Actions runs one four-target matrix on pull requests, `main`, version tags and validation runs. CI uses Bridge for v0.10.3 and Modern for nightly and later releases. To validate a format without publishing, dispatch the workflow with an explicit Bridge or Modern choice, or push to `codex/distribution-validation/bridge` or `codex/distribution-validation/modern`. Run the bridge validation first. Modern validation can use that successful bridge workflow's archives or the published v0.10.3 bridge. An explicit `bridge_run_id` selects a particular validation run. CI checks the bridge archive digest and its distinct source identity before running the native upgrade.

The publication job waits for the complete platform set and receives write permissions only for a publishable ref. It reuses tested packages by source, format, RID and recipe identity. Expired or deleted tested payloads require restoration. The tag and channel metadata are external to these immutable packages, and installed build identity uses the commit SHA. CI runs the selected portable tests via `-TestPortable`. [CI lifecycle and caches](desktop-ci.md)

Each release publishes its four archives, the shared `install.sh` bootstrap, and `release-artifacts.json` with archive sizes, SHA-256 digests and updater entry points. GitHub Latest stays at the verified v0.10.3 bridge so pre-bridge clients can update once through their original archive layouts. The bridge's `updates-v2.json` points current launchers and the Unix bootstrap to the verified stable and nightly manifests. Rerun publication to recover an interrupted index promotion. The publisher preserves the other channel, rejects stale nightly sources and keeps the newest indexed stable tag. [Published channel index](https://github.com/Albeoris/Memoria.FF8/releases/latest/download/updates-v2.json)

### Keeping future releases installable

The `install.sh` attached to a versioned release follows the stable channel, including when downloaded from the permanent Latest URL. The `install.sh` attached to nightly follows the nightly channel. Both read the same index and run the tool embedded in the selected archive.

The permanent entry point is `releases/latest/download/updates-v2.json`. Its `release` and `nightly` channel entries identify a tag, a build ID, and the URL and SHA-256 of that tag's `release-artifacts.json`. The latter declares `schemaVersion`, `minBootstrapProtocol`, `tag`, `source` (the build ID), and `releasePage`. Each platform entry under `artifacts` supplies `rid`, `name`, `url`, `size`, `sha256`, and `updater`. Use a ZIP published on the same GitHub release and a relative, case-sensitive path to an executable inside it. Package names and updater paths for the current layouts are set in [Get-DistributionLayout.ps1](../../tools/packaging/Get-DistributionLayout.ps1).

The terminal installer invokes the extracted updater as `--install-update-v2 DESTINATION RID BUILD --launch [ARGUMENTS...]`. Without `--launch`, the updater installs and exits. With it, the updater also starts the installed application, forwarding the arguments. New releases can change the installed file layout, the location of their inventories, or the migration logic. Their updater must recognize the installations they support, preserve player data and return a nonzero exit status if installation fails.

A running Memoria launcher invokes the extracted updater as `--apply-update-v2 DESTINATION RID BUILD WORKSPACE_ID PARENT_PID PARENT_START_TICKS`. The executable runs under the workspace's `payload/`. After validating the candidate, it creates `ready` in the workspace and waits for `accepted`. The launcher can cancel before acceptance. On acceptance it closes, and the updater takes the installation lock before making changes. The new release owns recovery, restart and cleanup. An incompatible future bootstrap contract must declare its new minimum protocol so existing v2 clients can direct players to the release page before attempting installation.

## Focused tests

After a Windows distribution build with `-BuildDirect3D12FromSource`, run `./tools/Test-GameplayRegressions.ps1` to build the App, Assets and Runtime test projects against that distribution's existing Direct3D 12 graph and run only tests tagged `Category=GameplayRegression`. These cases must run without installed game files, optional fixtures or an audio/graphics device. The test processes use SDL's dummy video and audio drivers; the script restores the caller's SDL settings afterward. Each project must select at least one test; an empty selection or any skipped test fails through `--minimum-expected-tests 1 --fail-skips on`. CI runs this gate once on Windows for each newly built payload. The gate uses the existing pinned SDK, NuGet feed and prepared native runtime; it does not run battle-effect tests. Pass `-ArtifactsDirectory` when the distribution used another artifact root, or `-SkipBuild` after building these test projects with the same graph settings. Set `MEMORIA_NUGET_CONFIG` to the prepared offline feed configuration to repeat CI's restore source locally.

Most test projects use xUnit with Microsoft Testing Platform, selected in `global.json`. Use their native executable entry points for concise output, as `Build.ps1` does: shared configuration hides individual skipped-test blocks while keeping skip totals and failure details. Missing optional fixture settings are reported once at startup; a multi-project build reports their union once. `dotnet test` remains supported, but the .NET 10 orchestrator renders skipped results independently of the native configuration. `Memoria.FF8.Events.Tests` has its own console scenario runner. Select the project closest to the changed contract:

```powershell
dotnet run --project tests/Memoria.FF8.Ui.Tests -c Release
dotnet run --project tests/Memoria.FF8.Runtime.Tests -c Release -- --filter-class '*NativePcSaveCompressionTests'
dotnet run --project tests/Memoria.FF8.App.Tests -c Release -- --filter-class '*MediaToolsInstallationTests'
dotnet run --project tests/Memoria.FieldEditor.Tests -c Release
```

| Project | Main responsibility |
| --- | --- |
| `Memoria.Launcher.Tests` | Installation selection, settings and launch setup. |
| `Memoria.FF8.Ui.Tests` | Renderer-independent layout, focus and controls. |
| `Memoria.FF8.Runtime.Tests` | Simulation and persisted state contracts. |
| `Memoria.FF8.Events.Tests` | Event execution contracts. |
| `Memoria.FF8.Battle.Tests` | Battle state and execution. |
| `Memoria.FF8.Assets.Tests` | Asset readers and catalog construction. |
| `Memoria.FF8.Mods.Tests` | Mod parsing, routing and replacement behavior. |
| `Memoria.FF8.App.Tests` | Host integration, game UI, media and automated exploration. |
| `Memoria.FieldEditor.Tests` | Desktop editor, draft and package authoring, and test profiles. |
| `Memoria.FF8.Remastered.Tests` | Optional synthetic and installed Remastered resource checks. |

`BattleResultsRenderTests` renders the result pages at 640×448 and 1280×896 using installed text and artwork. Set `MEMORIA_FF8_RESULT_UI_OUTPUT` to a local directory to retain the page PNGs for inspection. These component previews do not modify a save.

`MenuTextScaleAuditTests` checks every registered menu at the supported font and text-scale extremes. With `MEMORIA_FF8_GAME_DIR` configured, it also renders the same screens with installed artwork at default and enlarged sizes, at the beginning and during text overflow. Set `MEMORIA_FF8_MENU_UI_OUTPUT` to retain the PNGs for inspection. These synthetic menu previews do not advance gameplay or modify a save.

Some tests require a locally supplied game or a specific fixture. A skipped optional test does not establish support for its scenario. The separate [acceptance tool](../../tests/Memoria.FF8.Acceptance/Memoria.FF8.Acceptance.csproj) also requires external tooling and inputs; it is not a portable game test included in `Build.ps1 -Test`.

The Events console runner executes every registered scenario by default and reports all failures before returning a nonzero exit code. Use `--list` to list scenarios or `--scenario <name>` to run one. The installed-resource integration scenarios use the application's `GameWorld` adapters; its target framework follows the selected graphics backend, as App.Tests does. Set `MEMORIA_FF8_GAME_DIR` for installed assets. Missing optional fixture catalog entries are reported separately from passes and failures; synthetic checks preceding an unavailable continuation still execute.

For field animation changes, run the portable `FieldActorCaptureTests` in App.Tests and `FieldPoseInterpolationTests` / `FieldRenderInterpolationTests` in Assets.Tests. With `MEMORIA_FF8_GAME_DIR` configured, also run App.Tests with `--filter-class '*OpeningPresentationTests'`. Both opening cases must pass without skips: they start from a cold process and render through the playable corridor, including the beginning, midpoint and end of each presentation interval at 60 FPS. Hosted CI has no original game data, so its portable regression gate cannot replace this installed-resource check.

For a Memoria-to-original save integration check, set `MEMORIA_FF8_MEMORIA_SAVE_FIXTURE` to a standalone Memoria save and `MEMORIA_FF8_GAME_DIR` to the installed resources, then run App.Tests with `--filter-class '*OriginalSaveBankIntegrationTests'`. The test exports a separate copy, reimports it, checks native progress and continues for one callback while preserving the source. Optionally set `MEMORIA_FF8_EXPORT_PROOF_DIRECTORY` to an empty output directory to retain `exported.ff8`; existing proof files are not overwritten.

Choose filters for the contract being changed; the examples are not a mandatory checklist. Battle-effect tests must be limited to affected effects unless the user explicitly requests other tests. A complete effect-suite run requires changes affecting all effects or an explicit request for that complete suite. Aggregate commands and shared infrastructure changes do not override that scope. Documentation-only changes need document, link and diff checks rather than engine builds or gameplay runs.

`NativePlayerMovementSpeedTests` checks the actual collision adapter for every supported field movement percentage, including walking, running and unscaled movie callbacks. The optional `InstalledPlayerMovementSpeedTests` uses the external catalog entry `App.Tests.InstalledPlayerMovementSpeedTests.1` for a field continuation with nearby actor collision geometry; it checks ordinary callbacks and compact snapshot reloads at 50/100/150/300%. Set `MEMORIA_FF8_MOVEMENT_SAVE_OUTPUT` to a new file to retain its 150% running checkpoint. Supplied saves remain unchanged.

`InstalledFieldTransitionInputTests` uses the optional external catalog entry `App.Tests.InstalledFieldTransitionInputTests.1` for a standalone field770 console checkpoint. It selects the timer, exits through the side door and verifies held input during the black field769 entry, camera projection for the model-less script actor, and snapshot/render continuation. Set `MEMORIA_FF8_FIELD_ENTRY_SAVE_OUTPUT` to a new file to retain the resulting checkpoint.

`InstalledHotelMagazineTests` uses the optional external catalog entry `App.Tests.InstalledHotelMagazineTests.1` for a standalone field615/frame50 checkpoint before renting a room. It follows the original room and magazine scripts, renders fractional fades including saturated dialogue callbacks, and checks the collection flag and snapshot reload/next-callback equality. Set `MEMORIA_FF8_HOTEL_SAVE_OUTPUT` to a new file to retain the completed field616 checkpoint. The supplied save remains unchanged.

The App `WindowModeControllerTests` are visible desktop checks, enabled with `MEMORIA_FF8_WINDOW_MODE_TEST=1`. They create their own initialized graphics host and check monitor coverage, backbuffer dimensions and restoration of normal and maximized windows. They require no original game resources. On Linux, the same opt-in enables `NativeDesktopGameWindowTests` in a graphical Vulkan session. They verify first presentation with SDL3 video uninitialized for both a normal game window and a transfer child after it has been hidden and revealed. Wayland defers presentation until the reveal. The Linux and macOS distribution checks verify that the desktop window adapter imports its window operations from MonoGame's native runtime. `WindowModeHotkeyTests` and `BorderlessWindowSettingsTests` cover the shortcut and persisted configuration without showing a window.

## Optional local inputs

`FieldLightingTargetTests` runs real graphics-device checks for scene color and depth preservation across shadow-map switches and repeated presentation frames. Run the class with each selected graphics backend; requested MSAA counts may be reduced by its device capabilities. On Unix it requires a graphical desktop and `MEMORIA_FF8_GRAPHICS_HOST_TEST=1`. Its optional installed-field cases load `MEMORIA_FF8_LIGHTING_TARGET_STATE` as a standalone field save and `MEMORIA_FF8_LIGHTING_TARGET_SCENE` as the corresponding lighting JSON document, with `MEMORIA_FF8_GAME_DIR` selecting original resources. They compare unlit/Primary/unshadowed renders, require active silhouette shadows, verify black margins and preserve the source save, lighting document and event state. `MEMORIA_FF8_LIGHTING_TEST_OUTPUT` optionally retains comparison images.

An explicitly selected native execution-stack profile can be stored in `Memoria.FF8/native-execution-stack.json` under the user's local application-data directory, or selected with `MEMORIA_FF8_EXECUTION_STACK_PROFILE`. Its JSON follows [NativeBattleExecutionStack](../../src/Memoria.FF8.Runtime/NativeBattleExecutionStack.cs), including the observed common-frame ESP, return site, executable/capture identities and process/thread lineage. Select these values from an authenticated observation; the executable image does not supply a process stack address. Fresh processes apply the selected profile before New Game and retain it in subsequent saves. An absent selection remains unknown; an invalid or explicitly missing selection fails. Loading a full standalone snapshot preserves that snapshot's owners and does not implicitly migrate it. An external profile may additionally contain an explicitly verified HeroCrtStack contract for its recognized CRT environment, with the same capture owner and thread. The selection validates and transfers that contract independently; an ordinary execution-stack profile does not infer CRT behavior.

Semantic gameplay loads and original-save imports create a fresh process using the configured selection. Reconstructing allocations within an existing process, including battle returns across resource editions, preserves that process's execution stack and verified CRT contract without reading configuration again. Full standalone snapshots retain their saved owners; changing configuration does not repair an older snapshot with missing owners.

| Variable | Purpose |
| --- | --- |
| `MEMORIA_FF8_GAME_DIR` | Supported original game installation for resource-dependent tests. |
| `MEMORIA_FF8_AUTOMATIC_GUARDIAN_SAVE` | Optional standalone world save with Odin unlocked for `HostedBattleAudioTests`. The test admits formation 717 through the world encounter host, selects an original entry roll, and verifies committed audio, victory, return and reload. The supplied save remains unchanged. |
| `MEMORIA_FF8_AUTOMATIC_GUARDIAN_OUTPUT` | Optional new path retaining that test's standalone world state after battle return; otherwise its output is temporary. |
| `MEMORIA_FF8_OPENING_OUTPUT` | Optional directory for standalone 30/60 FPS opening test snapshots at the playable corridor; otherwise they are temporary test artifacts. |
| `MEMORIA_FF8_TEST_FIXTURE_CATALOG` | External JSON object mapping test resource identifiers to local fixture paths. The optional `field-train-page` image enables installed field palette-slot rendering and authoring continuation checks. The optional `field-fountain-page` points to the selected `glstaup4_6.dds` artwork and enables original fountain loop CPU/GPU checks with that package mounted through MEMORIA_FF8_BATTLE_TEST_MODS_DIRECTORY. |
| `MEMORIA_FF8_TEST_FIXTURES` | Base directory for relative catalog paths; otherwise they resolve against the catalog directory. |
| `MEMORIA_FF8_AUTOPLAY_ACCEPTANCE=1` | Opt into the full automated New Game-to-ending acceptance attempt in the App tests. It stops at unsupported contracts or traversal failures. |
| `MEMORIA_FF8_REMASTERED_DIR` | Optional Remastered installation for its separate read-only resource checks. |
| `MEMORIA_FF8_FIELD_TEXTURE_PACKAGES` | Path to an external JSON array of unpacked field texture package directories, ordered base then addon. Relative paths resolve against the catalog directory. Enables installed field-page coverage and CPU/GPU acceptance tests; packages must share a `Mods/Demaster` parent for App.Tests. |
| `MEMORIA_FF8_FIELD_TEXTURE_OPTIONAL_IMAGES` | Path to an external JSON array of directories containing optional extracted PNGs for independent field-image decode checks. Relative paths resolve against the catalog directory. |
| `MEMORIA_FF8_FIELD_STATE` | Concrete standalone field save for read-only installed CPU/GPU presentation acceptance. The presentation test renders without advancing gameplay and checks state and source-save hashes. With `field-fountain-page`, the fountain continuation also requires a field757 (`glstaup4`) save with its original fountain loop active, compatible with the selected game resource edition/profile; it checks the first restored presentation without advancing gameplay and preserves the supplied file. Without a save, the separate fountain entry check initializes that original field from the selected resources. An unrelated field save does not enable fountain continuation. |
| `MEMORIA_FF8_FIELD_PATCH_FIELD` | Optional original field ID restricting the addon comparison to that field. Otherwise the test searches native fields addressed by changed addon files for a visible CPU/GPU difference. |
| `MEMORIA_FF8_BATTLE_MODEL_TEXTURE_PACKAGES` | Path to an external JSON array of unpacked battle model texture package directories. Relative paths resolve against the catalog directory. Enables installed coverage of every PNG/DDS against actual original character, weapon or monster texture contexts; App acceptance requires a shared `Mods/Demaster` parent. |
| `MEMORIA_FF8_BATTLE_MODEL_STATE` | Concrete standalone battle save for installed model texture acceptance. The test compares enabled and disabled CPU/GPU renders, checks resident material bindings, restores a snapshot and compares a bounded continuation. The supplied save remains unchanged; a separately named validated save is written to the evidence directory. |
| `MEMORIA_FF8_BATTLE_EYE_MODEL_CATALOG` | Path to an external JSON array of canonical original body DAT filenames, such as `d0c000.dat`. With the original game directory, enables source-backed checks of open/closed texture-copy plans and closed-plane replacement guards for every selected model. |
| `MEMORIA_FF8_FIELD_MODEL_TEXTURE_PACKAGES` | Path to an external JSON array of unpacked model texture package directories, in ascending priority. Enables source-backed field and battle material coverage; App acceptance requires a shared `Mods/Demaster` parent. |
| `MEMORIA_FF8_FIELD_MODEL_STATE` | Concrete standalone field save for installed model CPU/GPU, package toggle and restore checks with the corresponding resource edition. The original is preserved; bounded continuation writes a separate validated save to the evidence directory. |
| `MEMORIA_FF8_MOD_EVIDENCE_DIRECTORY` | Optional directory retaining installed mod coverage reports, render hashes and CPU/GPU field or battle PNGs. |
| `MEMORIA_FF8_CONTENT_TEXTURE_FIXTURES` | External JSON array of native indexed upload fixtures for isolated content texture matching, package toggle and file revision acceptance. Paths resolve relative to the catalog. |
| `MEMORIA_FF8_CONTENT_TEXTURE_ASSET_FIXTURES` | External JSON image catalog with expected dimensions and mip counts for complete supplied texture decoding and inactive content filename diagnostics. |
| `MEMORIA_FF8_GF_ATLAS_FIXTURES` | External JSON catalog for original RAW GF producers and complete atlas replacements. Verifies primary source addressing, original resource identity, package toggle and revision reload without claiming a complete cinematic playthrough. |
| `MEMORIA_FF8_BATTLE_TEST_MODS_DIRECTORY` | Additional isolated mod search root for installed battle presentation checks. Includes the normal format subdirectories; settings remain in the test's temporary directory. |
| `MEMORIA_FF8_BATTLE_TEST_PACKAGE_ID` | Optional package identity that must be active in the installed battle test fixture, preventing an unmounted package from silently validating stock resources. |
| `MEMORIA_FF8_BATTLE_TEST_PACKAGE_SOURCE` | Optional independent unpacked source directory for the expected package. With its expected package ID, the fixture verifies a selected image's content hash against the corresponding source file. |
| `MEMORIA_FF8_SIREN_TEXTURE_SOURCE_DIRECTORY` | Optional external directory containing the three expected `mag094` PNG components. Requires their actual selected replacement bytes and composed pixels during the Siren summon; stock fallback cannot satisfy the check. |
| `MEMORIA_FF8_SIREN_MODEL_SOURCE` | Optional expected native `mag094_b.2e0` file. Verifies that the selected battle archive supplies those model bytes before executing the complete Siren summon. |
| `MEMORIA_FF8_PRELOAD_MODS_DIRECTORY` | External isolated mod directory with the selected Remastered Quezacotl and Tonberry atlas replacements. Pair with `MEMORIA_FF8_GAME_DIR` to verify entry selection, worker reuse of live replacement images, and stale preparation after a catalog update. |
| `MEMORIA_FF8_MODEL_GROUP_FIXTURES` | External JSON catalog of complete model image groups. Checks active DDS/PNG precedence, anchored partial rectangles and ordered paired-atlas image copies against original model contexts. |
| `MEMORIA_FF8_WHOLE_ATLAS_FIXTURES` | External JSON catalog for declared complete native atlases. Checks original model UV correspondence, actual material pixels, CPU/GPU previews, package toggles and metadata-only refresh. |

Installed eye animation checks use the original body resources and native open/closed copy plans selected by `MEMORIA_FF8_BATTLE_EYE_MODEL_CATALOG`. Run the focused `NativeBattleEyePlaneReplacementTests` in Assets.Tests for closed-plane pixel selection and raw-word/CLUT guards. With the model package catalog and standalone battle state configured, the App model acceptance cases additionally check material bindings, CPU/GPU changes, snapshot restore and bounded continuation. These checks preserve the native eye-status producer and do not establish a replacement blink timer.

Fixture catalogs and original game data stay local. Use neutral fixture identifiers in shared tests, and do not check in proprietary assets or personal saved games. See [Environment variables](../reference/environment-variables.md) for runtime and specialized integration configuration, and [Remastered resources](remastered-resources.md) for that optional test project.

### Snapshot schema migrations

`GameState.SnapshotSchemaVersion` versions the saved payload independently of the compact container and VM versions. Unversioned payloads are schema 0. `SnapshotMigrations` applies sequential forward JSON transformations before deserializing the single current object model, for both plain and compressed saves. New incompatible payload changes require a new schema version and a migration from the preceding version; do not add historical state classes or reverse migrations. Preserve supplied values and explicit nulls; missing initialization data may use established defaults, while missing executed state needs a proved conversion or an explicit migration error.

Schema 0 → 1 converts copied model-part rows into sparse logical translations in both current and departing field checkpoints. Inactive rows need no translations; active and completed rows retain their saved counters, vectors, duration and mode. Empty retained draw samples gain an empty logical sample. Nonempty legacy draw samples lack the pre-callback logical state required by the current renderer and need a separately established conversion; they are refused rather than reset.

Schema 1 → 2 initializes absent process components through `GameSession.CreateColdProcess` and the existing `FromColdProcess` factories, including saves made during a battle. It completes root memory, battle-entry memory, current battle mirrors and the current/departing field eye-process memory independently. Existing values, explicit nulls and executing process counters are preserved. Embedded field checkpoints receive the array encoding their serializer expects. Retained model rows receive only their newly modeled flags/bounds, and an independent Gilgamesh actor owner is initialized without resetting its active entry. Matching renderer profiles receive their startup control. Missing world map modes derive from the saved allocation.

Historical staging offsets keep their absolute byte addresses when rebased to the expanded initial memory image. Newly missing loader-zero storage and world-process globals are deliberately initialized as a new process; recorded nonzero bytes continue to override those zeros. An existing loader-zero map, including an empty one, is preserved. This initializes previously unmodeled storage and does not reconstruct unobserved historical writes. Missing counters inside an already executing effect, explicitly unknown world samples and missing resource execution evidence still require a proved conversion.

Run `SnapshotMigrationTests`, `SnapshotInitialStateMigrationTests`, `SnapshotFileStagingMigrationTests`, `SnapshotBattleMetadataMigrationTests`, `SnapshotWorldMigrationTests`, `SnapshotDefaultsTests` and `SnapshotStorageTests` in Runtime.Tests for this boundary. These are state migration checks and do not execute battle effects. The optional App `SnapshotMigrationLoadTests` additionally loads an installed-resource field snapshot, writes the current schema, restores it in a fresh world, compares rendering and advances one ordinary callback. Configure `MEMORIA_FF8_SAVE_MIGRATION_SOURCE` and `MEMORIA_FF8_GAME_DIR`; `MEMORIA_FF8_SAVE_MIGRATION_OUTPUT` optionally retains a separately named migrated standalone and must not already exist. The source remains unchanged.

## Report a reproducible failure

Keep the command, error text, affected mode and a suitable standalone snapshot when available. Automated exploration writes a reproduction manifest; see [Automatic exploration](../players/automatic-exploration.md). The [control API](../reference/control-api.md) can inspect a running session and advance it in bounded steps. Preview modes are useful for layout checks but do not prove GPU rendering or complete gameplay support.

### Automatic update compatibility

Every `Build.ps1` run validates the completed ZIP with the frozen first automatic updater in `tools/Memoria.FF8.Updater.Compatibility`, independently of the current updater. Extraction, installation from a minimal older inventory, rollback and preservation of user files must pass before the build succeeds. CI publishes only after this gate. Keep this baseline immutable; add additional contracts when necessary rather than replacing older supported contracts.

### Retiring distribution files

The manifest generator accepts optional `-RemoveFiles` and `-TransientFiles` arrays of package-relative file paths. `RemoveFiles` declares obsolete files omitted from the incoming inventory. On Windows and Linux the updater removes a declared file only when the previous inventory owns it and the live bytes still match. The removal is part of the update transaction and rolls back with it.

`TransientFiles` identifies hashed inventory entries carried for an older updater. The complete payload is still verified when staged. Current Windows and Linux updaters leave it out of the installed files. After an older updater installs the payload, the new launcher removes matching transient files on startup after recovery. A changed file is preserved. macOS updates replace the whole signed bundle, so transient entries are unavailable within it.

The default distribution still ships the genuine legacy worker for the released updaters that require its entry. Windows and Linux declare its payload transient. macOS keeps it inside the signed bundle. To stop shipping it altogether, first route older clients through a release that accepts an archive without it, or have those clients extract a fresh package. Keep the first-updater gate active for any archive offered directly to those clients.

Schema 1 update payloads must remain under `Data/`, with `Memoria.Launcher.exe` at the root. Only the existing empty `Mods/Tonberry/`, `Mods/Demaster/` and `Mods/Junction/` scaffolding belongs outside that payload. Put future bundled resources under `Data/` and retain the schema contract so already installed launchers can update directly.

An older launcher that rejected an archive before installation can retry against the next compatible release; manually creating the missing directory does not change its archive policy. This fix takes effect for those installations when a compatible ZIP is published.
