using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class SettingsOwnershipTests
{
    [Fact]
    public void Every_registry_entry_has_an_explicit_disposition_and_supported_owner()
    {
        Assert.Equal(MenuSettings.Definitions.Select(setting => setting.Id).Order(), SettingsPlacement.All.Select(placement => placement.LegacyKey).Order());
        Assert.Equal(MenuSettings.Definitions.Count, SettingsPlacement.All.Select(placement => placement.Identity).Distinct().Count());
        Assert.Equal(new[] { "Controller", "Sound" }, SettingsPlacement.All.Where(placement => placement.Audience == SettingsAudience.Excluded).Select(placement => placement.LegacyKey).Order());
        Assert.Equal(new[] { "Battle control", "Battle message", "Camera movement", "Scan" }, SettingsPlacement.All.Where(placement => placement.Audience == SettingsAudience.Fixture).Select(placement => placement.LegacyKey).Order());
        Assert.Equal("NativeInputConfiguration.BattleWait", SettingsPlacement.All.Single(placement => placement.LegacyKey == "ATB").Target);
        Assert.Equal(new[] { "Battle Assist", "Battle policy", "Random encounters" }, SettingsPlacement.All.Where(placement => placement.Audience == SettingsAudience.Developer).Select(placement => placement.LegacyKey).Order());
        Assert.All(SettingsPlacement.All.Where(placement => placement.Audience == SettingsAudience.Player), placement =>
        {
            Assert.StartsWith("config-", placement.Page);
            Assert.NotEmpty(placement.Target);
            Assert.NotEmpty(placement.Scope);
        });
        Assert.Equal("config-controller-settings", SettingsPlacement.All.Single(placement => placement.LegacyKey == "Vibration").Page);
        SettingPlacement guardianForms = Assert.Single(SettingsPlacement.All, placement => placement.LegacyKey == "GF Transformations");
        Assert.Equal(SettingsAudience.Player, guardianForms.Audience);
        Assert.Equal("config-magic", guardianForms.Page);
        Assert.Equal("GameplayPreferences.GuardianFormsEnabled", guardianForms.Target);
        Assert.Equal("Game / Title default", guardianForms.Scope);
        SettingPlacement slots = Assert.Single(SettingsPlacement.All, placement => placement.LegacyKey == "Selphie card Slots");
        Assert.Equal(SettingsAudience.Player, slots.Audience);
        Assert.Equal("config-combat", slots.Page);
        Assert.Equal("GameplayPreferences.SelphieCardSlots", slots.Target);
        Assert.Equal("Game / Title default", slots.Scope);
    }

    [Fact]
    public void Live_editor_targets_are_unique_and_disjoint_across_the_two_trees()
    {
        MenuController menus = Connected();
        List<string> player = [];
        foreach (string page in SettingsPlacement.Pages.Keys.Append("config-controller-settings"))
        {
            menus.Open(page);
            foreach (MenuEntry entry in menus.Entries)
            {
                if (SettingsPlacement.All.FirstOrDefault(placement => placement.LegacyKey == entry.Id) is { } placement)
                {
                    Assert.Equal(SettingsAudience.Player, placement.Audience);
                    Assert.Equal(page, placement.Page);
                    player.Add(placement.Target + "/" + placement.Scope);
                }
                else if (entry.Action is { Kind: "controls-setting", SubjectId: "vibration" })
                {
                    SettingPlacement vibration = SettingsPlacement.All.Single(placement => placement.LegacyKey == "Vibration");
                    player.Add(vibration.Target + "/" + vibration.Scope);
                }
            }
        }
        Assert.Equal(player.Count, player.Distinct().Count());
        Assert.Equal(SettingsPlacement.All.Count(placement => placement.Audience == SettingsAudience.Player), player.Count);
        menus.Open("debug-battle", true);
        List<string> developer = menus.Entries.Where(entry => SettingsPlacement.All.Any(placement => placement.LegacyKey == entry.Id)).Select(entry => SettingsPlacement.All.Single(placement => placement.LegacyKey == entry.Id)).Select(placement => placement.Target + "/" + placement.Scope).ToList();
        Assert.Equal(3, developer.Count);
        Assert.Empty(player.Intersect(developer));
        Assert.Contains(menus.Entries, entry => entry.Action?.SubjectId == "Random encounters");
        Assert.DoesNotContain(menus.Entries, entry => entry.Action?.SubjectId is "Limit once per turn" or "Difficulty" or "Battle ATB mode" or "Gunblade trigger");
        Assert.Single(player, target => target.StartsWith("ControlsProfile.Controller.VibrationEnabled/", StringComparison.Ordinal));
        UiPreferences preferences = new() { RandomEncounters = true };
        menus.ConnectPreferences(() => preferences, action => preferences = preferences.WithSetting(action.SubjectId, action.Value));
        menus.SelectEntry("debug-battle", "Random encounters");
        menus.Navigate(MenuInput.Confirm);
        Assert.False(preferences.RandomEncounters);
        menus.Navigate(MenuInput.Confirm);
        Assert.True(preferences.RandomEncounters);
        Assert.Equal("debug-battle", menus.ScreenId);
        menus.SelectEntry("debug-battle", "Battle Assist");
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal(BattleAssistMode.ImmortalPhoenix, preferences.BattleAssist);
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal(BattleAssistMode.Remastered, preferences.BattleAssist);
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal(BattleAssistMode.Off, preferences.BattleAssist);
    }

    [Fact]
    public void CombatSettingsExposeEveryPartyCapacityInOrder()
    {
        UiPreferences preferences = new();
        MenuController menus = new(() =>
        {
            MenuData data = new();
            data.Settings["Battle roster size"] = Math.Max(3, preferences.BattleAllyCount).ToString(System.Globalization.CultureInfo.InvariantCulture);
            data.SupportedActions.Add("config:Battle roster size");
            return data;
        }, action => preferences = preferences.WithSetting(action.SubjectId, action.Value));
        menus.Open("config-combat");
        menus.SelectEntry("config-combat", "Battle roster size");
        for (int capacity = 4; capacity <= 11; capacity++)
        {
            menus.Navigate(MenuInput.Right);
            Assert.Equal(capacity, preferences.BattleAllyCount);
        }
        for (int capacity = 10; capacity >= 3; capacity--)
        {
            menus.Navigate(MenuInput.Left);
            Assert.Equal(capacity, preferences.BattleAllyCount);
        }
        Assert.Throws<ArgumentException>(() => preferences.WithSetting("Battle roster size", "2"));
        Assert.Throws<ArgumentException>(() => preferences.WithSetting("Battle roster size", "12"));
    }

    [Fact]
    public void Both_devices_cover_exactly_the_supported_player_and_developer_actions()
    {
        MenuController menus = Connected();
        foreach (ControlDevice device in Enum.GetValues<ControlDevice>())
        {
            string page = device == ControlDevice.Keyboard ? "config-keyboard" : "config-controller";
            menus.Open(page);
            HashSet<string> player = [];
            for (int group = 0; group < MenuController.ControlsGroupCount; group++)
            {
                player.UnionWith(menus.Entries.Where(entry => entry.Action?.Kind == "controls-select").Select(entry => entry.Action!.SubjectId));
                menus.Execute(new("controls-group"));
            }
            menus.Open("debug-shortcuts", true);
            string[] developer = menus.Entries.Where(entry => entry.Action?.Kind == "controls-select").Select(entry => entry.Action!.SubjectId).ToArray();
            Assert.Equal(ControlsProfile.PlayerActions.Select(action => action.ToString()).Order(), player.Order());
            Assert.Equal(ControlsProfile.DeveloperActions.Select(action => action.ToString()).Order(), developer.Order());
            Assert.Contains(nameof(ControlAction.GuardianSwitchColumn), player);
            Assert.Contains(nameof(ControlAction.BattleInstantVictory), player);
            Assert.Contains(nameof(ControlAction.BattleInstantDefeat), player);
            Assert.Empty(player.Intersect(developer));
            Assert.Equal(ControlsProfile.Definitions.Select(definition => definition.Action.ToString()).Order(), player.Concat(developer).Order());
            Assert.DoesNotContain(nameof(ControlAction.SkipMovie), player.Concat(developer));
            Assert.DoesNotContain(nameof(ControlAction.GuardianFormSkip), player.Concat(developer));
        }
    }

    [Fact]
    public void Nested_gallery_navigation_and_dispatch_do_not_write_live_owners()
    {
        int preferenceWrites = 0;
        int controlWrites = 0;
        int liveActions = 0;
        UiPreferences preferences = new();
        ControlsProfile controls = ControlsProfile.CreateDefault();
        MenuController menus = new(() => new MenuData(), _ => liveActions++);
        menus.ConnectPreferences(() => preferences, _ => preferenceWrites++);
        menus.ConnectControls(() => controls, _ => controlWrites++);
        CountingMods mods = new();
        menus.ConnectMods(mods);
        menus.Open("debug-gallery", true);
        menus.Push("main");
        Assert.True(menus.IsFixtureContext);
        menus.Push("config");
        menus.Push("config-text");
        menus.Execute(new("config", "UI font", Value: "Arial"));
        menus.Execute(new("host-config", "Text scale", Value: "150%"));
        menus.Push("config-keyboard");
        menus.Execute(new("controls-select", nameof(ControlAction.QuickSave), Value: nameof(ControlDevice.Keyboard)));
        menus.Execute(new("controls-clear"));
        menus.Execute(new("controls-setting", "vibration"));
        menus.Push("mods");
        menus.Execute(new("mod-auto"));
        menus.Execute(new("mod-refresh"));
        menus.Execute(new("mod-toggle", "fixture-package"));
        menus.Execute(new("battle-debug-outcome", Value: "Victory"));
        menus.Execute(new("new-game-start"));
        menus.Execute(new("demo-reset"));
        Assert.Equal(0, preferenceWrites);
        Assert.Equal(0, controlWrites);
        Assert.Equal(0, liveActions);
        Assert.Equal(0, mods.Mutations);
        Assert.Equal(Keys.F5, Assert.Single(controls.GetBindings(ControlAction.QuickSave, ControlDevice.Keyboard)).Keys.Single());
        Assert.True(controls.VibrationEnabled);
    }

    private static MenuController Connected()
    {
        MenuData data = new();
        foreach (MenuSetting setting in MenuSettings.Definitions)
        {
            data.Settings[setting.Id] = setting.Values[0];
            data.SupportedActions.Add("config:" + setting.Id);
        }
        data.Settings["Text fonts"] = "Native";
        MenuController menus = new(() => data, _ => { });
        menus.ConnectPreferences(() => new UiPreferences(), _ => { });
        menus.ConnectControls(ControlsProfile.CreateDefault, _ => { });
        return menus;
    }

    private sealed class CountingMods : IModService
    {
        public int Mutations { get; private set; }
        public ModCatalogSnapshot Catalog { get; } = new(0, [], []);
        public bool AutoEnableNewMods => true;
        public bool IsReloadPending => false;
        public IReadOnlyList<ModDiagnostic> Diagnostics => [];
        public ModOperationResult SetEnabled(string packageId, bool enabled)
        {
            Mutations++;
            return ModOperationResult.Completed;
        }
        public ModOperationResult SetAutoEnableNewMods(bool enabled)
        {
            Mutations++;
            return ModOperationResult.Completed;
        }
        public void Refresh()
        {
            Mutations++;
        }
        public IDisposable Subscribe(Action<ModCatalogSnapshot> changed) => new Subscription();
        private sealed class Subscription : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }
}
