using System.Text.Json;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class LimitOncePerTurnSettingsTests
{
    [Theory]
    [InlineData("new-game-options")]
    [InlineData("config-combat")]
    public void Option_is_selectable_before_start_and_in_config(string screen)
    {
        MenuData data = new();
        data.Settings["Limit once per turn"] = "Off";
        data.SupportedActions.Add("config:Limit once per turn");
        List<MenuAction> actions = [];
        MenuController menu = new(() => data, actions.Add);
        menu.Open(screen);
        MenuEntry entry = Assert.Single(menu.Entries, entry => entry.Id == "Limit once per turn");
        Assert.Contains("once per ATB cycle", entry.Help);
        menu.Navigate(MenuInput.Right);
        MenuAction action = Assert.Single(actions);
        Assert.Equal("config", action.Kind);
        Assert.Equal("Limit once per turn", action.SubjectId);
        Assert.Equal("On", action.Value);
        Assert.DoesNotContain(actions, action => action.Kind == "new-game-start");
    }

    [Theory]
    [InlineData("new-game-options")]
    [InlineData("config-combat")]
    public void Option_is_locked_until_the_active_or_pending_battle_ends(string screen)
    {
        MenuData data = new() { LimitOncePerTurnPreferenceLocked = true };
        data.SupportedActions.Add("config:Limit once per turn");
        List<MenuAction> actions = [];
        MenuController menu = new(() => data, actions.Add);
        menu.Open(screen);
        MenuEntry entry = Assert.Single(menu.Entries, entry => entry.Id == "Limit once per turn");
        Assert.False(entry.Enabled);
        Assert.Contains("battle ends", entry.Help);
        menu.Navigate(MenuInput.Right);
        menu.Navigate(MenuInput.Left);
        menu.Navigate(MenuInput.Confirm);
        Assert.Empty(actions);
    }

    [Fact]
    public void Title_default_is_off_for_existing_preferences_and_round_trips_without_save_edits_replacing_it()
    {
        UiPreferences defaults = JsonSerializer.Deserialize<UiPreferences>("{}")!;
        Assert.False(defaults.LimitOncePerTurn);
        Assert.Equal(defaults, defaults.WithInstallationSetting("Limit once per turn", "On", activeGame: true));
        UiPreferences enabled = defaults.WithInstallationSetting("Limit once per turn", "On", activeGame: false);
        Assert.True(enabled.LimitOncePerTurn);
        Assert.Equal(enabled, JsonSerializer.Deserialize<UiPreferences>(JsonSerializer.Serialize(enabled)));
        Assert.False(enabled.WithSetting("Limit once per turn", "Off").LimitOncePerTurn);
        Assert.Throws<ArgumentException>(() => defaults.WithSetting("Limit once per turn", "Always"));
    }

    [Theory]
    [InlineData("new-game-options")]
    [InlineData("config-combat")]
    public void ProfileShowsTheEffectiveRuleWithoutOfferingToRewriteThePreference(string screen)
    {
        MenuData data = new() { LimitOncePerTurnForced = true };
        data.Settings["Limit once per turn"] = "Off";
        data.SupportedActions.Add("config:Limit once per turn");
        List<MenuAction> actions = [];
        MenuController menu = new(() => data, actions.Add);
        menu.Open(screen);
        MenuEntry entry = Assert.Single(menu.Entries, entry => entry.Id == "Limit once per turn");
        Assert.False(entry.Enabled);
        Assert.Contains("one Limit roll per ATB cycle", entry.Help);
        Assert.Equal("Off", entry.Action?.Value);
        Assert.Equal("Off", data.Settings["Limit once per turn"]);
        menu.Navigate(MenuInput.Right);
        Assert.Empty(actions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DisablingThePackageRevealsTheSameSavedPreference(bool enabledByPlayer)
    {
        string descriptorPath = TestResources.ArtifactFile($"limit-policy-{enabledByPlayer}.json");
        File.WriteAllText(descriptorPath, """{"id":"test-limit-policy","name":"Test","package":"Test","description":{"en":"Test limit policy."}}""");
        NativeModDescriptor descriptor = NativeModDescriptor.Read(descriptorPath);
        ModPackage package = new("Memoria/test-limit-policy", "Test", ModFormat.Memoria, null, true, ModEffectiveStatus.Active, ".") { Descriptor = descriptor };
        ModFile rule = new(package.Id, ModFormat.Memoria, NativeGameplayRules.PayloadPath, 1, () => """{"schemaVersion":1,"tuning":[{"setting":"ForceLimitOncePerTurn","value":1}]}"""u8.ToArray());
        GameplayTuningPolicy policy = GameplayTuningPolicy.FromCatalog(new(1, [package], [rule]));
        GameplayPreferences stored = new() { LimitOncePerTurn = enabledByPlayer };
        GameplayPreferences selected = stored with { Tuning = policy.Apply(stored.Tuning) };
        Assert.True(policy.ForcesLimitOncePerTurn);
        Assert.True(selected.EffectiveLimitOncePerTurn);
        Assert.Equal(enabledByPlayer, selected.LimitOncePerTurn);
        GameplayPreferences saved = JsonSerializer.Deserialize<GameplayPreferences>(JsonSerializer.Serialize(selected))!;
        GameplayPreferences disabled = saved with { Tuning = GameplayTuningPolicy.Empty.Apply(saved.Tuning) };
        Assert.Equal(stored, disabled);
    }

    [Fact]
    public void Enabled_save_requires_a_destination_that_preserves_the_rule()
    {
        Assert.False(PlayerSaveStore.RequiresMemoriaFormat(new GameState()));
        Assert.True(PlayerSaveStore.RequiresMemoriaFormat(new GameState { GameplayPreferences = new() { LimitOncePerTurn = true } }));
    }
}
