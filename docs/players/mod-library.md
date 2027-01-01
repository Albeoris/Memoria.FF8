# Downloading mods

The launcher also provides **Mods > Installed / Catalog** with search, category counts, component toggles, details, downloads and transfer controls. Select a mod in the left list to read its scrollable description on the right; drag the divider to resize the columns. **Download missing components** queues compatible missing official components. Unavailable downloads show their reason; engine-delivered components are excluded from this action. You can keep the launcher open during play and manage packages for the running game. Each manager displays its own transfers and reads the shared installed packages. Advanced configuration and load order use the in-game manager.

Open **Mods** from the game menu. **Installed** shows a switch for each local mod. Expand **Incompatible mods** to inspect an unavailable package. **Catalog** lists available releases, **Downloads** tracks transfers, and **Workshop** opens projects for lighting, 3D field scenes, Guardian Force abilities and translations. The yellow **Diagnostics** tab lists packages with current messages. The number at the right of each row is its message count. To use the blue background from the Installed screen throughout the custom interface, choose **Slate Blue** in its **Preset** setting.

Set **Mods > Install mods in** in the launcher to choose the destination for new installations and verified updates. The in-game manager reads the same setting. A destination change leaves installed mods available where they are. An accepted update can move the managed package to the chosen destination and carries its existing settings with it. If the destination is busy or a file already occupies it, the manager keeps the source and reports what blocked the move.

The Junction catalog is available for browsing independently of installed mods. Opening Catalog refreshes an old or missing saved catalog in the background. Refresh failures preserve the last good list. Installed mods work without a connection or catalog cache. Junction packages are available on Classic and Remastered in every resource language. Memoria checks the resources supplied by each package against the selected game. Executable patches still require a matching reviewed profile.

Select a catalog row to read the description and see its artwork when available. Choose **Install** to download, check and apply that specific release. A version warning pauses installation for your decision. The card shows progress while you continue browsing. In **Actions**, you can download and check a release for later, compare two catalog descriptions, or compare the checked package with the original game. Open **Installed** to enable or disable a package. **Update** and **Reinstall** are available for eligible managed packages.

New installations follow **Installed → Filters & settings → Automatically enable new mods**. Updates preserve explicit enablement, priority and valid existing option overrides. Resource validation can restore the previous managed installation if an update fails. The manager reports preparation failures. If the running scene has already loaded data that must be reopened, finish the current battle or interaction and close the menu where a quick save is available. The game can then restore the scene with the new resources in the same process.

## Transfers and recovery

- Downloads continue when you close Mods. Pause keeps the partial file; Resume continues only when the server can prove that it is the same file. Servers without safe resume support restart that file from the beginning.
- After exiting or a crash, recovered jobs wait for **Resume**. A complete saved download is validated locally before reuse. No network job resumes silently.
- Downloads shows transfer, checking, inspection, ready-to-install and pending application states separately. Unknown sizes show received bytes without an invented percentage. Details retains the useful failure explanation.
- Cancel removes an uncommitted download and its owned cache files. A checked package can be removed before Install. An accepted transaction remains protected until application or recovery completes.
- Installed jobs offer **Remove cached download** to reclaim compressed download space. This leaves the installed mod and its settings intact.
- Provider quota or sign-in requirements offer **Open download page**. This opens a recognized web address only after your action. Browser credentials are not imported. You can also place a manually downloaded `.iroj` under the selected `Mods/Junction` directory; it will be discovered as a local mod.

Games sharing the mod directory pick up published changes independently. A reader already using the previous version can finish with its original data.

## Local files and supported packages

An exact local Junction manifest GUID associates a manual mod with a catalog entry. It does not transfer ownership: the downloader cannot overwrite or update that manual installation automatically. Names alone do not establish identity. Managed versions are compared using Junction decimal release semantics; metadata revisions do not imply a content update.

Supported downloads are a full standalone IROJ, or a ZIP/7z containing one IROJ or one unpacked Junction package. The inner IROJ and conditional folders remain intact. The package GUID must match the catalog GUID. If only the versions differ, the launcher shows both versions in a warning. **Preview changes** remains available and **Install anyway** installs the version declared in the package. Existing package validation and reviewed executable-behavior rules still apply.

The launcher refreshes the catalog at startup and before **Retry**. Retry checks the download against the refreshed release. If the download source is unchanged, it can reuse the verified archive.

A Junction package can require a minimum version of another mod, exclude other active mods by GUID or constrain their options. These rules are checked when applying the active configuration. If a rule blocks an installed mod, the mod stays installed and **Installed** explains the conflict. After you resolve the conflict, the mod can activate using its existing enablement setting.

Some Junction archives need a verified compatibility adapter. **Download and check** shows this requirement in the download details. The mod stays inactive until a matching adapter and its other requirements are available. Some adapters match one exact archive. Others cover several releases with the same reviewed patches. A changed native library or data file can make a particular feature unavailable. Memoria never runs the DLLs inside the package.

Packages needing multiple component choices, catalog-level installation requirements, delta patching, unsupported extraction directives or a change between archive and directory installation shapes are blocked with an explanation. The manager does not automatically adopt manual mods. Unsupported or ambiguous packages remain available for investigation without touching installed files.

## Removing downloaded mods

Both the launcher and the in-game manager provide separate actions for downloaded archives and installed mods. **Delete downloaded archive** / **Delete download** reclaims cached download space while keeping the installed mod. **Uninstall** removes a manager-owned package. The running game refreshes its resource selection. A battle can finish with the rules it acquired at entry.

Managed uninstall verifies file ownership and preserves migrated originals and locally modified payloads. A failed verification explains why removal could not proceed. Native component preferences stay in the central settings file.

For manually installed packages, choose **Delete local mod** in the in-game package actions or **Mods > Installed > Delete** in the launcher. The confirmation names the package and starts on **Cancel**. Move to **Delete** and confirm to remove it. For a local IROJ, this removes the selected archive and preserves its sidecar settings and surrounding files. Bundled components and managed installations are protected from this action.

## Previewing changes

The game offers **Preview changes** for an installed package or checked download when it contains a change the game can display. For an unchecked catalog release, **Actions → Download and compare** checks the package first. For an individual Memoria component, open **Components**, select its row and press the Card button. The comparison uses the selected game's original resources on the left and the selected package on the right. It leaves installations, mod settings and saves alone.

When the preview opens, the tree selects the first change and expands its path. Selecting a folder keeps the current comparison visible. Use the disclosure arrow to open or close a folder. Folder counts show how many package files they contain. Expand a supported atlas to compare individual images and see the number of images in that atlas. Select **Expand comparison** to give both sides more space. World map comparisons apply the package's world resources together and move both views to the same position. Selecting a supported model texture shows the model with its original materials on the left and the package's replacements on the right. Use the shared orientation and pose controls to compare the same view on both sides. The **Use item** button previews the package's image action inside the comparison.

In the launcher's **World map → Explore** comparison, use **W/S** to move forward or backward, **A/D** to rotate left or right, **Shift+A/D** to strafe, and **Q/E** to rise or descend.

Reviewed Junction patches describe their gameplay effects in text. Other supported gameplay changes report the original and applied rules, table entries or models. Field scene comparisons include supported actor placements and the background states named in the package. For files with changed text or movie camera records, use **Previous line** and **Next line** to read the paired entries.

In the launcher or the game, choose **Play** to start both media sides. Each video follows its own frame timing on the shared timeline. **Sound · Before / After** changes which side you hear at the current position. Click the timeline to seek or focus it and use Left, Right, Page Up and Page Down. The timeline reaches the end of the longer source. A shorter video holds its last frame. DirectMusic previews play the full authored segment, with **Replay** available from the beginning.

For a localization package, choose **Play from the beginning** and expand the comparison. Both sessions start with the opening. They receive the same movement and interaction input, including native tutorial controls and ordinary battle commands. Use **Interact** to confirm, **Scene Cancel** or the Card shortcut to cancel within the scene, and Back to return to the change list. Individual changed lines remain available through the tree.

## Controls and storage

Use Up and Down to select a row. Confirm opens its card. The card has explicit actions for installing or changing the package. Page Up and Page Down page through the list. Shoulder buttons switch sections. Tab, Shift+Tab and the pane-focus bindings move between controls. Back returns to the list in a narrow window. The Card binding (default S on the keyboard or X on an Xbox controller) opens actions for the current package.

Select Search or press Ctrl+F on Installed or Catalog to type directly. Use the arrow keys, Home and End to move the caret. Backspace and Delete remove characters, and Enter or Escape leaves the field. With a controller, Search opens a character grid with English, Symbols and Cyrillic pages. Choose **Done** to return to the catalog.

Open **Full details** to read the full description, requirements, release notes or download errors. Scroll with Up and Down, the page bindings or the mouse wheel. Back returns to the selected package. If the preview image is unavailable, the package details are still available.

Download caches use the application's per-user cache directory, scoped to the selected target. Transaction state and verified backups use a `.memoria-mod-library-*` directory beside the chosen mod root, outside package discovery. Do not delete unresolved journals or their referenced backups. Cancel individual uncommitted jobs or remove an installed job's downloaded cache to reclaim compressed downloads. Recovery backups and abandoned preparation data are retained for review; automatic pruning is not implemented. Preview storage has its own small bounded cache.

See [file replacements](../modding/file-replacements.md) for manual placement and option sidecars, and [texture mods](../modding/texture-mods.md) for package order and local enablement.
