using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal bool IsScene3DCanvasScreen => ScreenId is "field-scene-3d-edit" or "field-scene-3d-placement" or "field-scene-3d-modules";
    private bool IsResourceAuthoringMenu => IsScene3DCanvasScreen || ScreenId is "field-scene-3d" or "lighting-authoring" or "lighting-shortcuts";
    private bool IsDebugWorkspaceScreen => IsResourceAuthoringMenu || ScreenId is "debug-room" or "debug-session" or "debug-battle" or "debug-resources" or "debug-interface" or "debug-diagnostics";

    internal bool ConnectedDebugToolsOnly { get; init; }
    private Func<bool>? canSaveDebugSession;
    private Action? saveDebugSession;
    internal Func<MenuEntry>? DebugDialoguePresentation { get; init; }
    internal Func<MenuEntry>? DebugAutomation { get; init; }

    internal static bool DebugRoomShortcut(KeyboardInput keyboard, MenuController? menu)
    {
        return keyboard.DebugRoomRequested && menu?.IsCapturingControls != true && menu?.IsSettingsModalOpen != true && menu?.IsNamePrompt != true;
    }

    internal void OpenDebugRoom(bool demo = false)
    {
        if (IsOpen)
        {
            Push("debug-room");
        }
        else
        {
            Open("debug-room", demo);
        }
    }

    internal void DrawDebugRoom(IUiCanvas canvas, UiTheme theme, MenuPresentation presentation, int width, int height)
    {
        canvas.Fill(new(0, 0, width, height), new UiColor(0, 0, 0));
        Presentation = presentation;
        PrepareViewport(width, height);
        UiView view = BuildView();
        view.Resize(width, height);
        view.Draw(canvas, theme);
    }

    internal void ConnectDebugSessionSave(Func<bool> available, Action save)
    {
        canSaveDebugSession = available;
        saveDebugSession = save;
    }

    private MenuEntry DebugSaveEntry()
    {
        bool available = canSaveDebugSession?.Invoke() == true;
        return new("save", SystemText("debug.ff7.save", "Save"), SystemText("debug.ff7.save.help", "Save the current session where the game allows saving."), Action: new("debug-save"), Enabled: available)
        {
            DisabledReason = available ? null : SystemText("debug.ff7.save.unavailable", "Saving is unavailable here.")
        };
    }

    private MenuEntry[] DebugEntries(params (MenuEntry Entry, bool Connected)[] entries)
    {
        return entries.Where(entry => !ConnectedDebugToolsOnly || entry.Connected).Select(entry => entry.Entry).ToArray();
    }

    private MenuEntry[] OptionalDebugEntry(Func<MenuEntry>? entry) => entry is null ? [] : [entry()];

    internal IReadOnlyList<MenuEntry> DebugFamilies() => DebugEntries(
        (new("debug-session", SystemText("debug.family.session", "Session"), SystemText("debug.family.session.help", "Manage the current playthrough."), "debug-session"), saveDebugSession is not null || _writeName is not null || readGuardianResetVitals is not null),
        (new("debug-battle", SystemText("debug.family.battle", "Battle"), SystemText("debug.family.battle.help", "Configure encounters and open battle tools."), "debug-battle"), _writePreferences is not null || BattleDebugAvailable || BattleLoadoutEditorAvailable || GameplayTuningAvailable),
        (new("debug-resources", SystemText("debug.family.resources", "Scene and resources"), SystemText("debug.family.resources.help", "Inspect fields or edit resources and packages."), "debug-resources"), !ConnectedDebugToolsOnly || DebugResourceEntries().Count > 0),
        (new("debug-interface", SystemText("debug.family.interface", "Interface and translation"), SystemText("debug.family.interface.help", "Open tools for game presentation."), "debug-interface"), !ConnectedDebugToolsOnly || DebugInterfaceEntries().Count > 0),
        (new("debug-diagnostics", SystemText("debug.family.diagnostics", "Diagnostics"), SystemText("debug.family.diagnostics.help", "Open developer tools and controls."), "debug-diagnostics"), !ConnectedDebugToolsOnly || DebugDiagnosticEntries().Count > 0));

    internal MenuEntry DebugTraceEntry() => new("start-fps-trace", SystemText("debug.fps-trace.start", "Start FPS trace"), SystemText("debug.fps-trace.help", "Record frame timings. Press F2 to stop and prepare a GitHub report."), Action: new("start-fps-trace"), Enabled: PerformanceTraceAvailable);

    internal IReadOnlyList<MenuEntry> DebugRoomEntries() =>
    [
        .. DebugEntries((new("world-switch", worldSwitchLabel?.Invoke() ?? SystemText("debug.session.switch.ff7", "Switch world: FFVII"), WorldSwitchHelp, Action: new("switch-world"), Enabled: WorldSwitchAvailable), switchWorld is not null)),
        .. DebugFamilies(),
        .. DebugEntries((DebugTraceEntry(), PerformanceTraceAvailable)),
        .. InstantOutcomeEntries(),
        .. DebugEntries((new("quit", SystemText("ui.register.entry.label.quit", "Quit"), SystemText("debug.quit.help", "Return to the title screen."), "debug-quit", Enabled: ReturnToTitleAvailable), ReturnToTitleAvailable))
    ];

    internal IReadOnlyList<MenuEntry> DebugSessionEntries() =>
    [
        .. OptionalDebugEntry(saveDebugSession is null ? null : DebugSaveEntry),
        .. DebugEntries(
            (new("debug-names", SystemText("debug.session.names", "Names"), SystemText("ui.register.entry.help.edit.supported.names.in.the.current.game.save", "Edit supported names in the current game. Save normally to retain them."), "debug-names", Enabled: NamingAvailable), _writeName is not null),
            (GuardianForceResetEntry(), readGuardianResetVitals is not null))
    ];

    internal IReadOnlyList<MenuEntry> DebugResourceEntries() => DebugEntries(
        (new("scene-inspector", SystemText("debug.resources.field-inspector", "Current field inspector"), SystemText("debug.resources.field-inspector.help", "Inspect layers, objects and events. Overrides apply temporarily to the current field."), Action: new("open-scene-inspector"), Enabled: SceneInspectorAvailable), SceneInspectorAvailable),
        (new("textures", SystemText("textures.menu", "Textures"), SystemText("textures.menu.help", "Export scene, all or selected textures; import edited textures into a mod."), Action: new("open-textures"), Enabled: TexturesRequested is not null), TexturesRequested is not null),
        (new("model-browser", SystemText("ui.register.entry.label.models", "Models"), SystemText("ui.register.entry.help.search.preview.and.explicitly.import.or.export.models", "Search, preview and explicitly import or export models."), Action: new("open-model-browser"), Enabled: ModelBrowserRequested is not null), ModelBrowserRequested is not null),
        (new("field-scenes-3d", SystemText("scene3d.menu", "3D field scenes"), SystemText("scene3d.menu.help", "Export a native reference or import a Blender scene into a mod."), "field-scene-3d", Enabled: Scene3DAction is not null), Scene3DAction is not null),
        (new("field-lighting", SystemText("debug.resources.field-lighting", "Field lighting"), SystemText("lighting.edit.help", "Select a package and enable the current-scene editor hotkey."), "lighting-authoring", Enabled: lightingAuthoringAction is not null), lightingAuthoringAction is not null),
        (new("mods", SystemText("ui.register.entry.label.mods", "Mods"), SystemText("debug.mods.help", "Manage installed mods and open authoring tools."), "mods", Enabled: _screens.ContainsKey("mods")), _screens.ContainsKey("mods")));

    internal IReadOnlyList<MenuEntry> DebugInterfaceEntries() =>
    [
        .. OptionalDebugEntry(DebugDialoguePresentation),
        .. DebugEntries(
            (new("debug-gallery", SystemText("debug.interface.gallery", "Menu gallery"), SystemText("debug.interface.gallery.help", "Preview game menus with isolated sample data."), "debug-gallery"), !ConnectedDebugToolsOnly),
            (new("localization-workbench", SystemText("localization.workbench.title", "Localization"), SystemText("localization.workbench.help", "Translate visible text, review dialogue and edit font profiles."), "localization-workbench", Enabled: LocalizationWorkbenchAvailable), LocalizationWorkbenchAvailable))
    ];

    internal IReadOnlyList<MenuEntry> DebugDiagnosticEntries() =>
    [
        .. DebugEntries((DebugTraceEntry(), PerformanceTraceAvailable)),
        .. OptionalDebugEntry(DebugAutomation),
        .. DebugEntries(
            (new("debug-autoplay", SystemText("ui.register.entry.label.automation", "Automation"), SystemText("ui.register.entry.help.automatic.play.and.reproduction.replay", "Automatic play and reproduction replay."), "debug-autoplay", Enabled: AutoPlayAvailable), AutoPlayAvailable),
            (new("debug-shortcuts", SystemText("ui.register.entry.help.shortcuts", "Shortcuts"), SystemText("ui.register.entry.help.edit.only.developer.shortcuts", "Edit only developer shortcuts."), "debug-shortcuts"), _writeControls is not null))
    ];

    private UiElement BuildDebugWorkspacePage()
    {
        if (IsResourceAuthoringMenu)
        {
            return BuildResourceAuthoringMenu();
        }
        IReadOnlyList<MenuEntry> families = DebugFamilies();
        IReadOnlyList<MenuEntry> entries = Entries;
        bool root = ScreenId == "debug-room";
        UiStack navigation = SettingsStack("debug-sections");
        foreach (MenuEntry family in families)
        {
            UiActionSettingRow button = new()
            {
                Id = "settings-nav-" + family.Id,
                Text = family.Label,
                Value = family.Id == ScreenId ? "›" : "",
                FontSize = 17 * TextScale,
                TextInset = 12 * TextScale,
                ContentMeasured = true,
                Click = () => OpenDebugFamily(family.Id)
            };
            navigation.Children.Add(button);
        }

        UiStack rows = SettingsStack("debug-commands");
        for (int index = 0; index < entries.Count; index++)
        {
            MenuEntry entry = entries[index];
            if (ScreenId == "debug-battle" && entry.Id == "Battle policy" && index > 0)
            {
                rows.Children.Add(new UiLabel { Text = SystemText("debug.battle.encounter-rules", "Encounter rules"), FontSize = 23 * TextScale, TextFlow = UiTextFlow.Wrap });
            }
            rows.Children.Add(BuildDebugCommand(entry, index));
        }
        UiElement content = BuildSettingsPaneScroll("content", rows);
        MenuEntry? selected = SelectedEntry;
        string? scope = selected is null ? null : DebugApplicationScope(selected);
        string? branch = families.FirstOrDefault(entry => entry.Id == ScreenId)?.Label;
        string breadcrumb = branch is null ? SystemText("debug.room.title", "Debug Room") : FormatSystemText("debug.room.path", "Debug Room / {0}", branch);
        UiElement rail = BuildSettingsPaneScroll("navigation", navigation);
        rail.Visible = !root;
        UiElement? preview = selected?.Id == "world-switch" ? new UiLabel { Id = "world-switch-explanation", Text = selected.Help, FontSize = 17 * TextScale, TextFlow = UiTextFlow.Wrap } : null;
        return BuildSettingsWorkspace(rail, content, BuildSettingsInspector(selected?.Label ?? breadcrumb, preview is null ? selected?.Help : null, scope, preview), breadcrumb: breadcrumb, inspectorFraction: 0.31f);
    }

    private UiElement BuildResourceAuthoringMenu()
    {
        if (IsScene3DCanvasScreen)
        {
            return BuildScene3DWorkshop();
        }
        UiStack commands = SettingsStack("resource-authoring-commands");
        IReadOnlyList<MenuEntry> entries = Entries;
        for (int index = 0; index < entries.Count; index++)
        {
            commands.Children.Add(BuildDebugCommand(entries[index], index));
        }
        MenuEntry? selected = SelectedEntry;
        UiStack state = SettingsStack("resource-authoring-state");
        foreach (string line in CurrentScreen.Details(this).Where(line => !string.IsNullOrWhiteSpace(line)))
        {
            state.Children.Add(Label(line, 16, UiTextFlow.Wrap));
        }
        UiElement details = BuildSettingsInspector(selected?.Label ?? CurrentScreen.Title, selected?.Help ?? CurrentScreen.Help, selected?.DisabledReason, state);
        return BuildSettingsWorkspace(new UiElement { Visible = false }, BuildSettingsPaneScroll("content", commands), details, breadcrumb: CurrentScreen.Title);
    }

    private UiSettingRow BuildDebugCommand(MenuEntry entry, int index)
    {
        UiSettingRow row = entry.Id switch
        {
            "Battle policy" => new UiChoiceRow
            {
                Text = SystemText("debug.battle.encounter-policy", "Encounter execution"),
                Items = [SystemText("debug.ff7.battle.full", "Full combat"), SystemText("ui.hostsettingsentries.entry.label.automatic.victory", "Automatic victory")],
                SelectedIndex = HostSettingValue(entry.Id) == "Instant victory" ? 1 : 0,
                SelectionChanged = selected => WriteEncounterSetting(entry.Id, selected == 1 ? "Instant victory" : "Full combat")
            },
            "Battle Assist" => new UiChoiceRow
            {
                Text = SystemText("debug.battle.assist", "Battle Assist"),
                Items = [BattleAssistLabel(BattleAssistMode.Off), BattleAssistLabel(BattleAssistMode.ImmortalPhoenix), BattleAssistLabel(BattleAssistMode.Remastered)],
                SelectedIndex = (int)FontPreferences.BattleAssist,
                SelectionChanged = selected => WriteEncounterSetting(entry.Id, ((BattleAssistMode)selected).ToString())
            },
            "Random encounters" => new UiToggleSettingRow
            {
                Text = SystemText("debug.battle.random-encounters", "Random encounters"),
                Value = HostSettingValue(entry.Id) == "On",
                OnText = SystemText("debug.addactor.value.on", "On"),
                OffText = SystemText("debug.addactor.value.off", "Off"),
                ValueChanged = enabled => WriteEncounterSetting(entry.Id, enabled ? "On" : "Off")
            },
            _ => new UiActionSettingRow { Text = entry.Label, Value = entry.Destination is null ? "" : "›", LabelWidthRatio = entry.Destination is null ? 1 : 0.92f, Click = () => Activate(index) }
        };
        row.Id = entry.Id;
        row.FontSize = 18 * TextScale;
        row.ContentMeasured = true;
        row.LabelLocked = !entry.Enabled;
        row.Enabled = entry.Enabled || row is UiActionSettingRow;
        row.FocusChanged = focused => SelectConfigRow(focused, index);
        return row;

        void WriteEncounterSetting(string setting, string value)
        {
            SelectConfigRow(true, index);
            Execute(new("host-config", setting, Value: value));
            _view = null;
        }
    }

    private string BattleAssistLabel(BattleAssistMode mode) => mode switch
    {
        BattleAssistMode.Off => SystemText("debug.addactor.value.off", "Off"),
        BattleAssistMode.ImmortalPhoenix => SystemText("debug.battle.assist.phoenix", "Immortal Phoenix"),
        BattleAssistMode.Remastered => SystemText("debug.battle.assist.remastered", "Remastered"),
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    private void OpenDebugFamily(string familyId)
    {
        if (ScreenId == familyId)
        {
            return;
        }
        if (ScreenId != "debug-room")
        {
            if (_history.TryPeek(out string? parent) && parent == "debug-room")
            {
                Back();
            }
            else
            {
                Push("debug-room");
            }
        }
        SelectEntry("debug-room", familyId);
        Activate(SelectedIndex);
    }

    private string? DebugApplicationScope(MenuEntry entry)
    {
        if (!entry.Enabled)
        {
            return entry.DisabledReason ?? SystemText("debug.scope.unavailable", "Unavailable in this scene.");
        }
        return entry.Id switch
        {
            "debug-names" or GuardianForceResetScreen or "gameplay-rules" or "weapons-limits" => SystemText("debug.scope.game", "Current game. Save normally to keep changes."),
            "Battle Assist" when IsSettingsTitle?.Invoke() != true => SystemText("debug.battle.assist.scope", "Applies from the next battle. Save normally to keep changes."),
            "Battle policy" or "Random encounters" or "Battle Assist" => IsSettingsTitle?.Invoke() == true
                ? SystemText("debug.scope.encounters.title", "Used for a new game.")
                : SystemText("debug.scope.encounters.session", "Current game. Save normally to keep changes."),
            "battle-laboratory" => SystemText("debug.scope.scenario", "Isolated scenario. Start explicitly to launch the draft."),
            "scene-inspector" => SystemText("debug.scope.field", "Current field. Overrides are temporary."),
            "textures" or "model-browser" or "field-scenes-3d" or "field-lighting" or "localization-workbench" => SystemText("debug.scope.package", "Authoring changes apply when you write to the selected package."),
            "debug-gallery" => SystemText("debug.scope.gallery", "Sample data. Edits apply only inside the gallery."),
            "debug-shortcuts" => SystemText("debug.scope.profile", "Developer bindings in this control profile."),
            "start-fps-trace" => SystemText("debug.scope.trace", "The report is prepared locally when you stop recording."),
            _ => null
        };
    }
}
