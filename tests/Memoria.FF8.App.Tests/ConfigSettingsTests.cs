using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class ConfigSettingsTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BattleMenuTimingUsesItsOwnSavedOwnerAndObeysAForcedWaitRule(bool forced)
    {
        MenuData data = new() { BattleWaitForced = forced };
        data.Settings["ATB"] = forced ? "Wait" : "Active";
        data.SupportedActions.Add("config:ATB");
        List<MenuAction> actions = [];
        MenuController controller = new(() => data, actions.Add);
        controller.Open("config-combat");
        MenuEntry timing = Assert.Single(controller.Entries, entry => entry.Id == "ATB");
        Assert.Equal(!forced, timing.Enabled);
        Assert.DoesNotContain(controller.Entries, entry => entry.Id == "Battle ATB mode");
        controller.Navigate(MenuInput.Right);
        if (forced)
        {
            Assert.Empty(actions);
            Assert.Contains("require Wait", timing.DisabledReason);
        }
        else
        {
            Assert.Equal(new MenuAction("config", "ATB", Value: "Wait"), Assert.Single(actions));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TextureFilteringDefaultsOffAndPersistsAcrossSaves(bool activeGame)
    {
        const string setting = "Texture filtering";
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            Assert.False(UiPreferences.Load(path).Graphics.TextureFiltering);
            File.WriteAllText(path, """{"Graphics":{"MsaaSamples":4}}""");
            UiPreferences legacy = UiPreferences.Load(path);
            Assert.False(legacy.Graphics.TextureFiltering);
            Assert.Throws<ArgumentException>(() => legacy.WithSetting(setting, "Linear"));
            legacy.WithInstallationSetting(setting, "On", activeGame).Save(path);
            UiPreferences enabled = UiPreferences.Load(path);
            Assert.True(enabled.Graphics.TextureFiltering);
            Assert.Equal(4, enabled.Graphics.MsaaSamples);
            enabled.WithInstallationSetting(setting, "Off", activeGame).Save(path);
            Assert.False(UiPreferences.Load(path).Graphics.TextureFiltering);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BattleHpGaugesAndHighlightsPersistWithVectorAndGaugeDependencies(bool activeGame)
    {
        const string gauges = "Battle HP gauges";
        const string highlight = "Highlight HP changes";
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            UiPreferences defaults = UiPreferences.Load(path);
            Assert.False(defaults.ShowBattleHpGauges);
            Assert.False(defaults.HighlightBattleHpChanges);
            File.WriteAllText(path, """{"MusicVolume":75}""");
            UiPreferences preferences = UiPreferences.Load(path);
            Assert.False(preferences.ShowBattleHpGauges);
            Assert.False(preferences.HighlightBattleHpChanges);

            MenuData data = new();
            MenuController menu = new(() => data, action =>
            {
                preferences = preferences.WithInstallationSetting(action.SubjectId, action.Value, activeGame);
                preferences.Save(path);
                data.Settings[action.SubjectId] = action.Value;
            });
            menu.ConnectPreferences(() => preferences);
            menu.PopulateHostSettingValues(data, [gauges, highlight, "UI presentation"]);
            menu.Open("config-interface");
            UiToggleSettingRow Toggle(string id) => Assert.Single(Descendants(menu.BuildView().Root).OfType<UiToggleSettingRow>(), row => row.Id == id);
            void SetPresentation(MenuPresentation presentation)
            {
                menu.Execute(new MenuAction("config", "UI presentation", Value: presentation.ToString()));
                menu.Presentation = preferences.MenuPresentation;
            }

            Assert.False(Toggle(gauges).ReadOnly);
            Assert.True(Toggle(highlight).ReadOnly);
            Assert.False(Toggle(highlight).Key(UiKey.Confirm));
            Assert.Contains("Turn on Battle HP gauges", menu.Entries.Single(entry => entry.Id == highlight).DisabledReason);
            Assert.True(Toggle(gauges).Key(UiKey.Confirm));
            Assert.False(Toggle(highlight).ReadOnly);
            Assert.True(Toggle(highlight).Key(UiKey.Confirm));
            UiPreferences enabled = UiPreferences.Load(path);
            Assert.True(enabled.ShowBattleHpGauges);
            Assert.True(enabled.HighlightBattleHpChanges);

            SetPresentation(MenuPresentation.Classic);
            Assert.True(Toggle(gauges).ReadOnly);
            Assert.True(Toggle(highlight).ReadOnly);
            Assert.Contains("Choose the Vector interface style", menu.Entries.Single(entry => entry.Id == gauges).DisabledReason);
            SetPresentation(MenuPresentation.Vector);
            Assert.False(Toggle(gauges).ReadOnly);
            Assert.True(Toggle(highlight).Value);

            Assert.True(Toggle(gauges).Key(UiKey.Confirm));
            Assert.True(Toggle(highlight).ReadOnly);
            UiPreferences disabled = UiPreferences.Load(path);
            Assert.False(disabled.ShowBattleHpGauges);
            Assert.True(disabled.HighlightBattleHpChanges);
            Assert.True(Toggle(gauges).Key(UiKey.Confirm));
            Assert.True(Toggle(highlight).Value);
            Assert.False(Toggle(highlight).ReadOnly);
            Assert.True(Toggle(highlight).Key(UiKey.Confirm));
            Assert.False(UiPreferences.Load(path).HighlightBattleHpChanges);
            Assert.Equal(75, preferences.MusicVolume);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Scan_hints_default_to_targets_and_every_menu_choice_persists(bool activeGame)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            Assert.Equal(BattleScanHintMode.Targets, UiPreferences.Load(path).BattleScanHints);
            File.WriteAllText(path, """{"MusicVolume":75}""");
            UiPreferences preferences = UiPreferences.Load(path);
            Assert.Equal(BattleScanHintMode.Targets, preferences.BattleScanHints);
            MenuData data = new();
            MenuController menu = new(() => data, action =>
            {
                preferences = preferences.WithInstallationSetting(action.SubjectId, action.Value, activeGame);
                preferences.Save(path);
                data.Settings[action.SubjectId] = action.Value;
            });
            menu.ConnectPreferences(() => preferences);
            menu.PopulateHostSettingValues(data, ["Scan hints"]);
            var translations = SystemTextCatalog.Defaults.Where(pair => pair.Key.StartsWith("setting.scan-hints", StringComparison.Ordinal)).ToDictionary(pair => SystemTextCatalog.Key(pair.Key), pair => "Translated " + pair.Value);
            menu.ConnectLocalizationText((key, fallback) => translations.GetValueOrDefault(key, fallback));
            menu.Open("config-interface");
            MenuSetting setting = Assert.Single(MenuSettings.Definitions, item => item.Id == "Scan hints");
            MenuEntry entry = Assert.Single(menu.Entries, item => item.Id == setting.Id);
            Assert.Equal("Translated Scan hints", entry.Label);
            Assert.Equal("Translated " + setting.Description, entry.Help);
            UiChoiceRow row = Assert.Single(Descendants(menu.BuildView().Root).OfType<UiChoiceRow>(), item => item.Id == setting.Id);
            Assert.Equal(["Translated Off", "Translated Targets", "Translated Full"], row.Items);
            Assert.Equal(1, row.SelectedIndex);
            foreach (BattleScanHintMode expected in new[] { BattleScanHintMode.Full, BattleScanHintMode.Off, BattleScanHintMode.Targets })
            {
                menu.Execute(menu.Entries.Single(item => item.Id == setting.Id).Action!);
                UiPreferences saved = UiPreferences.Load(path);
                Assert.Equal(expected, saved.BattleScanHints);
                Assert.Equal(75, saved.MusicVolume);
            }
            Assert.Throws<ArgumentException>(() => preferences.WithSetting(setting.Id, "Unknown"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Window_size_uses_defaults_config_or_explicit_launch_resolution()
    {
        Assert.Equal((1024, 768), new UiPreferences().WindowSize(Memoria.FF8.Runtime.LaunchOptions.Parse([])));
        UiPreferences preferences = new() { WindowWidth = 1280, WindowHeight = 960 };
        Assert.Equal((1280, 960), preferences.WindowSize(Memoria.FF8.Runtime.LaunchOptions.Parse([])));
        Assert.Equal((1024, 768), preferences.WindowSize(Memoria.FF8.Runtime.LaunchOptions.Parse(["--resolution", "1024x768"])));
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            preferences.Save(path);
            Assert.Equal(preferences, UiPreferences.Load(path));
            Assert.Throws<InvalidDataException>(() => (preferences with { WindowWidth = 0 }).Save(path));
            Assert.Throws<InvalidDataException>(() => (preferences with { WindowHeight = -1 }).Save(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Live_config_exposes_supported_settings_and_global_control_editors()
    {
        MenuData data = new();
        data.Settings["Cursor"] = "Initial";
        data.Settings["Music volume"] = "75%";
        data.SupportedActions.UnionWith(["config:Cursor", "config:Music volume"]);
        List<MenuAction> applied = [];
        MenuController controller = new(() => data, applied.Add);
        controller.Open("config");
        Assert.Equal(["config-graphics", "config-audio", "config-controls", "config-interface", "config-gameplay", "config-saves", "config-triple-triad", "config-mods"], controller.Entries.Select(entry => entry.Id));
        controller.Open("config-interface");
        Assert.Contains(controller.Entries, entry => entry.Id == "Cursor");
        UiView view = controller.BuildView();
        UiToggleSettingRow choice = Assert.Single(Descendants(view.Root).OfType<UiToggleSettingRow>());
        view.Pointer(choice.ValueBounds.Right - 5, choice.Bounds.Y + choice.Bounds.Height / 2, true);
        Assert.Equal("Memory", Assert.Single(applied).Value);
        controller.Open("config-controls");
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal("config-keyboard", controller.ScreenId);
    }

    [Fact]
    public void Graphics_menu_exposes_anti_aliasing_choices_and_keeps_navigation_in_settings()
    {
        MenuController controller = new();
        controller.Open("config", demo: true);
        Assert.Equal("config-graphics", controller.SelectedEntry!.Id);
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal("config-graphics", controller.ScreenId);
        Assert.Equal("Window mode", controller.Entries[0].Id);
        controller.SelectEntry("config-graphics", "Anti-aliasing");
        Assert.Equal("MSAA 8x", controller.Data.Settings["Anti-aliasing"]);
        UiView view = controller.BuildView();
        UiChoiceRow choice = Assert.Single(Descendants(view.Root).OfType<UiChoiceRow>(), row => row.Id == "Anti-aliasing");
        Assert.Equal(["Off", "MSAA 2x", "MSAA 4x", "MSAA 8x"], choice.Items);
        Assert.Equal(3, choice.SelectedIndex);
        controller.Navigate(MenuInput.Left);
        Assert.Equal("MSAA 4x", controller.Data.Settings["Anti-aliasing"]);
        controller.Navigate(MenuInput.Right);
        Assert.Equal("MSAA 8x", controller.Data.Settings["Anti-aliasing"]);
        controller.Open("config-display", demo: true);
        Assert.DoesNotContain(controller.Entries, entry => entry.Id == "Anti-aliasing");
    }

    [Fact]
    public void Compact_drawers_close_back_to_the_selected_setting_without_changing_it()
    {
        MenuController controller = new();
        controller.Open("config-interface", demo: true);
        controller.Execute(new("config", "UI font size", Value: "48"));
        controller.Execute(new("config", "Text scale", Value: "150%"));
        controller.SelectEntry("config-interface", "Text scale");
        UiView view = controller.BuildView();
        UiSettingsWorkspace workspace = Assert.Single(Descendants(view.Root).OfType<UiSettingsWorkspace>());
        Assert.True(workspace.CompactNavigation);
        Assert.True(workspace.CompactInspector);
        Assert.Equal("Text scale", view.FocusedElement?.Id);

        controller.Navigate(MenuInput.FocusRight);
        Assert.True(workspace.InspectorOpen);
        Assert.Contains("inspector", view.FocusedElement?.Id);
        controller.Navigate(MenuInput.Cancel);
        Assert.False(workspace.InspectorOpen);
        Assert.Equal("Text scale", view.FocusedElement?.Id);

        controller.Navigate(MenuInput.Tab);
        Assert.True(workspace.NavigationOpen);
        Assert.StartsWith("settings-nav-", view.FocusedElement?.Id);
        controller.Back();
        Assert.False(workspace.NavigationOpen);
        Assert.Equal("Text scale", view.FocusedElement?.Id);
        Assert.Equal("150%", controller.Data.Settings["Text scale"]);
    }

    [Fact]
    public void Controller_focus_activates_the_current_section_and_leaves_a_return_selection_at_150_percent()
    {
        MenuController controller = new();
        controller.Open("config", demo: true);
        controller.SelectEntry("config", "config-interface");
        controller.Navigate(MenuInput.Confirm);
        controller.SelectEntry("config-interface", "Text scale");
        controller.Execute(new("config", "Text scale", Value: "150%"));
        controller.PrepareViewport(1280, 720);
        UiView view = controller.BuildView();
        UiSettingsWorkspace workspace = Assert.Single(Descendants(view.Root).OfType<UiSettingsWorkspace>());
        Assert.True(workspace.CompactNavigation);
        Assert.False(workspace.CompactInspector);
        Assert.Equal("Text scale", view.FocusedElement?.Id);

        controller.Navigate(MenuInput.FocusLeft);
        Assert.Equal("settings-nav-config-interface", view.FocusedElement?.Id);
        controller.Navigate(MenuInput.Down);
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal("config-gameplay", controller.ScreenId);
        controller.Navigate(MenuInput.Cancel);
        Assert.Equal("config", controller.ScreenId);
        Assert.Equal("config-gameplay", controller.BuildView().FocusedElement?.Id);
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1920, 810)]
    public void Settings_landing_has_only_one_selectable_list_of_sections(int width, int height)
    {
        MenuController controller = new();
        controller.Open("config", demo: true);
        controller.PrepareViewport(width, height);
        UiSettingsWorkspace workspace = Assert.Single(Descendants(controller.BuildView().Root).OfType<UiSettingsWorkspace>());
        Assert.False(workspace.Navigation.Visible);
        Assert.False(Assert.Single(Descendants(workspace.Header), element => element.Id == "settings-sections").Visible);
        Assert.Equal(controller.Entries.Select(entry => entry.Id), Descendants(workspace.Content).OfType<UiActionSettingRow>().Select(row => row.Id));
        Assert.DoesNotContain(Descendants(workspace.Inspector).OfType<UiLabel>(), label => controller.Entries.Any(entry => entry.Label == label.Text));
    }

    [Theory]
    [InlineData("ja")]
    [InlineData("ru")]
    [InlineData("it")]
    [InlineData("es")]
    public void Graphics_samples_keep_their_technical_names_in_each_locale(string language)
    {
        MenuController controller = new();
        controller.ConnectLocalizationText((_, fallback) => fallback, () => language);
        controller.Open("config-graphics", demo: true);
        controller.SelectEntry("config-graphics", "Anti-aliasing");
        UiChoiceRow samples = Assert.IsType<UiChoiceRow>(controller.BuildView().FocusedElement);
        Assert.Equal(new[] { "MSAA 2x", "MSAA 4x", "MSAA 8x" }, samples.Items.Skip(1));
    }

    [Fact]
    public void Volume_keyboard_and_pointer_share_increasing_clamped_numeric_scale()
    {
        MenuController controller = new();
        controller.Open("config-audio", demo: true);
        int index = controller.Entries.ToList().FindIndex(entry => entry.Id == "Music volume");
        for (int step = 0; step < index; step++)
        {
            controller.Navigate(MenuInput.Down);
        }
        controller.Navigate(MenuInput.Right);
        Assert.Equal("100%", controller.Data.Settings["Music volume"]);
        controller.Navigate(MenuInput.Left);
        Assert.Equal("99%", controller.Data.Settings["Music volume"]);
        for (int step = 0; step < 100; step++)
        {
            controller.Navigate(MenuInput.Left);
        }
        Assert.Equal("0%", controller.Data.Settings["Music volume"]);
        UiView view = controller.BuildView();
        UiNumericSlider slider = Descendants(view.Root).OfType<UiNumericSlider>().Single(row => row.Id == "Music volume");
        Assert.Equal("0'%'", slider.ValueFormat);
        view.Pointer(slider.ValueBounds.X + 5, slider.Bounds.Y + slider.Bounds.Height / 2, true);
        Assert.Equal(index, controller.SelectedIndex);
        int afterPointer = int.Parse(controller.Data.Settings["Music volume"].TrimEnd('%'));
        controller.Navigate(MenuInput.Right);
        Assert.Equal((afterPointer + 1) + "%", controller.Data.Settings["Music volume"]);
    }

    [Theory]
    [InlineData("100%", 640, 448)]
    [InlineData("150%", 1920, 1080)]
    public void Measured_rows_stay_inside_the_workspace_at_supported_text_scales(string scale, int width, int height)
    {
        MenuController controller = new();
        controller.Open("config-text", demo: true);
        controller.Data.Settings["Text scale"] = scale;
        controller.PrepareViewport(width, height);
        foreach (MenuEntry entry in controller.Entries.Where(entry => entry.Enabled))
        {
            controller.SelectEntry("config-text", entry.Id);
            UiView view = controller.BuildView();
            UiElement row = Assert.IsAssignableFrom<UiElement>(view.FocusedElement);
            Assert.Equal(entry.Id, row.Id);
            Assert.False(row.Bounds.IsEmpty);
            if (row is UiSettingRow setting)
            {
                Assert.True(setting.Bounds.Height >= setting.FontSize);
                Assert.True(setting.ValueBounds.Right <= setting.Bounds.Right);
            }
        }
        Assert.Contains(controller.Entries, entry => entry.Id == "Dialogue font size");
        Assert.DoesNotContain(controller.Entries, entry => entry.Id == "Field message");
    }

    [Fact]
    public void New_game_offers_atb_and_card_markers_and_only_starts_on_begin()
    {
        MenuData data = new();
        data.Settings["Battle ATB mode"] = "Classic";
        data.Settings["Rare card markers"] = "On";
        data.SupportedActions.UnionWith(["config:Battle ATB mode", "config:Rare card markers", "new-game-start"]);
        List<MenuAction> actions = [];
        MenuController controller = new(() => data, actions.Add);
        controller.Open("new-game-options");
        Assert.Equal(["Battle ATB mode", "Rare card markers", "begin"], controller.Entries.Select(entry => entry.Id));
        controller.Navigate(MenuInput.Right);
        Assert.Equal("Turn Based", Assert.Single(actions).Value);
        controller.Navigate(MenuInput.Down);
        Assert.Contains("Triple Triad", controller.SelectedEntry!.Help);
        controller.Navigate(MenuInput.Right);
        Assert.Equal("Rare card markers", actions.Last().SubjectId);
        Assert.Equal("Off", actions.Last().Value);
        Assert.DoesNotContain(actions, action => action.Kind == "new-game-start");
        controller.Navigate(MenuInput.Down);
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal(2, controller.SelectedIndex);
        Assert.Equal("new-game-start", actions.Last().Kind);
    }

    [Theory]
    [InlineData("100%", 640, 448)]
    [InlineData("150%", 1920, 1080)]
    public void New_game_pages_keep_every_setting_and_begin_accessible(string scale, int width, int height)
    {
        MenuController controller = new();
        controller.Open("new-game-options", demo: true);
        controller.Data.Settings["Text scale"] = scale;
        controller.PrepareViewport(width, height);
        HashSet<string> seen = [];
        for (int index = 0; index < controller.Entries.Count; index++)
        {
            UiView view = controller.BuildView();
            UiSettingsWorkspace workspace = Assert.Single(Descendants(view.Root).OfType<UiSettingsWorkspace>());
            UiElement selected = Assert.IsAssignableFrom<UiElement>(view.FocusedElement);
            Assert.Equal(controller.SelectedEntry!.Id, selected.Id);
            Assert.True(seen.Add(selected.Id!));
            UiElement pane = selected.Id == "begin" ? workspace.Footer : workspace.Content;
            Assert.True(selected.Bounds.Y >= pane.Bounds.Y - 0.01f);
            Assert.True(selected.Bounds.Bottom <= pane.Bounds.Bottom + 0.01f);
            controller.Navigate(MenuInput.Down);
        }
        Assert.Equal(NewGameSettings.Ids.Append("begin").Order(), seen.Order());
    }

    [Fact]
    public void Display_preferences_round_trip_and_reject_invalid_limits()
    {
        UiPreferences preferences = new UiPreferences().WithSetting("V-Sync", "Off").WithSetting("Battle FPS", "60").WithSetting("Field FPS", "60").WithSetting("World FPS", "30").WithSetting("Menu FPS", "Unlimited");
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            preferences.Save(path);
            Assert.Equal(preferences, UiPreferences.Load(path));
            Assert.False(preferences.VSync);
            Assert.Equal(0, preferences.MenuFps);
            Assert.Equal(30, preferences.WorldFps);
            Assert.Equal(60, preferences.FieldFps);
            Assert.Equal(30, preferences.WithSetting("Field FPS", "30").FieldFps);
            Assert.Equal(120, preferences.WithSetting("World FPS", "120").WorldFps);
            Assert.Throws<ArgumentException>(() => preferences.WithSetting("Battle FPS", "55"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Existing_preferences_without_world_limit_default_to_60_independently_of_fields()
    {
        Assert.Equal(60, new UiPreferences().WorldFps);
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(path, "{\"FieldFps\":30}");
            UiPreferences preferences = UiPreferences.Load(path);
            Assert.Equal(30, preferences.FieldFps);
            Assert.Equal(60, preferences.WorldFps);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(55)]
    [InlineData(90)]
    [InlineData(144)]
    [InlineData(240)]
    public void World_preferences_reject_unsupported_limits(int frameLimit)
    {
        UiPreferences preferences = new();
        Assert.Throws<ArgumentException>(() => preferences.WithSetting("World FPS", frameLimit.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            Assert.Throws<InvalidDataException>(() => (preferences with { WorldFps = frameLimit }).Save(path));
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(preferences with { WorldFps = frameLimit }));
            Assert.Throws<InvalidDataException>(() => UiPreferences.Load(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Display_menu_exposes_world_limit_with_supported_choices()
    {
        MenuSetting setting = Assert.Single(MenuSettings.Definitions, setting => setting.Id == "World FPS");
        Assert.Equal(["30", "60", "120"], setting.Values);
        Assert.Throws<ArgumentException>(() => new UiPreferences().WithSetting("World FPS", "Unlimited"));
        MenuData data = new();
        data.Settings["World FPS"] = "60";
        data.SupportedActions.Add("config:World FPS");
        List<MenuAction> applied = [];
        MenuController controller = new(() => data, applied.Add);
        controller.Open("config-display");
        Assert.Equal("World FPS", Assert.Single(controller.Entries).Id);
        controller.Navigate(MenuInput.Left);
        Assert.Equal("World FPS", Assert.Single(applied).SubjectId);
        Assert.Equal("30", applied[0].Value);
    }

    [Fact]
    public void In_game_changes_do_not_replace_installation_gameplay_defaults()
    {
        UiPreferences defaults = new();
        Assert.Equal(Memoria.FF8.Runtime.BattleAtbMode.TurnBased, defaults.AtbMode);
        Assert.True(defaults.VSync);
        Assert.False(defaults.GuardianFormsEnabled);
        Assert.Equal(defaults, defaults.WithInstallationSetting("GF Transformations", "On", activeGame: true));
        Assert.True(defaults.WithInstallationSetting("GF Transformations", "On", activeGame: false).GuardianFormsEnabled);
        Assert.Throws<ArgumentException>(() => defaults.WithSetting("GF Transformations", "Invalid"));
        Assert.Equal(defaults, defaults.WithInstallationSetting("Battle roster size", "11", activeGame: true));
        Assert.Equal(11, defaults.WithInstallationSetting("Battle roster size", "11", activeGame: false).BattleAllyCount);
        Assert.Equal(defaults, defaults.WithInstallationSetting("Battle ATB mode", "Classic", activeGame: true));
        Assert.Equal(Memoria.FF8.Runtime.BattleAtbMode.Normal, defaults.WithInstallationSetting("Battle ATB mode", "Classic", activeGame: false).AtbMode);
        UiPreferences volume = defaults.WithInstallationSetting("Music volume", "25%", activeGame: true);
        Assert.Equal(25, volume.MusicVolume);
        Assert.Equal(defaults.AtbMode, volume.AtbMode);
    }

    [Theory]
    [InlineData("config-magic")]
    [InlineData("new-game-options")]
    public void Guardian_forms_option_is_visible_and_unavailable_during_battle(string screen)
    {
        MenuData data = new() { GuardianFormsPreferenceLocked = true };
        data.Settings["GF Transformations"] = "On";
        data.SupportedActions.Add("config:GF Transformations");
        List<MenuAction> actions = [];
        MenuController controller = new(() => data, actions.Add);
        controller.Open(screen);
        MenuEntry entry = Assert.Single(controller.Entries, entry => entry.Id == "GF Transformations");
        Assert.False(entry.Enabled);
        Assert.Contains("battle ends", entry.Help);
        controller.Navigate(MenuInput.Right);
        controller.Navigate(MenuInput.Left);
        controller.Navigate(MenuInput.Confirm);
        Assert.Empty(actions);
        UiView view = controller.BuildView();
        UiToggleSettingRow choice = Assert.Single(Descendants(view.Root).OfType<UiToggleSettingRow>());
        Assert.True(choice.Enabled);
        Assert.True(choice.ReadOnly);
        Assert.Same(choice, view.FocusedElement);
        view.Pointer(choice.ValueBounds.Right - 5, choice.Bounds.Y + choice.Bounds.Height / 2, true);
        Assert.Empty(actions);
    }

    [Fact]
    public void Guardian_forms_title_default_round_trips_and_is_off_for_legacy_installations()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(path, "{}");
            Assert.False(UiPreferences.Load(path).GuardianFormsEnabled);
            UiPreferences enabled = new UiPreferences().WithSetting("GF Transformations", "On");
            enabled.Save(path);
            Assert.True(UiPreferences.Load(path).GuardianFormsEnabled);
            Assert.False(enabled.WithSetting("GF Transformations", "Off").GuardianFormsEnabled);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static IEnumerable<UiElement> Descendants(UiElement root)
    {
        yield return root;
        foreach (UiElement child in root.Children)
        {
            foreach (UiElement descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }
}
