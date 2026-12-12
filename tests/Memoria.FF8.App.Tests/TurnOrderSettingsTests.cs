using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class TurnOrderSettingsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Turn_order_defaults_off_and_every_menu_choice_persists(bool activeGame)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            Assert.Equal(BattleTurnOrderMode.Off, UiPreferences.Load(path).BattleTurnOrder);
            // Preference files written before the setting existed leave the list disabled.
            File.WriteAllText(path, """{"MusicVolume":75}""");
            UiPreferences preferences = UiPreferences.Load(path);
            Assert.Equal(BattleTurnOrderMode.Off, preferences.BattleTurnOrder);
            MenuData data = new();
            MenuController menu = new(() => data, action =>
            {
                preferences = preferences.WithInstallationSetting(action.SubjectId, action.Value, activeGame);
                preferences.Save(path);
                data.Settings[action.SubjectId] = action.Value;
            });
            menu.ConnectPreferences(() => preferences);
            menu.PopulateHostSettingValues(data, ["Turn order"]);
            var translations = SystemTextCatalog.Defaults.Where(pair => pair.Key.StartsWith("setting.turn-order", StringComparison.Ordinal)).ToDictionary(pair => SystemTextCatalog.Key(pair.Key), pair => "Translated " + pair.Value);
            menu.ConnectLocalizationText((key, fallback) => translations.GetValueOrDefault(key, fallback));
            menu.Open("config-interface");
            MenuSetting setting = Assert.Single(MenuSettings.Definitions, item => item.Id == "Turn order");
            MenuEntry entry = Assert.Single(menu.Entries, item => item.Id == setting.Id);
            Assert.Equal("Translated Turn order", entry.Label);
            Assert.Equal("Translated " + setting.Description, entry.Help);
            UiChoiceRow row = Assert.Single(Descendants(menu.BuildView().Root).OfType<UiChoiceRow>(), item => item.Id == setting.Id);
            Assert.Equal(["Translated Off", "Translated Names", "Translated Portraits"], row.Items);
            Assert.Equal(0, row.SelectedIndex);
            // Each activation advances to the next choice and wraps around.
            foreach (BattleTurnOrderMode expected in new[] { BattleTurnOrderMode.Names, BattleTurnOrderMode.Portraits, BattleTurnOrderMode.Off })
            {
                menu.Execute(menu.Entries.Single(item => item.Id == setting.Id).Action!);
                UiPreferences saved = UiPreferences.Load(path);
                Assert.Equal(expected, saved.BattleTurnOrder);
                Assert.Equal(75, saved.MusicVolume);
            }
            Assert.Throws<ArgumentException>(() => preferences.WithSetting(setting.Id, "Unknown"));
            Assert.Equal(BattleTurnOrderMode.Portraits, preferences.WithSetting("Turn order", "Portraits").WithInstallationSetting("Music volume", "50%", activeGame).BattleTurnOrder);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Turn_order_position_defaults_to_top_left_and_every_corner_persists()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            Assert.Equal(BattleTurnOrderPosition.TopLeft, UiPreferences.Load(path).BattleTurnOrderPosition);
            UiPreferences preferences = UiPreferences.Load(path);
            MenuData data = new();
            MenuController menu = new(() => data, action =>
            {
                preferences = preferences.WithInstallationSetting(action.SubjectId, action.Value, activeGame: false);
                preferences.Save(path);
                data.Settings[action.SubjectId] = action.Value;
            });
            menu.ConnectPreferences(() => preferences);
            menu.PopulateHostSettingValues(data, ["Turn order position"]);
            menu.Open("config-interface");
            MenuSetting setting = Assert.Single(MenuSettings.Definitions, item => item.Id == "Turn order position");
            UiChoiceRow row = Assert.Single(Descendants(menu.BuildView().Root).OfType<UiChoiceRow>(), item => item.Id == setting.Id);
            Assert.Equal(["Top left", "Top right", "Bottom left", "Bottom right"], row.Items);
            Assert.Equal(0, row.SelectedIndex);
            foreach (BattleTurnOrderPosition expected in new[] { BattleTurnOrderPosition.TopRight, BattleTurnOrderPosition.BottomLeft, BattleTurnOrderPosition.BottomRight, BattleTurnOrderPosition.TopLeft })
            {
                menu.Execute(menu.Entries.Single(item => item.Id == setting.Id).Action!);
                Assert.Equal(expected, UiPreferences.Load(path).BattleTurnOrderPosition);
            }
            Assert.Throws<ArgumentException>(() => preferences.WithSetting(setting.Id, "Middle"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Atb_gauges_default_on_and_every_choice_persists()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            Assert.Equal(BattleAtbGaugeMode.On, UiPreferences.Load(path).BattleAtbGauges);
            UiPreferences preferences = UiPreferences.Load(path);
            MenuData data = new();
            MenuController menu = new(() => data, action =>
            {
                preferences = preferences.WithInstallationSetting(action.SubjectId, action.Value, activeGame: false);
                preferences.Save(path);
                data.Settings[action.SubjectId] = action.Value;
            });
            menu.ConnectPreferences(() => preferences);
            menu.PopulateHostSettingValues(data, ["ATB gauges"]);
            menu.Open("config-interface");
            MenuSetting setting = Assert.Single(MenuSettings.Definitions, item => item.Id == "ATB gauges");
            UiChoiceRow row = Assert.Single(Descendants(menu.BuildView().Root).OfType<UiChoiceRow>(), item => item.Id == setting.Id);
            Assert.Equal(["On", "Hidden in Turn-Based", "Off"], row.Items);
            Assert.Equal(0, row.SelectedIndex);
            foreach (BattleAtbGaugeMode expected in new[] { BattleAtbGaugeMode.HiddenInTurnBased, BattleAtbGaugeMode.Off, BattleAtbGaugeMode.On })
            {
                menu.Execute(menu.Entries.Single(item => item.Id == setting.Id).Action!);
                Assert.Equal(expected, UiPreferences.Load(path).BattleAtbGauges);
            }
            Assert.Throws<ArgumentException>(() => preferences.WithSetting(setting.Id, "Sometimes"));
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
