using Memoria.FF8.Platform;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private UiElement BuildPlayerSettingsWorkspace()
    {
        IReadOnlyList<MenuEntry> entries = Entries;
        var content = SettingsStack("settings-content-items");
        var categories = PlayerSettingsCategories();
        MenuEntry? selected = SelectedEntry;
        bool start = ScreenId == "new-game-options";
        string title = start
            ? IsNewGamePlusSetup ? NgText("title", "New Game+") : SettingsText("new-game", "New Game")
            : ScreenId == "config" ? SettingsText("title", "Settings") : PlayerSettingsTitle(ScreenId);
        string parent = PlayerSettingsCategory();
        string breadcrumb = ScreenId == parent || start ? title : FormatSystemText("settings.workspace.breadcrumb", "{0}  ›  {1}", PlayerSettingsTitle(parent), title);
        if (!start && ScreenId != "config")
        {
            breadcrumb = FormatSystemText("settings.workspace.breadcrumb", "{0}  ›  {1}", SettingsText("title", "Settings"), breadcrumb);
        }
        if (IsControlsBindingList)
        {
            content.Children.Add(BuildPlayerBindingTabs());
        }
        foreach (var group in entries.Select((entry, index) => (entry, index)).Where(item => !start || item.entry.Id != "begin").GroupBy(item => PlayerSettingGroup(item.entry.Id)))
        {
            var rows = SettingsStack("settings-group-" + group.Key);
            if (group.Key.Length > 0)
            {
                rows.Children.Add(Label(PlayerSettingGroupLabel(group.Key), 17, UiTextFlow.Wrap));
            }
            foreach ((MenuEntry entry, int index) in group)
            {
                if (IsControlsBindingList && entry.Id is "device" or "group")
                {
                    continue;
                }
                rows.Children.Add(BuildPlayerSettingsRow(entry, index));
            }
            content.Children.Add(rows);
        }

        string? scope = selected is null ? null : PlayerSettingsScope(selected.Id);
        string? summary = selected?.Help ?? CurrentScreen.Help;
        if (!string.IsNullOrEmpty(Message) && summary != Message)
        {
            summary = summary + "\n" + Message;
        }
        if (selected is { DisabledReason: { } disabled } && summary != disabled)
        {
            summary = summary + "\n" + disabled;
        }
        if (selected is { Id: "Graphics backend" } || ScreenId == "config-graphics-api")
        {
            summary = summary + "\n" + FormatSystemText("settings.graphics.active-api", "Current graphics API: {0}", GraphicsHostReadiness.Backend);
            if (ScreenId == "config-graphics-api")
            {
                string next = LocalizeSettingValue("Graphics backend", ConfigValue("Graphics backend"));
                summary += "\n" + FormatSystemText("settings.graphics.next-api", "Graphics API on next launch: {0}", next);
            }
        }
        if (ScreenId == "config-controller-settings" && selected?.Id == "presentation")
        {
            summary += "\n" + FormatSystemText("settings.controls.active-labels", "Active labels: {0}", ControllerPresentationLabel(CurrentControllerPresentation));
        }
        List<SettingsAction> actions = [];
        UiElement? preview = selected is null ? null : BuildOptionPreview(selected.Id, actions);
        if (IsControlsBindingList && selected?.Action is { Kind: "controls-select" } binding)
        {
            var action = BindingSettingsAction(binding);
            actions.Add(action);
            preview = SettingsCommand("settings-preview-binding-options", action.Label, action.Invoke);
        }
        settingsActions = actions;
        if (ScreenId == "ff7-enemy-integration")
        {
            summary = string.Join("\n", CurrentScreen.Details(this));
        }
        bool landing = ScreenId == "config";
        UiElement inspector = BuildSettingsInspector(landing ? "" : selected?.Label ?? title, summary, scope, preview);
        UiElement navigation = landing ? new UiElement { Visible = false } : BuildPlayerSettingsNavigation(categories);
        return BuildSettingsWorkspace(navigation, BuildSettingsPaneScroll("content", content), inspector,
            start ? BuildSettingsFooter(entries.LastOrDefault()) : null, breadcrumb);
    }

    private UiElement BuildPlayerSettingsRow(MenuEntry entry, int index)
    {
        if (entry.Id == TitleMusicScreen)
        {
            return BuildSettingsActionRow(entry, index, CurrentTitleMusicLabel() + " ›");
        }
        if (ScreenId == TitleMusicScreen)
        {
            string current = entry.Id == TitleMusicSelection ? SystemText("settings.title-music.selected", "Selected") : "";
            return BuildSettingsActionRow(entry, index, current);
        }
        if (ScreenId == "config-graphics-api" && entry.Action?.Value == GraphicsHostReadiness.Backend)
        {
            return BuildSettingsActionRow(entry, index, labelColor: new UiColor(139, 226, 151));
        }
        if (IsControlsBindingList && entry.Action is { Kind: "controls-duel" } duel)
        {
            ControlAction button = Enum.Parse<ControlAction>(duel.SubjectId);
            ControlAction source = CurrentControls.DuelSource(button, _controlsDevice);
            return BuildSettingsActionRow(entry, index, ControlsBindingText(source, _controlsDevice), labelColor: button == _duelSwapFrom ? new UiColor(255, 255, 123) : null);
        }
        if (IsControlsBindingList && entry.Action is { Kind: "controls-select" } binding && Enum.TryParse(entry.Id, out ControlAction action))
        {
            return BuildSettingsActionRow(entry, index, ControlsBindingText(action, _controlsDevice) + " ›", () => OpenBindingOptions(binding));
        }
        if (ScreenId == WorldCameraScreen)
        {
            return BuildWorldCameraSettingsRow(entry, index);
        }
        if (ScreenId == "config-controller-settings" && entry.Action is { Kind: "controls-setting" })
        {
            return BuildGamepadSettingsRow(entry, index);
        }
        return BuildConfigRow(entry, index);
    }

    private UiElement BuildPlayerBindingTabs()
    {
        var tabs = new UiGrid { Gap = 4 };
        tabs.RowDefinitions.Add(UiGridLength.Auto);
        tabs.RowDefinitions.Add(UiGridLength.Auto);
        tabs.ColumnDefinitions.Add(UiGridLength.Star());
        tabs.ColumnDefinitions.Add(UiGridLength.Star());

        for (int index = 0; index < 2; index++)
        {
            ControlDevice device = index == 0 ? ControlDevice.Keyboard : ControlDevice.Controller;
            bool active = device == _controlsDevice;
            string label = device == ControlDevice.Keyboard ? SystemText("controls.device.keyboard", "Keyboard") : SystemText("controls.device.controller", "Controller");
            Place(tabs, new SettingsSectionRow(active)
            {
                Id = active ? "device" : "binding-device-" + device,
                Text = label,
                FontSize = 17 * TextScale,
                TextInset = 18 * TextScale,
                FocusChanged = focused => SelectConfigRow(focused, 0),
                Click = () =>
                {
                    if (!active)
                    {
                        Execute(new("controls-switch-device"));
                    }
                }
            }, 0, index);
        }

        var groups = new UiChoiceRow
        {
            Id = "group",
            Text = SystemText("settings.controls.group", "Binding group"),
            Items = Enumerable.Range(0, ControlsGroupCount).Select(ControlsGroupLabel).ToArray(),
            SelectedIndex = _controlsGroup,
            ContentMeasured = true,
            FontSize = 17 * TextScale,
            TextInset = 18 * TextScale,
            FocusChanged = focused => SelectConfigRow(focused, 1),
            SelectionChanged = group =>
            {
                _duelSwapFrom = null;
                _controlsGroup = group;
                _selections[ScreenId] = 1;
                RememberSettingsEntry(1);
                _view = null;
            }
        };
        Place(tabs, groups, 1, 0, 1, 2);
        return tabs;
    }

    private UiElement BuildGamepadSettingsRow(MenuEntry entry, int index)
    {
        ControllerSettings controller = CurrentControls.Controller;
        string label = entry.Id switch
        {
            "vibration" => SystemText("settings.controls.vibration", "Vibration"),
            "vibration-intensity" => SystemText("settings.controls.vibration-intensity", "Vibration intensity"),
            "presentation" => SystemText("settings.controls.button-labels", "Button labels"),
            "left-deadzone" => SystemText("settings.controls.left-deadzone", "Left stick deadzone"),
            "right-deadzone" => SystemText("settings.controls.right-deadzone", "Right stick deadzone"),
            _ => SystemText("settings.controls.run-threshold", "Run threshold")
        };
        UiElement row;
        if (entry.Id == "vibration")
        {
            row = new UiToggleSettingRow
            {
                Text = label,
                Value = controller.VibrationEnabled,
                OnText = SystemText("ui.controllersettingsentries.value.on", "On"),
                OffText = SystemText("ui.controllersettingsentries.value.off", "Off"),
                ReadOnly = !entry.Enabled,
                FontSize = 21 * TextScale,
                ValueChanged = _ => Execute(entry.Action!)
            };
        }
        else if (entry.Id == "presentation")
        {
            var choices = Enum.GetValues<ControllerPresentation>();
            row = new UiChoiceRow
            {
                Text = label,
                Items = choices.Select(ControllerPresentationLabel).ToArray(),
                SelectedIndex = Array.IndexOf(choices, controller.Presentation),
                ReadOnly = !entry.Enabled,
                ContentMeasured = true,
                FontSize = 21 * TextScale,
                SelectionChanged = choice => WriteControls(() => CurrentControls.WithControllerSettings(controller.LeftStickDeadZone, controller.RightStickDeadZone, controller.WalkRunThreshold, choices[choice]))
            };
        }
        else
        {
            float value = entry.Id switch
            {
                "left-deadzone" => controller.LeftStickDeadZone * 100,
                "right-deadzone" => controller.RightStickDeadZone * 100,
                "vibration-intensity" => controller.VibrationIntensityPercent,
                _ => controller.WalkRunThreshold * 100
            };
            bool threshold = entry.Id == "run-threshold";
            bool vibrationIntensity = entry.Id == "vibration-intensity";
            row = new UiNumericSlider
            {
                Text = label,
                Max = vibrationIntensity ? 100 : threshold ? 95 : 50,
                Min = threshold ? 10 : 0,
                Step = 5,
                Value = value,
                ValueFormat = "0'%'",
                ContentMeasured = true,
                FontSize = 21 * TextScale,
                TrackHeight = 18 * TextScale,
                ReadOnly = !entry.Enabled,
                ValueChanged = amount => WriteControls(() => CurrentControls.WithControllerSettings(
                    entry.Id == "left-deadzone" ? amount / 100 : controller.LeftStickDeadZone,
                    entry.Id == "right-deadzone" ? amount / 100 : controller.RightStickDeadZone,
                    threshold ? amount / 100 : controller.WalkRunThreshold,
                    vibrationIntensityPercent: vibrationIntensity ? (int)MathF.Round(amount) : null))
            };
        }
        row.Id = entry.Id;
        row.FocusChanged = focused => SelectConfigRow(focused, index);
        return row;
    }

    private string? PlayerSettingsScope(string id)
    {
        if (id == "Graphics backend")
        {
            return SettingsText("scope.restart", "All saves · After restarting");
        }
        if (id == "Quick saves")
        {
            return SettingsText("scope.quick-saves", "All saves · After review and confirmation");
        }
        if (id == "Autosaves to keep")
        {
            return SettingsText("scope.autosave-retention", "All saves · Next autosave in each category");
        }
        SettingPlacement? placement = SettingsPlacement.All.FirstOrDefault(item => item.LegacyKey == id);
        if (placement is null)
        {
            return IsControlsScreen ? SettingsText("scope.all-saves", "All saves · Applies immediately") : null;
        }
        if (IsFixtureContext && ScreenId != "new-game-options")
        {
            return SettingsText("scope.fixture", "Fixture · Changes stay in this preview");
        }
        if (ScreenId == "new-game-options" || id == "Chocobo World" && IsSettingsTitle?.Invoke() == true)
        {
            return SettingsText("scope.next-playthrough", "Next playthrough · At Begin");
        }
        if (placement.Scope == "Global")
        {
            return SettingsText("scope.all-saves", "All saves · Applies immediately");
        }
        if (IsSettingsTitle?.Invoke() == true)
        {
            return placement.Scope == "Game / Title session" ? SettingsText("scope.title-session", "Title session · When loaded or started") : SettingsText("scope.new-games", "New playthrough defaults · At Begin");
        }
        return id switch
        {
            "Battle roster size" or "Additional enemies" => SettingsText("scope.next-battle", "Current playthrough · Next battle"),
            "Shared magic stock" or "Infinite magic" => SettingsText("scope.safe-magic-boundary", "Current playthrough · After review or at a safe boundary"),
            _ => SettingsText("scope.current", "Current playthrough · Saved with the game")
        };
    }

    private string PlayerSettingGroup(string id) => id switch
    {
        "Window mode" or "On focus loss" or "V-Sync" => "display",
        "Anti-aliasing" or "Texture filtering" or "Native field shadows" or "Field side bars" => "quality",
        "Show FPS" or "config-frame-limits" => "frame-rate",
        "Graphics backend" => "advanced",
        "Music volume" or "Effect volume" or "Voice volume" => "volume",
        "Cursor" or "Achievement progress" or "Enemy spell names" or "Scan hints" or "Turn order" or "Turn order position" or "Bestiary list" => "notifications",
        "config-text" => "advanced",
        "Battle roster size" or "Additional enemies" => "roster",
        "Difficulty" or "Battle ATB mode" or "Gunblade trigger" or "Limit once per turn" or "Selphie card Slots" or "Invincibility once per battle" or "Battle policy" or "Random encounters" => "battle-rules",
        "Draw once per spell" or "Shared magic stock" or "Infinite magic" or "GF Transformations" when ScreenId == "new-game-options" => "magic",
        "Weapon magazine required" or "Weapon upgrade order" or "Card Mod once" when ScreenId == "new-game-options" => "weapons",
        "Chocobo World" when ScreenId == "new-game-options" => "chocobo",
        "Quick saves" => "quick-saves",
        "Autosaves" or "Autosave on location entry" or "Autosaves to keep" or "Autosave interval" => "autosave",
        "Triple Triad width" or "Triple Triad height" or "Triple Triad blocked cells" or "Triple Triad hand size" => "board",
        "Triple Triad Random redraws" or "Triple Triad assistance" or "Triple Triad modified Same/Plus" or "Rare card markers" => "cards",
        _ => ""
    };

    private string PlayerSettingGroupLabel(string group) => group switch
    {
        "display" => SystemText("settings.group.display", "Display output"),
        "quality" => SystemText("settings.group.quality", "Image quality"),
        "frame-rate" => SystemText("settings.group.frame-rate", "Frame rate"),
        "advanced" => SystemText("settings.group.advanced", "Advanced"),
        "volume" => SystemText("settings.group.volume", "Volume"),
        "notifications" => SystemText("settings.group.notifications", "Hints & notifications"),
        "roster" => SystemText("settings.group.roster", "Battle lineup"),
        "battle-rules" => SystemText("settings.group.battle-rules", "Battle rules"),
        "magic" => SystemText("settings.group.magic", "Magic & Guardian Forces"),
        "weapons" => SystemText("settings.group.weapons", "Weapons and items"),
        "chocobo" => SystemText("settings.group.chocobo", "Chocobo World"),
        "quick-saves" => SystemText("settings.group.quick-saves", "Quick saves"),
        "autosave" => SystemText("settings.group.autosave", "Autosave"),
        "board" => SystemText("settings.group.board", "Board and hand"),
        "cards" => SystemText("settings.group.cards", "Rules and assistance"),
        _ => ""
    };
}
