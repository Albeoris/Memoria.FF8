using System.Globalization;
using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private const string Scene3DPackageScreen = "field-scene-3d";
    private const string Scene3DEditorScreen = "field-scene-3d-edit";
    private const string Scene3DExitScreen = "field-scene-3d-close";
    private FieldScene3DPackageStore? scene3DStore;
    private DebugToolMenuReturn? scene3DMenuReturn;
    private FieldSceneDraft? scene3DSaved;
    private PreparedFieldScene? scene3DDraft;
    private readonly Dictionary<string, byte[]> scene3DImports = new(StringComparer.Ordinal);
    private readonly Stack<PreparedFieldScene> scene3DUndo = new();
    private readonly Stack<PreparedFieldScene> scene3DRedo = new();
    private string? scene3DSelectedView;
    private int scene3DInstanceIndex;
    private bool scene3DDialogOpen;
    private bool scene3DCompare;
    private bool scene3DPreviewFullScreen;
    private TimeSpan scene3DFrozenTime;
    private float? scene3DPreviewSeconds;
    private string scene3DNotice = "";
    private string? scene3DExportedReferencePath;
    private bool CanEditScene3D => CanInteractWithCurrentField && lightingEditor is null && fieldGpu is not null;
    private bool Scene3DDirty => scene3DDraft is not null && !ReferenceEquals(scene3DDraft, scene3DSaved?.Prepared);
    private string Scene3DLightingSource => lightingAuthoringEnabled && lightingStore is not null
        ? FormatAuthored("scene3d.text.lighting-preview", "{0} (authoring preview)", lightingStore.Package.Name)
        : resourceHost?.Mods.Lighting.PackageId ?? "Native";

    private void ConnectScene3DAuthoring()
    {
        gameMenus!.Scene3DAction = RunScene3DAction;
        gameMenus.WorkshopSceneAvailable = () => CanEditScene3D;
        gameMenus.Scene3DWorkshopContext = () => FormatAuthored("workshop.scene.canvas.context", "{0} · camera {1} · {2}{3}",
            world?.Field?.Name ?? "",
            world?.Events.Scene.CameraIndex ?? 0,
            scene3DStore?.Package.Name ?? "",
            Scene3DDirty ? LocalizeAuthored("workshop.scene.canvas.unsaved", " · Unsaved") : "");
        gameMenus.Register(new MenuScreenDefinition
        {
            Id = Scene3DPackageScreen,
            Title = LocalizeAuthored("scene3d.text.title", "3D field scenes"),
            Help = LocalizeAuthored("scene3d.text.package-help", "Export the current field to Blender or select a writable mod to import a scene."),
            Entries = _ => Scene3DPackageEntries(),
            Details = _ => [scene3DNotice],
            GalleryEligible = false
        });
        gameMenus.Register(new MenuScreenDefinition
        {
            Id = Scene3DExitScreen,
            Title = "Close scene editor",
            TitleText = _ => LocalizeAuthored("scene3d.text.close-scene-editor", "Close scene editor"),
            Help = "The current field has unsaved changes.",
            HelpText = _ => LocalizeAuthored("workshop.scene.exit.help", "The current field has unsaved changes."),
            Entries = _ =>
            [
                new("continue", LocalizeAuthored("workshop.scene.exit.continue", "Continue editing"), "", Action: new("menu-back")),
                Scene3DEntry("save-and-close", LocalizeAuthored("workshop.scene.exit.save", "Save and exit"), LocalizeAuthored("scene3d.text.publish-the-current-field-to-the-selected", "Publish the current field to the selected package.")),
                Scene3DEntry("discard-and-close", LocalizeAuthored("scene3d.text.discard-changes", "Discard changes"), LocalizeAuthored("scene3d.text.resume-gameplay", "Resume gameplay."))
            ],
            BuildContent = (c, panel) => panel.Children.Add(c.BuildWorkshopCommandPage(c.CurrentScreen.Title, c.CurrentScreen.Help, c.Entries, [scene3DNotice])),
            GalleryEligible = false
        });
        gameMenus.Register(new MenuScreenDefinition
        {
            Id = Scene3DEditorScreen,
            Title = LocalizeAuthored("scene3d.text.editor-title", "Edit 3D field scene"),
            Help = LocalizeAuthored("scene3d.text.editor-help", "Gameplay is paused. Changes preview in the field and are written only by Save."),
            Entries = _ => Scene3DEditorEntries(),
            Details = _ => [.. new[] { Scene3DTransformPrompt, scene3DNotice, world?.ReadScene3DStatus(FormatAuthored) ?? LocalizeAuthored("scene3d.text.native-presentation", "Native presentation"), FormatAuthored("scene3d.text.lighting-source", "Lighting: {0}", Scene3DLightingSource) }.Where(line => line.Length != 0)],
            GalleryEligible = false
        });
    }

    private string Scene3DInspectionLabel() => scene3DInspection switch
    {
        Scene3DInspectionMode.ImportedAuthorCamera => LocalizeAuthored("scene3d.text.preview-imported", "Imported author camera"),
        Scene3DInspectionMode.FreeInspection => LocalizeAuthored("scene3d.text.preview-free", "Free inspection"),
        _ => LocalizeAuthored("scene3d.text.preview-game", "Game camera")
    };

    private string Scene3DFrameFitLabel(FieldSceneFrameFit fit) => fit switch
    {
        FieldSceneFrameFit.Crop => LocalizeAuthored("scene3d.text.fit-crop", "Crop"),
        FieldSceneFrameFit.Expand => LocalizeAuthored("scene3d.text.fit-expand", "Expand"),
        _ => LocalizeAuthored("scene3d.text.fit-contain", "Contain")
    };

    private string Scene3DBackgroundLabel(FieldSceneBackgroundMode? mode) => mode switch
    {
        FieldSceneBackgroundMode.Overlay => LocalizeAuthored("scene3d.text.background-overlay", "Overlay"),
        FieldSceneBackgroundMode.SelectedModules => LocalizeAuthored("scene3d.text.background-modules", "Selected modules"),
        FieldSceneBackgroundMode.Replace => LocalizeAuthored("scene3d.text.background-replace", "Replace"),
        _ => LocalizeAuthored("scene3d.text.camera-native", "Native")
    };

    private static MenuEntry Scene3DEntry(string key, string label, string help, bool enabled = true) => new(key, label, help, Action: new("field-scene-3d", key), Enabled: enabled);

    private IReadOnlyList<MenuEntry> Scene3DPackageEntries()
    {
        ModPackage? selected = scene3DStore?.Package;
        string fieldHelp = CanEditScene3D && world?.Field is { } current
            ? FormatAuthored("workshop.scene.field", "Field: {0} · camera {1}", current.Name, world.Events.Scene.CameraIndex)
            : LocalizeAuthored("workshop.scene.field.unavailable", "Enter a stable FFVIII field with GPU rendering to open the editor or export a reference.");
        List<MenuEntry> entries =
        [
            Scene3DEntry("edit", FormatAuthored("scene3d.text.open-editor-shortcut", "Open scene editor ({0})", scene3DShortcut), fieldHelp, CanEditScene3D && CanOpenSelectedScene3DPackage()),
            Scene3DEntry("export", LocalizeAuthored("scene3d.text.export-native-reference-to-blender", "Export native reference to Blender"), fieldHelp, CanEditScene3D),
            Scene3DEntry("create", LocalizeAuthored("scene3d.text.create-3d-field-scene-mod", "Create 3D field scene mod"), LocalizeAuthored("scene3d.text.create-a-disabled-writable-scene-package", "Create a disabled writable scene package.")),
            Scene3DEntry("shortcut", LocalizeAuthored("scene3d.text.rebind-scene-editor-shortcut", "Rebind scene editor shortcut"), LocalizeAuthored("scene3d.text.release-the-keys-then-press-a-new", "Release the keys, then press a new shortcut."))
        ];
        if (scene3DExportedReferencePath is { } reference)
        {
            entries.Add(Scene3DEntry("export-folder", LocalizeAuthored("workshop.scene.export.folder", "Open reference folder"), reference));
        }
        foreach (ModPackage package in resourceHost!.Mods.InstalledPackages.Where(package => package.HasFieldScene3D).OrderByDescending(package => package.Id == selected?.Id))
        {
            bool protectedPackage = WorkshopPackageIsProtected(package, FieldSceneDocuments.ComponentPath);
            string label = package.Id == selected?.Id ? FormatAuthored("lighting.host.selected-package-entry", "Selected · {0}", package.Name) : package.Name;
            if (protectedPackage)
            {
                label = FormatAuthored("workshop.package.protected", "{0} · protected", label);
            }
            entries.Add(Scene3DEntry("package:" + package.Id, label, package.RootDirectory));
        }
        return entries;
    }

    private bool CanOpenSelectedScene3DPackage()
    {
        try
        {
            return scene3DStore is { RequiresCopy: false };
        }
        catch (Exception exception) when (IsModelBrowserError(exception))
        {
            scene3DNotice = exception.Message;
            return false;
        }
    }

    private static bool WorkshopPackageIsProtected(ModPackage package, string componentPath)
    {
        if (package.IsBundled || package.Official is not null)
        {
            return true;
        }
        try
        {
            return (File.GetAttributes(Path.Combine(package.RootDirectory, componentPath)) & FileAttributes.ReadOnly) != 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private FieldSceneView? Scene3DView => scene3DDraft?.Document.Views.FirstOrDefault(view => view.Id == scene3DSelectedView);
    private FieldSceneInstance? Scene3DInstance => Scene3DView?.Instances.ElementAtOrDefault(scene3DInstanceIndex);

    private IReadOnlyList<MenuEntry> Scene3DEditorEntries()
    {
        FieldSceneView? view = Scene3DView;
        FieldSceneInstance? instance = Scene3DInstance;
        FieldSceneAsset? asset = instance is null ? null : scene3DDraft!.Assets[instance.AssetId];
        bool authoredView = view?.Projection == FieldSceneProjection.Authored;
        bool canAdjustFrameFit = authoredView || instance?.Enabled == true && asset?.Cameras.Count > 0;
        string slot = world?.Events.Scene.CameraIndex.ToString(CultureInfo.InvariantCulture) ?? "–";
        List<MenuEntry> entries =
        [
            Scene3DEntry("import", LocalizeAuthored("scene3d.text.import-glb-from-blender", "Import GLB from Blender"), FormatAuthored("scene3d.text.review-import-camera", "Review and add a scene instance for native camera slot {0}.", slot), !scene3DDialogOpen),
            Scene3DEntry("reimport", LocalizeAuthored("scene3d.text.reimport-selected-asset", "Reimport selected asset"), LocalizeAuthored("scene3d.text.keep-placement-and-overrides-matched-by-stable", "Keep placement and overrides matched by stable ID."), instance is not null && !scene3DDialogOpen),
            Scene3DEntry("export", LocalizeAuthored("scene3d.text.export-native-reference-to-blender", "Export native reference to Blender"), LocalizeAuthored("scene3d.text.capture-this-frozen-field-view", "Capture this frozen field view."), !scene3DDialogOpen),
            Scene3DEntry("view", FormatAuthored("scene3d.text.view-value", "View: {0}", view?.Id ?? LocalizeAuthored("scene3d.text.none", "None")), LocalizeAuthored("scene3d.text.view-help", "Cycle the bindings in this field."), scene3DDraft?.Document.Views.Length > 1),
            Scene3DEntry("instance", FormatAuthored("scene3d.text.instance-value", "Instance: {0}", instance?.Id ?? LocalizeAuthored("scene3d.text.none", "None")), LocalizeAuthored("scene3d.text.instance-help", "Cycle scene instances in the selected view."), view?.Instances.Length > 1),
            Scene3DEntry("enabled", instance?.Enabled == true ? LocalizeAuthored("scene3d.text.instance-visible", "Instance visible") : LocalizeAuthored("scene3d.text.instance-hidden", "Instance hidden"), LocalizeAuthored("scene3d.text.toggle-the-selected-instance", "Toggle the selected instance."), instance is not null),
            Scene3DEntry("project", FormatAuthored("scene3d.text.projection-value", "Camera: {0}", view?.Projection == FieldSceneProjection.Authored ? LocalizeAuthored("scene3d.text.camera-authored", "Authored") : LocalizeAuthored("scene3d.text.camera-native", "Native")), LocalizeAuthored("scene3d.text.projection-help", "Choose the projection to save for gameplay. Select Authored to use the imported camera and its frame fit."), asset?.Cameras.Count > 0),
            Scene3DEntry("inspection", FormatAuthored("scene3d.text.preview-camera-value", "Preview camera: {0}", Scene3DInspectionLabel()), LocalizeAuthored("scene3d.text.preview-camera-help", "Switch preview cameras without editing the package.")),
            Scene3DEntry("orbit", LocalizeAuthored("scene3d.text.orbit-inspection-camera-15", "Orbit inspection camera · 15°"), LocalizeAuthored("scene3d.text.orbit-around-the-captured-field-pivot", "Orbit around the captured field pivot."), scene3DInspection == Scene3DInspectionMode.FreeInspection),
            Scene3DEntry("frame-fit", FormatAuthored("scene3d.text.frame-fit-value", "Frame fit: {0}", Scene3DFrameFitLabel(view?.FrameFit ?? FieldSceneFrameFit.Contain)), authoredView
                ? LocalizeAuthored("scene3d.text.frame-fit-help", "Cycle Contain, Crop and Expand for the authored camera. Crop fills the viewport.")
                : LocalizeAuthored("scene3d.text.frame-fit-preview", "Preview the imported camera. Crop fills the viewport. The gameplay camera stays native."), canAdjustFrameFit),
            Scene3DEntry("preview", LocalizeAuthored("scene3d.text.full-screen-field-preview", "Full-screen field preview"), LocalizeAuthored("scene3d.text.hide-the-editor-panels-press-back-to", "Hide the editor panels. Press Back to return.")),
            Scene3DEntry("camera-motion", FormatAuthored("scene3d.text.camera-motion-value", "Camera motion: {0}", view?.CameraMotion == FieldSceneCameraMotion.CaptureRelative ? LocalizeAuthored("scene3d.text.camera-motion-relative", "Capture relative") : LocalizeAuthored("scene3d.text.camera-motion-static", "Static")), LocalizeAuthored("scene3d.text.camera-motion-help", "A static authored view suppresses native scroll and shake. Capture-relative mode preserves their projected deltas."), view?.Projection == FieldSceneProjection.Authored),
            Scene3DEntry("pose", LocalizeAuthored("scene3d.text.align-author-camera-pose", "Align author camera pose"), LocalizeAuthored("scene3d.text.initialize-pose-against-the-native-camera-check", "Initialize pose against the native camera. Check scale and floor alignment in preview."), asset?.Cameras.Count > 0),
            Scene3DEntry("calibrate", LocalizeAuthored("scene3d.text.fit-3d-landmarks", "Fit 3D landmarks"), LocalizeAuthored("scene3d.text.load-paired-blender-gltf-and-native-xyz", "Load paired Blender/glTF and native XYZ landmarks, then measure the native pixel residual."), instance is not null),
            Scene3DEntry("placement", LocalizeAuthored("scene3d.text.adjust-placement", "Adjust placement"), instance is null ? "" : DescribePlacement(instance), instance is not null),
            Scene3DEntry("surface", LocalizeAuthored("scene3d.text.apply-painted-background-material", "Apply painted background material"), LocalizeAuthored("scene3d.text.keep-fully-opaque-depth-blend-fractional-alpha", "Keep fully opaque depth, blend fractional alpha and receive field shadows."), instance is not null && asset?.Materials.Count > 0),
            Scene3DEntry("clip", FormatAuthored("scene3d.text.clip-value", "Clip: {0}", instance?.Playback?.ClipId ?? LocalizeAuthored("scene3d.text.rest-pose", "Rest pose")), LocalizeAuthored("scene3d.text.cycle-independent-animation-clips", "Cycle independent animation clips."), asset?.Clips.Count > 0),
            Scene3DEntry("clip-play", scene3DPreviewSeconds is null ? LocalizeAuthored("scene3d.text.pause-clip-preview", "Pause clip preview") : LocalizeAuthored("scene3d.text.play-clip-preview", "Play clip preview"), LocalizeAuthored("scene3d.text.control-presentation-only-animation-time", "Control presentation-only animation time."), instance?.Playback is not null),
            Scene3DEntry("clip-time", FormatAuthored("scene3d.text.clip-step-value", "Step clip preview · {0:0.00} s", scene3DPreviewSeconds ?? 0), LocalizeAuthored("scene3d.text.clip-step-help", "Scrub forward 0.25 seconds and wrap."), instance?.Playback is not null),
            Scene3DEntry("replace", FormatAuthored("scene3d.text.background-value", "Background: {0}", Scene3DBackgroundLabel(view?.Background)), LocalizeAuthored("scene3d.text.background-help", "Cycle overlay, selected modules and full replacement for the current native states."), view is not null && view.Projection == FieldSceneProjection.Native),
            Scene3DEntry("modules", LocalizeAuthored("scene3d.text.choose-native-modules", "Choose native modules"), LocalizeAuthored("scene3d.text.select-exactly-which-background-modules-this-view", "Select exactly which background modules this view replaces."), view?.Background == FieldSceneBackgroundMode.SelectedModules),
            Scene3DEntry("capture-states", LocalizeAuthored("scene3d.text.bind-current-native-states", "Bind current native states"), LocalizeAuthored("scene3d.text.apply-this-view-only-when-the-captured", "Apply this view only when the captured background states match."), view is not null),
            Scene3DEntry("cover-states", LocalizeAuthored("scene3d.text.cover-all-native-background-states", "Cover all native background states"), LocalizeAuthored("scene3d.text.review-all-tile-states-before-claiming-them", "Review all tile states before claiming them for this replacement."), view?.Background == FieldSceneBackgroundMode.Replace),
            Scene3DEntry("compare", scene3DCompare ? LocalizeAuthored("scene3d.text.show-custom-scene", "Show custom scene") : LocalizeAuthored("scene3d.text.compare-native-field", "Compare native field"), LocalizeAuthored("scene3d.text.toggle-the-complete-native-presentation", "Toggle the complete native presentation.")),
            Scene3DEntry("lighting", LocalizeAuthored("scene3d.text.edit-active-field-lighting", "Edit active field lighting"), lightingStore is { } lighting ? FormatAuthored("workshop.scene.lighting", "Open {0}. Closing the light editor returns to this scene draft.", lighting.Package.Name) : LocalizeAuthored("scene3d.text.switch-to-the-selected-lighting-editor-and", "Switch to the selected lighting editor and keep the scene draft."), lightingAuthoringEnabled && lightingStore is not null),
            Scene3DEntry("undo", LocalizeAuthored("scene3d.text.undo", "Undo"), LocalizeAuthored("scene3d.text.undo-the-most-recent-draft-edit", "Undo the most recent draft edit."), scene3DUndo.Count != 0),
            Scene3DEntry("redo", LocalizeAuthored("scene3d.text.redo", "Redo"), LocalizeAuthored("scene3d.text.restore-the-most-recently-undone-edit", "Restore the most recently undone edit."), scene3DRedo.Count != 0),
            Scene3DEntry("save", LocalizeAuthored("scene3d.text.save-scene", "Save scene"), LocalizeAuthored("scene3d.text.publish-the-current-field-to-the-selected", "Publish the current field to the selected package."), Scene3DDirty && !scene3DDialogOpen),
            Scene3DEntry("close", LocalizeAuthored("scene3d.text.close-editor", "Close editor"), LocalizeAuthored("scene3d.text.resume-gameplay", "Resume gameplay."))
        ];
        return entries;
    }

    private async void RunScene3DAction(string action)
    {
        if (scene3DDialogOpen)
        {
            return;
        }
        try
        {
            if (action.StartsWith("package:", StringComparison.Ordinal))
            {
                ModPackage package = resourceHost!.Mods.InstalledPackages.Single(package => package.Id == action[8..] && package.HasFieldScene3D);
                FieldScene3DPackageStore store = new(package);
                if (store.RequiresCopy)
                {
                    PrepareScene3DPackage(store);
                }
                else
                {
                    scene3DStore = store;
                    SaveScene3DPreferences();
                    scene3DNotice = FormatAuthored("scene3d.text.selected-package", "Selected {0}", store.Package.Name);
                }
            }
            else if (action.StartsWith("step:", StringComparison.Ordinal))
            {
                StepScene3DPlacement(action[5..]);
            }
            else if (action.StartsWith("module:", StringComparison.Ordinal))
            {
                ToggleScene3DModule(int.Parse(action.AsSpan(7), CultureInfo.InvariantCulture));
            }
            else
            {
                switch (action)
                {
                    case "create":
                        PrepareScene3DPackage();
                        break;
                    case "shortcut":
                        scene3DBindingShortcut = true;
                        scene3DWaitForRelease = true;
                        scene3DNotice = LocalizeAuthored("scene3d.text.release-all-keys-then-press-a-shortcut", "Release all keys, then press a shortcut. Escape cancels.");
                        break;
                    case "edit":
                        OpenScene3DEditor();
                        break;
                    case "export":
                        await ExportScene3DWithDialog();
                        break;
                    case "export-folder":
                        if (scene3DExportedReferencePath is { } folder && Directory.Exists(folder))
                        {
                            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
                        }
                        break;
                    case "import":
                    case "reimport":
                        await ImportScene3DWithDialog(action == "reimport");
                        break;
                    case "view":
                        SelectNextScene3DView();
                        break;
                    case "instance":
                        scene3DInstanceIndex = (scene3DInstanceIndex + 1) % Scene3DView!.Instances.Length;
                        break;
                    case "enabled":
                        ChangeScene3DInstance(instance => instance with { Enabled = !instance.Enabled });
                        break;
                    case "project":
                        CycleScene3DCamera();
                        break;
                    case "inspection":
                        CycleScene3DInspection();
                        break;
                    case "orbit":
                        scene3DInspectionAngle = (scene3DInspectionAngle + MathF.PI / 12) % MathF.Tau;
                        break;
                    case "frame-fit":
                        CycleScene3DFrameFit();
                        break;
                    case "camera-motion":
                        ToggleScene3DCameraMotion();
                        break;
                    case "pose":
                        AlignScene3DCamera();
                        break;
                    case "calibrate":
                        await CalibrateScene3DWithDialog();
                        break;
                    case "placement":
                        gameMenus!.Push("field-scene-3d-placement");
                        break;
                    case "surface":
                        ChangeScene3DInstance(instance => instance with { Materials = scene3DDraft!.Assets[instance.AssetId].Materials.Select(material => new FieldSceneMaterialOverride(material.Id, FieldSceneShading.UnlitShadowReceiver, FieldSceneAlpha.OpaqueCoreAndBlend, true, ReceiveShadows: true)).ToArray() });
                        break;
                    case "clip":
                        CycleScene3DClip();
                        break;
                    case "clip-play":
                        scene3DPreviewSeconds = scene3DPreviewSeconds is null ? 0 : null;
                        break;
                    case "clip-time":
                        scene3DPreviewSeconds = (scene3DPreviewSeconds ?? 0) + 0.25f;
                        break;
                    case "replace":
                        CycleScene3DBackground();
                        break;
                    case "modules":
                        gameMenus!.Push("field-scene-3d-modules");
                        break;
                    case "capture-states":
                        ChangeScene3DView(view => view with { NativeStates = CaptureScene3DStates(), NativeStateSets = null });
                        break;
                    case "cover-states":
                        Dictionary<int, int[]> states = world!.Field!.Background.Where(tile => tile.AnimationId != 255).GroupBy(tile => (int)tile.AnimationId).ToDictionary(group => group.Key, group => new[] { -1 }.Concat(group.Select(tile => (int)tile.AnimationState).Distinct().Order()).ToArray());
                        string coverage = string.Join("\n", states.Select(pair => FormatAuthored("scene3d.text.module-states", "Module {0}: {1}", pair.Key, string.Join(", ", pair.Value))));
                        if (await ConfirmScene3DAsync(LocalizeAuthored("scene3d.text.this-view-replaces-every-listed-background-state", "This view replaces every listed background state. Verify that the custom scene represents any scripted doors, screens and effects in this list.\n") + coverage, LocalizeAuthored("scene3d.text.replace-native-background-states", "Replace native background states"), LocalizeAuthored("scene3d.text.claim-states", "Claim states")))
                        {
                            ChangeScene3DView(view => view with { NativeStates = null, NativeStateSets = states });
                        }
                        break;
                    case "compare":
                        scene3DCompare = !scene3DCompare;
                        break;
                    case "preview":
                        scene3DPreviewFullScreen = !scene3DPreviewFullScreen;
                        break;
                    case "lighting":
                        OpenLightingEditor();
                        scene3DNotice = lightingNotice;
                        break;
                    case "undo":
                        RestoreScene3DDraft(scene3DUndo, scene3DRedo);
                        break;
                    case "redo":
                        RestoreScene3DDraft(scene3DRedo, scene3DUndo);
                        break;
                    case "save":
                        SaveScene3DDraft();
                        break;
                    case "close":
                        if (scene3DPreviewFullScreen)
                        {
                            scene3DPreviewFullScreen = false;
                            break;
                        }
                        if (Scene3DDirty)
                        {
                            gameMenus!.Push(Scene3DExitScreen);
                        }
                        else
                        {
                            CloseScene3DEditor();
                        }
                        break;
                    case "save-and-close" when gameMenus?.ScreenId == Scene3DExitScreen:
                        SaveScene3DDraft();
                        CloseScene3DEditor();
                        break;
                    case "discard-and-close" when gameMenus?.ScreenId == Scene3DExitScreen:
                        CloseScene3DEditor();
                        break;
                }
            }
        }
        catch (Exception exception) when (IsModelBrowserError(exception))
        {
            scene3DNotice = exception.Message;
        }
        finally
        {
            gameMenus?.InvalidateLiveData();
        }
    }

    private void PrepareScene3DPackage(FieldScene3DPackageStore? source = null)
    {
        string name = source is not null ? FormatAuthored("workshop.package.copy.name", "{0} (copy)", source.Package.Name)
            : world?.Field is { } current && CanEditScene3D ? FormatAuthored("workshop.scene.default.field", "3D scene · {0}", current.Name)
            : LocalizeAuthored("workshop.scene.default", "My 3D field scenes");
        string modsRoot = resourceHost!.Mods.PrimaryModsDirectory;
        Guid packageKey = Guid.NewGuid();
        gameMenus!.OpenWorkshopPackageForm(name, _ => FieldScene3DPackageStore.PlannedPackageDirectory(modsRoot, packageKey), Scene3DPackageScreen, value =>
        {
            try
            {
                CreateScene3DPackage(value, source, packageKey);
                return true;
            }
            catch (Exception exception) when (IsModelBrowserError(exception))
            {
                gameMenus.ReportLightingMessage(exception.Message);
                return false;
            }
        }, source?.Package.RootDirectory);
    }

    private void CreateScene3DPackage(string name, FieldScene3DPackageStore? source = null, Guid? packageKey = null)
    {
        scene3DStore = FieldScene3DPackageStore.Create(resourceHost!.Mods.PrimaryModsDirectory, name, source, packageKey);
        resourceHost.Mods.Refresh();
        SaveScene3DPreferences();
        scene3DNotice = FormatAuthored("workshop.scene.written", "Saved to {0}. The package is disabled for normal play.", scene3DStore.Package.RootDirectory);
    }

    private void OpenScene3DEditor()
    {
        if (!CanEditScene3D || world?.Field is not { } current || scene3DStore is null || scene3DDraft is not null)
        {
            throw new InvalidOperationException("Select a writable scene package and enter a stable FFVIII field with GPU rendering.");
        }
        if (scene3DStore.RequiresCopy)
        {
            throw new InvalidOperationException(LocalizeAuthored("workshop.scene.copy.required", "Create a working copy on the 3D scene project page before opening this editor."));
        }
        FieldSceneDraft saved = scene3DStore.Open(current.Name);
        if (!world.BeginLightingEdit())
        {
            throw new InvalidOperationException("Wait until the current field has been drawn before opening the editor.");
        }
        scene3DSaved = saved;
        scene3DDraft = saved.Prepared;
        FieldSceneView[] views = saved.Prepared.Document.Views;
        int slot = world.Events.Scene.CameraIndex;
        scene3DSelectedView = (views.FirstOrDefault(view => view.Matches(slot, world.Events.BackgroundStates)) ??
            views.FirstOrDefault(view => view.CameraSlot == slot) ?? views.FirstOrDefault())?.Id;
        scene3DInstanceIndex = 0;
        scene3DFrozenTime = gameplayClock.Total;
        scene3DPreviewStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        scene3DCompare = false;
        scene3DPreviewFullScreen = false;
        scene3DInspection = Scene3DInspectionMode.GameCamera;
        scene3DInspectionAngle = MathF.PI / 12;
        scene3DPreviewSeconds = null;
        scene3DUndo.Clear();
        scene3DRedo.Clear();
        scene3DImports.Clear();
        presentationTiming.DiscardPendingTime();
        scene3DMenuReturn = CaptureDebugToolMenu();
        gameMenus!.Open(Scene3DEditorScreen);
        SynchronizeUiMoviePause();
    }

    private void CloseScene3DEditor()
    {
        scene3DDraft = null;
        scene3DPreviewFullScreen = false;
        scene3DTransformMode = null;
        scene3DSaved = null;
        scene3DUndo.Clear();
        scene3DRedo.Clear();
        scene3DImports.Clear();
        world?.EndLightingEdit();
        if (scene3DMenuReturn is { } destination)
        {
            scene3DMenuReturn = null;
            RestoreDebugToolMenu(destination);
        }
        else
        {
            gameMenus?.Close();
        }
        presentationTiming.DiscardPendingTime();
        SynchronizeUiMoviePause();
    }

    private async Task<bool> ConfirmScene3DAsync(string details, string title, string confirm)
    {
        scene3DDialogOpen = true;
        try
        {
            return await ModelBrowserDialogs.ShowConfirmationAsync(new(details, title, LocalizeAuthored("common.cancel", "Cancel"), confirm, LocalizeAuthored("scene3d.text.scroll-review", "Up / Down: scroll review")));
        }
        finally
        {
            scene3DDialogOpen = false;
        }
    }

    private async Task ExportScene3DWithDialog()
    {
        if (!CanEditScene3D || world is not { } owner)
        {
            throw new InvalidOperationException("Open a stable FFVIII field before exporting.");
        }
        FieldAssets current = owner.Field!;
        string? path;
        scene3DDialogOpen = true;
        try
        {
            path = await ModelBrowserDialogs.PathAsync(ModelBrowserDialogs.Desktop.SelectFolderAsync(new(LocalizeAuthored("scene3d.text.export-native-field-reference-to-blender", "Export native field reference to Blender"))));
        }
        finally
        {
            scene3DDialogOpen = false;
            keyboard.SuppressHeldNameInput();
        }
        if (path is not null && ReferenceEquals(owner, world) && ReferenceEquals(current, owner.Field))
        {
            string destination = Path.Combine(path, current.Name + "-reference");
            scene3DNotice = FormatAuthored("scene3d.text.exported-reference", "Exported {0}", ExportCurrentScene3D(destination));
            scene3DExportedReferencePath = destination;
            if (gameMenus?.ScreenId == "mods-create")
            {
                gameMenus.Push(Scene3DPackageScreen);
            }
        }
    }

    private string ExportCurrentScene3D(string path) => world!.ExportScene3DReference(path, resourceHost!.Resources.Source.Edition.ToString(), resourceHost.Resources.ResourceLanguage, gameplayClock.Total);

    private async Task ImportScene3DWithDialog(bool reimport)
    {
        PreparedFieldScene draft = scene3DDraft ?? throw new InvalidOperationException("Open the field scene editor before importing.");
        string? path;
        scene3DDialogOpen = true;
        try
        {
            path = await ModelBrowserDialogs.ImportAsync(Window.Handle, globalSettings, (key, text) => key switch
            {
                "model.dialog.filter.glb" => "glTF binary scene (*.glb)",
                "model.dialog.import.title" => "Import 3D field scene from Blender",
                _ => LocalizeUiText(key, text)
            });
        }
        finally
        {
            scene3DDialogOpen = false;
            keyboard.SuppressHeldNameInput();
        }
        if (path is null || !ReferenceEquals(draft, scene3DDraft))
        {
            return;
        }
        byte[] bytes = FieldScene3DPackageStore.ReadGlb(path);
        FieldSceneAsset asset = await Task.Run(() => FieldSceneAsset.ImportGlb(bytes));
        string summary = FormatAuthored("scene3d.text.asset-review", "{0} · Native camera {1}\n{2}", draft.Document.Field, world!.Events.Scene.CameraIndex, DescribeScene3DAsset(asset));
        if (reimport && Scene3DInstance is { } instance)
        {
            FieldSceneAsset before = draft.Assets[instance.AssetId];
            string[] removed = before.Primitives.Select(primitive => primitive.Id).Except(asset.Primitives.Select(primitive => primitive.Id)).Concat(before.Materials.Select(material => material.Id).Except(asset.Materials.Select(material => material.Id))).Concat(before.Clips.Select(clip => clip.Id).Except(asset.Clips.Select(clip => clip.Id))).Concat(before.Cameras.Select(camera => camera.Id).Except(asset.Cameras.Select(camera => camera.Id))).ToArray();
            if (removed.Length != 0)
            {
                summary += "\n\nRemoved or renamed IDs:\n" + string.Join("\n", removed) + "\nSave requires valid clip, camera and material bindings.";
            }
        }
        if (await ConfirmScene3DAsync(summary, reimport ? LocalizeAuthored("scene3d.text.reimport-scene-asset", "Reimport scene asset") : LocalizeAuthored("scene3d.text.import-3d-field-scene", "Import 3D field scene"), LocalizeAuthored("scene3d.text.preview", "Preview")) && ReferenceEquals(draft, scene3DDraft))
        {
            ApplyScene3DImport(bytes, asset, reimport);
        }
    }

    private static string DescribeScene3DAsset(FieldSceneAsset asset)
    {
        long textureBytes = asset.Geometry.Textures.Sum(texture => (long)texture.Width * texture.Height * 4);
        string clips = string.Join(", ", asset.Clips.Select(clip => $"{clip.Name} ({clip.Duration:0.###} s)"));
        return $"{asset.Geometry.Meshes.Count} primitives · {asset.Materials.Count} materials · {asset.Geometry.Bones.Count(bone => bone.IsJoint)} joints · {asset.Cameras.Count} cameras\n{asset.Geometry.Textures.Count} decoded textures · {textureBytes / 1048576.0:0.##} MiB\n{clips}\n{string.Join("\n", asset.Warnings)}";
    }

    private void ApplyScene3DImport(byte[] bytes, FieldSceneAsset asset, bool reimport)
    {
        PreparedFieldScene draft = scene3DDraft ?? throw new InvalidOperationException("Open the field scene editor before importing.");
        string digest = FieldSceneDocuments.Digest(bytes);
        string assetId = reimport && Scene3DInstance is { } selected ? selected.AssetId : UniqueScene3DId(asset.Id, draft.Assets.Keys);
        Dictionary<string, FieldSceneAsset> assets = new(draft.Assets, StringComparer.Ordinal) { [assetId] = asset };
        FieldSceneDocument document = draft.Document;
        FieldSceneAssetBinding[] assetBindings = [.. document.Assets.Where(binding => binding.Id != assetId), new(assetId, digest)];
        FieldSceneView[] views = document.Views;
        if (!reimport)
        {
            FieldSceneView? view = Scene3DView;
            if (view?.CameraSlot != world!.Events.Scene.CameraIndex)
            {
                view = null;
            }
            string id = UniqueScene3DId("camera-" + world.Events.Scene.CameraIndex.ToString(CultureInfo.InvariantCulture), views.Select(view => view.Id));
            view ??= new(id, world.Events.Scene.CameraIndex, FieldSceneBackgroundMode.Overlay, []);
            FieldSceneInstance instance = new(UniqueScene3DId(assetId, view.Instances.Select(instance => instance.Id)), assetId, FieldSceneDocuments.Values(Matrix4x4.CreateRotationX(MathF.PI / 2) * Matrix4x4.CreateScale(128)), Calibration: "Native reference basis (128 field units per glTF unit)");
            scene3DSelectedView = view.Id;
            scene3DInstanceIndex = view.Instances.Length;
            views = [.. views.Where(other => other.Id != view.Id), view with { Instances = [.. view.Instances, instance] }];
        }
        scene3DImports[digest] = bytes;
        SetScene3DDraft(new(draft.PackageId, document with { Assets = assetBindings, Views = views }, assets));
        scene3DNotice = DescribeScene3DAsset(asset);
    }

    private static string UniqueScene3DId(string name, IEnumerable<string> existing)
    {
        string root = string.IsNullOrWhiteSpace(name) ? "scene" : name[..Math.Min(225, name.Length)];
        HashSet<string> ids = new(existing, StringComparer.Ordinal);
        string id = root;
        for (int index = 2; ids.Contains(id); index++)
        {
            id = root + "-" + index.ToString(CultureInfo.InvariantCulture);
        }
        return id;
    }
}
