using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private sealed record LightingWorkspace(string? SelectedPackageId, LightingShortcutSettings? Shortcuts);
    private LightingEditorController? lightingEditor;
    private DebugToolMenuReturn? lightingMenuReturn;
    private FieldLightingPackageStore? lightingStore;
    private FieldLightingSceneSnapshot? lightingSavedScene;
    private LightingShortcutSettings lightingShortcuts = new();
    private string? lightingRememberedPackage;
    private bool lightingAuthoringEnabled;
    private KeyboardState lightingPreviousKeys;
    private LightingEditorCommand? lightingRebinding;
    private bool lightingRebindingWaitForRelease;
    private string lightingNotice = "";
    private string? lightingPreviewError;
    private long lightingPreviewGeneration = -1;
    private string? lightingPreviewField;
    private int lightingEditingFieldId;
    private FieldAssets? lightingEditingField;
    private TimeSpan lightingFrozenTime;
    private bool lightingNameInputActive;
    private string LightingWorkspacePath => Path.Combine(Path.GetDirectoryName(UiPreferencesPath)!, "lighting-authoring.json");

    private void ConnectLightingAuthoring()
    {
        try
        {
            if (File.Exists(LightingWorkspacePath))
            {
                LightingWorkspace? workspace = JsonSerializer.Deserialize<LightingWorkspace>(File.ReadAllText(LightingWorkspacePath));
                if (workspace is not null)
                {
                    LightingShortcutSettings shortcuts = workspace.Shortcuts ?? new();
                    shortcuts.Validate();
                    lightingShortcuts = shortcuts;
                    lightingRememberedPackage = workspace.SelectedPackageId;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            lightingNotice = FormatAuthored("lighting.host.lighting-preferences-could-not-be-loaded", "Lighting preferences could not be loaded: {0}", exception.Message);
        }
        if (resourceHost!.Mods.InstalledPackages.FirstOrDefault(package => package.Id == lightingRememberedPackage && package.HasLighting) is { } rememberedPackage)
        {
            try
            {
                lightingStore = FieldLightingPackageStore.Open(rememberedPackage);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                lightingNotice = FormatAuthored("lighting.host.the-remembered-lighting-mod-needs-a-writable", "The remembered lighting mod needs a writable custom copy: {0}", exception.Message);
            }
        }
        gameMenus!.ConnectLightingAuthoring(LightingAuthoringEntries, LightingAuthoringAction, CreateLightingPackage, resourceHost!.Mods.PrimaryModsDirectory);
        gameMenus.Register(new MenuScreenDefinition
        {
            Id = "lighting-shortcuts",
            Title = LocalizeAuthored("lighting.host.lighting-editor-shortcuts", "Lighting editor shortcuts"),
            Help = LocalizeAuthored("lighting.host.choose-a-command-release-the-keys-then", "Choose a command, release the keys, then press a new shortcut. Captured keys never reach gameplay."),
            Entries = _ => LightingShortcutEntries(),
            GalleryEligible = false
        });
    }

    private IReadOnlyList<MenuEntry> LightingAuthoringEntries()
    {
        ModPackage? selected = lightingStore?.Package;
        ModPackage? installed = resourceHost!.Mods.InstalledPackages.FirstOrDefault(package => package.Id == selected?.Id);
        List<MenuEntry> entries =
        [
            new("lighting-create", LocalizeAuthored("lighting.host.create-lighting-mod", "Create lighting mod"), LocalizeAuthored("lighting.host.create-one-empty-writable-package-select-it", "Create one empty writable package, select it and enable authoring."), Action: new("lighting-authoring", "new")),
            new("lighting-toggle", FormatAuthored("lighting.host.mode", "Lighting authoring mode: {0}", lightingAuthoringEnabled ? LocalizeAuthored("debug.addactor.value.on", "On") : LocalizeAuthored("debug.addactor.value.off", "Off")), LocalizeAuthored("lighting.host.authoring-preview-uses-only-the-selected-package", "Authoring preview uses only the selected package. Turning it off restores installed mod selection."), Action: new("lighting-authoring", "toggle"), Enabled: selected is not null || lightingRememberedPackage is not null),
            new("lighting-selected", selected is null ? LocalizeAuthored("lighting.host.no-package", "No lighting mod selected") : FormatAuthored("lighting.host.package-selected", "Selected: {0}", selected.Name), selected is null ? LocalizeAuthored("lighting.host.choose-an-existing-package-below-or-create", "Choose an existing package below or create one.") : FormatAuthored("lighting.host.installed-activation", "Installed activation: {0}. Preview uses the selected package.", installed?.RequestedEnabled == true ? LocalizeAuthored("lighting.editor.enabled", "Enabled") : LocalizeAuthored("lighting.editor.disabled", "Disabled")), Enabled: false),
            new("lighting-open", FormatAuthored("lighting.host.open-field", "Open current scene light editor ({0})", lightingShortcuts.Describe(LightingEditorCommand.OpenEditor)), LightingFieldAuthoringHelp(), Action: new("lighting-authoring", "open"), Enabled: lightingAuthoringEnabled && CanInteractWithCurrentField && fieldGpu is IFieldLightingRenderer { FieldLightingSupported: true }),
            new("lighting-activate", LocalizeAuthored("lighting.host.enable-selected-mod-for-normal-play", "Enable selected mod for normal play"), LocalizeAuthored("lighting.host.enable-the-saved-package-through-the-installed", "Enable the saved package through the installed mod configuration."), Action: new("lighting-authoring", "enable"), Enabled: selected is not null && installed?.RequestedEnabled != true),
            new("lighting-shortcuts", LocalizeAuthored("lighting.host.editor-shortcuts", "Editor shortcuts"), LocalizeAuthored("lighting.host.rebind-all-commands-including-opening-and-hiding", "Rebind all commands, including opening and hiding the editor."), Destination: "lighting-shortcuts")
        ];
        foreach (ModPackage package in resourceHost.Mods.InstalledPackages.Where(package => package.HasLighting))
        {
            bool protectedPackage = WorkshopPackageIsProtected(package, FieldLightingSceneIO.ComponentPath);
            string label = selected?.Id == package.Id ? FormatAuthored("lighting.host.selected-package-entry", "Selected · {0}", package.Name) : package.Name;
            if (protectedPackage)
            {
                label = FormatAuthored("workshop.package.protected", "{0} · protected", label);
            }
            entries.Add(new("lighting-package-" + package.Id, label, protectedPackage ? LocalizeAuthored("lighting.host.a-writable-copy-is-required", "A writable copy is required.") : package.RootDirectory, Action: new("lighting-authoring", "select:" + package.Id)));
        }
        if (lightingNotice.Length > 0)
        {
            entries.Add(new("lighting-notice", lightingNotice, "", Enabled: false));
        }
        return entries;
    }

    private string LightingFieldAuthoringHelp()
    {
        if (!CanInteractWithCurrentField || world?.Field is not { } current)
        {
            return LocalizeAuthored("lighting.host.the-light-editor-requires-a-stable-ffviii", "The light editor requires a stable FFVIII field, outside movies, transitions and battles.");
        }
        if (fieldGpu is not IFieldLightingRenderer { FieldLightingSupported: true })
        {
            return (fieldGpu as IFieldLightingRenderer)?.FieldLightingUnavailableReason ?? LocalizeAuthored("lighting.host.the-current-graphics-renderer-does-not-support", "The current graphics renderer does not support field lighting.");
        }
        return FormatAuthored("workshop.lighting.field", "Field: {0}. Enable authoring preview to open the editor.", current.Name);
    }

    private IReadOnlyList<MenuEntry> LightingShortcutEntries()
    {
        List<MenuEntry> entries = Enum.GetValues<LightingEditorCommand>().Select(command => new MenuEntry("lighting-key-" + command, FormatAuthored("lighting.host.key-summary", "{0}: {1}", LightingShortcutSettings.Label(command, LocalizeUiResource, EffectiveUiLanguage()), lightingShortcuts.Describe(command)), lightingRebinding == command ? LocalizeAuthored("lighting.host.release-all-keys-then-press-the-new", "Release all keys, then press the new shortcut.") : LocalizeAuthored("lighting.host.select-to-capture-a-new-shortcut", "Select to capture a new shortcut."), Action: new("lighting-authoring", "bind:" + command))).ToList();
        entries.Add(new("lighting-defaults", LocalizeAuthored("lighting.host.restore-defaults", "Restore defaults"), LocalizeAuthored("lighting.host.restore-the-standard-lighting-editor-shortcuts", "Restore the standard lighting editor shortcuts."), Action: new("lighting-authoring", "defaults")));
        if (lightingNotice.Length > 0)
        {
            entries.Add(new("lighting-notice", lightingNotice, "", Enabled: false));
        }
        return entries;
    }

    private void LightingAuthoringAction(string action)
    {
        if (lightingEditor is not null)
        {
            lightingEditor.RequestClose(() => LightingAuthoringAction(action));
            return;
        }
        try
        {
            if (action == "new")
            {
                PrepareLightingPackage();
            }
            else if (action == "toggle")
            {
                if (!lightingAuthoringEnabled && lightingStore is null && lightingRememberedPackage is { } remembered)
                {
                    ModPackage? package = resourceHost!.Mods.InstalledPackages.FirstOrDefault(package => package.Id == remembered && package.HasLighting);
                    if (package is null)
                    {
                        lightingRememberedPackage = null;
                        lightingNotice = LocalizeAuthored("lighting.host.the-previously-selected-lighting-mod-is-no", "The previously selected lighting mod is no longer installed. Select a package or create one.");
                        SaveLightingWorkspace();
                    }
                    else
                    {
                        SelectLightingPackage(package);
                    }
                }
                else if (lightingStore is null)
                {
                    lightingAuthoringEnabled = false;
                    lightingNotice = LocalizeAuthored("lighting.host.select-a-lighting-mod-or-create-one", "Select a lighting mod or create one before enabling authoring.");
                }
                else
                {
                    lightingAuthoringEnabled = !lightingAuthoringEnabled;
                }
                InvalidateLightingPreview();
            }
            else if (action == "open")
            {
                OpenLightingEditor();
            }
            else if (action == "enable" && lightingStore is not null)
            {
                ModOperationResult result = resourceHost!.Mods.SetEnabled(lightingStore.Package.Id, true);
                if (!result.Success)
                {
                    lightingNotice = result.Error ?? LocalizeAuthored("lighting.host.the-lighting-mod-could-not-be-enabled", "The lighting mod could not be enabled.");
                }
                else
                {
                    lightingNotice = LocalizeAuthored("lighting.host.the-saved-lighting-mod-is-enabled-for", "The saved lighting mod is enabled for normal play.");
                }
                resourceHost.Mods.Refresh();
            }
            else if (action.StartsWith("select:", StringComparison.Ordinal))
            {
                ModPackage package = resourceHost!.Mods.InstalledPackages.Single(package => package.Id == action[7..] && package.HasLighting);
                if (!FieldLightingPackageStore.CanEdit(package, out _))
                {
                    PrepareLightingPackage(package);
                }
                else
                {
                    SelectLightingPackage(package);
                }
            }
            else if (action.StartsWith("bind:", StringComparison.Ordinal))
            {
                lightingRebinding = Enum.Parse<LightingEditorCommand>(action[5..]);
                lightingRebindingWaitForRelease = true;
                lightingNotice = LocalizeAuthored("lighting.host.release-the-keys-then-press-the-new", "Release the keys, then press the new shortcut.");
            }
            else if (action == "defaults")
            {
                SaveLightingShortcuts(new());
                lightingNotice = LocalizeAuthored("lighting.host.default-shortcuts-restored", "Default shortcuts restored.");
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or ArgumentException or JsonException)
        {
            lightingNotice = exception.Message;
        }
        gameMenus?.InvalidateLiveData();
    }

    private void PrepareLightingPackage(ModPackage? source = null)
    {
        string modsRoot = resourceHost!.Mods.PrimaryModsDirectory;
        Guid packageKey = Guid.NewGuid();
        string name = source is null ? LocalizeAuthored("workshop.lighting.default", "My field lighting") : FormatAuthored("workshop.package.copy.name", "{0} (copy)", source.Name);
        gameMenus!.OpenWorkshopPackageForm(name, value => FieldLightingPackageStore.PlannedPackageDirectory(modsRoot, value, packageKey), "lighting-authoring", value => WriteWorkshopLightingPackage(modsRoot, value, source, packageKey), source?.RootDirectory);
    }

    private bool WriteWorkshopLightingPackage(string modsRoot, string name, ModPackage? source, Guid packageKey)
    {
        try
        {
            FieldLightingPackageStore store = source is null ? FieldLightingPackageStore.Create(modsRoot, name, packageKey) : FieldLightingPackageStore.CreateWritableCopy(modsRoot, source, name, packageKey);
            AdoptLightingStore(store);
            resourceHost!.Mods.Refresh();
            lightingNotice = FormatAuthored("workshop.lighting.written", "Saved to {0}. Authoring preview is on. The package is disabled for normal play.", store.Package.RootDirectory);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or JsonException)
        {
            gameMenus!.ReportLightingMessage(exception.Message);
            return false;
        }
    }

    private void CreateLightingPackage(string name)
    {
        try
        {
            AdoptLightingStore(FieldLightingPackageStore.Create(resourceHost!.Mods.PrimaryModsDirectory, name));
            resourceHost.Mods.Refresh();
            lightingNotice = FormatAuthored("lighting.host.package-created", "Created {0}. Authoring preview is on; installed activation remains disabled.", lightingStore!.Package.Name);
            gameMenus!.ReturnToLightingAuthoring();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            lightingNotice = exception.Message;
            gameMenus!.ReportLightingMessage(exception.Message);
        }
        ResetLightingInput();
    }

    private void SelectLightingPackage(ModPackage package)
    {
        AdoptLightingStore(FieldLightingPackageStore.Open(package));
        lightingNotice = FormatAuthored("lighting.host.preview-package", "Authoring preview: {0}", package.Name);
    }

    private void AdoptLightingStore(FieldLightingPackageStore store)
    {
        lightingStore = store;
        lightingRememberedPackage = store.Package.Id;
        lightingAuthoringEnabled = true;
        InvalidateLightingPreview();
        SaveLightingWorkspace();
    }

    private void SaveLightingWorkspace()
    {
        try
        {
            string path = LightingWorkspacePath;
            AtomicFile.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(new LightingWorkspace(lightingRememberedPackage, lightingShortcuts)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            lightingNotice = FormatAuthored("lighting.host.lighting-preferences-could-not-be-saved", "Lighting preferences could not be saved: {0}", exception.Message);
        }
    }

    private void SaveLightingShortcuts(LightingShortcutSettings shortcuts)
    {
        shortcuts.Validate();
        lightingShortcuts = shortcuts;
        SaveLightingWorkspace();
        ResetLightingInput();
    }

    private void InvalidateLightingPreview()
    {
        lightingPreviewGeneration = -1;
        lightingPreviewField = null;
        lightingSavedScene = null;
        lightingPreviewError = null;
    }

    private FieldLightingScene? ResolveFieldLighting()
    {
        if (session.State.Scene != SceneKind.Field || world?.Field is not { } current)
        {
            return null;
        }
        if (lightingEditor is not null)
        {
            if (current.Id != lightingEditingFieldId || !ReferenceEquals(current, lightingEditingField))
            {
                throw new InvalidOperationException("The field changed while its lighting draft was frozen.");
            }
            return lightingEditor.Draft;
        }
        if (!lightingAuthoringEnabled || lightingStore is null)
        {
            return resourceHost?.Mods.Lighting.ResolveScene(current.Name);
        }
        long generation = resourceHost!.Mods.Catalog.Generation;
        if (lightingPreviewField != current.Name || lightingPreviewGeneration != generation)
        {
            try
            {
                lightingSavedScene = lightingStore.ReadScene(current.Name);
                lightingPreviewError = null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                lightingNotice = FormatAuthored("lighting.host.lighting-preview-could-not-reload", "Lighting preview could not reload: {0}", exception.Message);
                lightingPreviewError = lightingNotice;
                if (lightingSavedScene?.Scene.FieldName != current.Name)
                {
                    lightingSavedScene = new(FieldLightingScene.Empty(current.Name), FieldLightingPackageStore.AbsentRevision);
                }
            }
            lightingPreviewField = current.Name;
            lightingPreviewGeneration = generation;
        }
        return lightingSavedScene!.Scene;
    }

    private void OpenLightingEditor()
    {
        if (lightingEditor is not null || !lightingAuthoringEnabled || lightingStore is null)
        {
            return;
        }
        if (!CanInteractWithCurrentField)
        {
            lightingNotice = LocalizeAuthored("lighting.host.the-light-editor-requires-a-stable-ffviii", "The light editor requires a stable FFVIII field, outside movies, transitions and battles.");
            return;
        }
        if (fieldGpu is not IFieldLightingRenderer { FieldLightingSupported: true })
        {
            lightingNotice = (fieldGpu as IFieldLightingRenderer)?.FieldLightingUnavailableReason ?? LocalizeAuthored("lighting.host.the-current-graphics-renderer-does-not-support", "The current graphics renderer does not support field lighting. Legacy rendering remains active.");
            gameMenus!.ReportLightingMessage(lightingNotice);
            return;
        }
        string? conflict = LightingShortcutConflict(LightingEditorCommand.OpenEditor, lightingShortcuts.Bindings[LightingEditorCommand.OpenEditor]);
        if (conflict is not null)
        {
            lightingNotice = conflict;
            if (gameMenus?.IsDebugRoomOpen == true)
            {
                gameMenus.Push("lighting-shortcuts");
            }
            else
            {
                gameMenus!.Open("lighting-shortcuts", true);
            }
            return;
        }
        try
        {
            FieldAssets current = world!.Field!;
            lightingSavedScene = lightingStore.ReadScene(current.Name);
            Vector3 pivot = LightingInitialPivot(current);
            float actorScale = LightingActorHeight(current);
            lightingEditingFieldId = current.Id;
            lightingEditingField = current;
            lightingFrozenTime = gameplayClock.Total;
            if (!world.BeginLightingEdit())
            {
                lightingNotice = LocalizeAuthored("lighting.host.wait-for-the-current-field-to-be", "Wait for the current field to be presented before opening its light editor.");
                return;
            }
            lightingEditor = new(lightingSavedScene.Scene, lightingStore.Package.Name, pivot, actorScale, SaveLightingScene, CloseLightingEditor, lightingShortcuts);
            lightingEditor.LocalizeText = LocalizeUiResource;
            lightingEditor.InterfaceLanguage = EffectiveUiLanguage;
            UiPreferences preferences = ReadCurrentUiPreferences();
            lightingEditor.TextScale = preferences.TextScale / 100f * preferences.UiFontSize / 24f;
            if (lightingEditor.TextScale > 1 || gameMenus?.ScreenId == "lighting-authoring" || keyboard.LastInputDevice == ControlDevice.Controller)
            {
                lightingEditor.OpenAccessibleControls();
            }
            lightingEditor.SettingsChanged += SaveLightingShortcuts;
            lightingEditor.ShortcutConflict = LightingShortcutConflict;
            lightingEditor.ReadClipboard = authoringClipboard.Paste;
            lightingEditor.WriteClipboard = authoringClipboard.Copy;
            lightingEditor.SetProjection(ProjectLightingPoint, PickLightingGround, LightingScreenRay);
            lightingEditor.SetInspectionWalkmesh(current.Walkmesh.Triangles);
            lightingEditor.SetReceiverDiagnostics(() => world!.LightingNativeShadowReceivers);
            lightingMenuReturn = CaptureDebugToolMenu();
            gameMenus?.Close();
            presentationTiming.DiscardPendingTime();
            ResetLightingInput();
            SynchronizeUiMoviePause();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or JsonException)
        {
            lightingNotice = exception.Message;
            if (scene3DDraft is null)
            {
                world?.EndLightingEdit();
            }
        }
    }

    private Vector3 LightingInitialPivot(FieldAssets current)
    {
        if (events?.PlayerActor is { } actor)
        {
            return new(actor.X, actor.Y, actor.Z);
        }
        if (current.Walkmesh.Triangles.Count > 0)
        {
            var triangle = current.Walkmesh.Triangles[current.Walkmesh.Triangles.Count / 2];
            return (triangle.A + triangle.B + triangle.C) / 3;
        }
        return Vector3.Zero;
    }

    private float LightingActorHeight(FieldAssets current)
    {
        int modelId = events?.PlayerActor?.RenderModelId ?? -1;
        if ((uint)modelId < current.Models.Count)
        {
            Vector3[] pose = current.Models[modelId].Pose(0, 0);
            if (pose.Length > 0)
            {
                float height = pose.Max(point => point.Z) - pose.Min(point => point.Z);
                if (height > 0 && float.IsFinite(height))
                {
                    return height;
                }
            }
        }
        return 100;
    }

    private string? SaveLightingScene(FieldLightingScene scene)
    {
        try
        {
            lightingSavedScene = lightingStore!.SaveScene(scene, lightingSavedScene!.Revision);
            lightingPreviewField = scene.FieldName;
            lightingPreviewGeneration = resourceHost!.Mods.Catalog.Generation;
            resourceHost.Mods.Refresh();
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            return exception.Message;
        }
    }

    private void CloseLightingEditor()
    {
        lightingEditor = null;
        lightingEditingField = null;
        if (scene3DDraft is null)
        {
            world?.EndLightingEdit();
        }
        else
        {
            gameMenus?.Open(Scene3DEditorScreen);
        }
        if (lightingMenuReturn is { } destination)
        {
            lightingMenuReturn = null;
            RestoreDebugToolMenu(destination);
        }
        InvalidateLightingPreview();
        presentationTiming.DiscardPendingTime();
        ResetElapsedTime();
        ResetLightingInput();
        drainUiButtons = true;
        SynchronizeUiMoviePause();
    }

    private void ResetLightingInput()
    {
        KeyboardState keys = physicalInput.ReadKeyboard();
        lightingPreviousKeys = keys;
        lightingEditor?.ResetInput(keys, physicalInput.ReadMouse());
        keyboard.Read(keys, physicalInput.ReadController(), false);
        keyboard.SuppressHeldUiInput();
        movieSkipGesture.Reset();
    }

    private bool UpdateLightingAuthoring(GameTime time)
    {
        KeyboardState keys = physicalInput.ReadKeyboard();
        if (lightingEditor is not null)
        {
            // Preparation remains responsive; publishing another package's resources is deferred until the frozen field is released.
            resourceHost?.Mods.PreparePending();
            LightingEditorController editor = lightingEditor;
            keyboard.NativeButtonsOwnInput = false;
            InputFrame controllerInput = keyboard.Read(keys, physicalInput.ReadController(), physicalInput.CanRead);
            editor.Poll(keys, physicalInput.ReadMouse(), physicalInput.CanRead, GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
            if (physicalInput.CanRead)
            {
                editor.DispatchControllerInput(keyboard, controllerInput);
            }
            lightingPreviousKeys = keys;
            if (pendingCapture is null)
            {
                controls?.Poll();
            }
            presentationTiming.DiscardPendingTime();
            presentationPacer.WaitForNextFrame(appliedFrameLimit ?? 60);
            controllerFeedback?.Update(session.State.VibrationProcess, false, keyboard.Profile.Controller.VibrationEnabled);
            fieldAudio?.Update();
            return true;
        }
        if (lightingRebinding is not null)
        {
            UpdateLightingShortcutCapture(keys);
            lightingPreviousKeys = keys;
            return false;
        }
        bool open = physicalInput.CanRead && lightingShortcuts.Bindings[LightingEditorCommand.OpenEditor].Matches(keys) && !lightingShortcuts.Bindings[LightingEditorCommand.OpenEditor].Matches(lightingPreviousKeys);
        lightingPreviousKeys = keys;
        if (open && lightingAuthoringEnabled && gameMenus?.IsTypingName != true && gameMenus?.IsLightingNameEditing != true && gameMenus?.IsCapturingControls != true && !localizationWorkbench.OwnsKeyboard)
        {
            OpenLightingEditor();
            return lightingEditor is not null;
        }
        return false;
    }

    private void UpdateLightingShortcutCapture(KeyboardState keys)
    {
        if (lightingRebindingWaitForRelease)
        {
            lightingRebindingWaitForRelease = keys.GetPressedKeys().Length != 0;
            return;
        }
        Keys key = keys.GetPressedKeys().FirstOrDefault(key => key is not (Keys.LeftControl or Keys.RightControl or Keys.LeftShift or Keys.RightShift or Keys.LeftAlt or Keys.RightAlt));
        if (key == Keys.None)
        {
            return;
        }
        LightingEditorCommand command = lightingRebinding!.Value;
        AuthoringKeyChord chord = new(key, keys.IsKeyDown(Keys.LeftControl) || keys.IsKeyDown(Keys.RightControl), keys.IsKeyDown(Keys.LeftShift) || keys.IsKeyDown(Keys.RightShift), keys.IsKeyDown(Keys.LeftAlt) || keys.IsKeyDown(Keys.RightAlt));
        lightingRebinding = null;
        try
        {
            string? conflict = LightingShortcutConflict(command, chord);
            if (conflict is not null)
            {
                throw new InvalidDataException(conflict);
            }
            SaveLightingShortcuts(lightingShortcuts.Rebind(command, chord));
            lightingNotice = command + " is now " + chord + ".";
        }
        catch (InvalidDataException exception)
        {
            lightingNotice = exception.Message;
        }
        keyboard.Read(keys, physicalInput.ReadController(), false);
        keyboard.SuppressHeldUiInput();
        gameMenus?.InvalidateLiveData();
    }

    private string? LightingShortcutConflict(LightingEditorCommand command, AuthoringKeyChord chord)
    {
        return LightingHostInputPolicy.FindConflict(keyboard.Profile, command, chord);
    }

    private LightingEditorViewportMapping LightingViewportMapping()
    {
        Rectangle bounds = GraphicsDevice.Viewport.Bounds;
        return lightingEditor!.Viewport.Map(bounds.Width, bounds.Height, world!.RenderWidth, world.RenderHeight);
    }

    private void DrawLightingField(Rectangle bounds)
    {
        Texture2D texture = PresentedFieldTexture;
        LightingEditorViewportMapping mapping = lightingEditor!.Viewport.Map(bounds.Width, bounds.Height, texture.Width, texture.Height);
        Microsoft.Xna.Framework.Vector2 position = new(bounds.X + mapping.FrameOrigin.X, bounds.Y + mapping.FrameOrigin.Y);
        Microsoft.Xna.Framework.Vector2 scale = new(mapping.FieldScale.X, mapping.FieldScale.Y);
        batch.Draw(texture, position, null, Color.White, 0, Microsoft.Xna.Framework.Vector2.Zero, scale, SpriteEffects.None, 0);
    }

    private Vector2? ProjectLightingPoint(Vector3 point)
    {
        return world?.ProjectLightingPoint(point) is { } projected ? LightingViewportMapping().FieldToDesign(projected) : null;
    }

    private Vector3? PickLightingGround(Vector2 point)
    {
        GameWorld currentWorld = world!;
        Vector2 pixel = LightingViewportMapping().DesignToField(point);
        if (pixel.X < 0 || pixel.Y < 0 || pixel.X >= currentWorld.RenderWidth || pixel.Y >= currentWorld.RenderHeight)
        {
            return null;
        }
        return currentWorld.TryPickLightingGround(pixel, out Vector3 position) ? position : null;
    }

    private LightingEditorRay? LightingScreenRay(Vector2 point)
    {
        return world!.TryLightingScreenRay(LightingViewportMapping().DesignToField(point), out Vector3 origin, out Vector3 direction) ? new(origin, direction) : null;
    }

    private void DrawLightingAuthoring(Rectangle bounds)
    {
        if (uiCanvas is null)
        {
            return;
        }
        if (lightingEditor is not null)
        {
            lightingEditor.RendererStatus = world?.LightingUnavailableReason ?? world?.LightingShadowDiagnostic ?? "";
            if (lightingEditor.OverlayVisible)
            {
                UiPreferences preferences = ReadCurrentUiPreferences();
                lightingEditor.TextScale = preferences.TextScale / 100f * preferences.UiFontSize / 24f;
                lightingEditor.DrawWorkspace(uiCanvas, uiTheme, bounds.Width, bounds.Height);
            }
        }
        if (lightingEditor is null && world?.LightingUnavailableReason is { } unavailable)
        {
            uiCanvas.Text(FormatAuthored("lighting.host.renderer-unavailable", "Field lighting unavailable: {0}", unavailable), 16, new(bounds.X + 12, bounds.Bottom - 58, bounds.Width - 24, 26), new UiColor(255, 199, 118));
        }
        else if (lightingEditor is null && lightingAuthoringEnabled && lightingPreviewError is not null)
        {
            uiCanvas.Text(lightingPreviewError, 16, new(bounds.X + 12, bounds.Bottom - 58, bounds.Width - 24, 26), new UiColor(255, 199, 118));
        }
    }
}
