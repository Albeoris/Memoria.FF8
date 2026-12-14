using System.Reflection;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class FocusLossSettingsTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Focus_pause_uses_global_preferences_and_keeps_background_input_disabled(bool borderless, bool keepRunning)
    {
        string directory = TestResources.ArtifactFile(Guid.NewGuid().ToString("N"));
        string path = new GlobalSettingsPaths(isolatedDirectory: directory).UiPreferencesPath;
        Directory.CreateDirectory(directory);
        File.WriteAllText(path, "{}");
        UiPreferences preferences = UiPreferences.Load(path) with { BorderlessWindow = borderless };
        Assert.True(preferences.PauseOnFocusLoss);

        List<MenuAction> applied = [];
        MenuData data = new();
        MenuController controller = new(() => data, action =>
        {
            applied.Add(action);
            preferences = preferences.WithInstallationSetting(action.SubjectId, action.Value, activeGame: true);
            data.Settings[action.SubjectId] = preferences.FocusLossLabel;
        });
        controller.ConnectPreferences(() => preferences);
        controller.PopulateHostSettingValues(data, ["On focus loss"]);
        controller.Open("config-graphics");
        controller.SelectEntry("config-graphics", "On focus loss");
        if (keepRunning)
        {
            controller.Navigate(MenuInput.Right);
            Assert.Equal("Keep running", Assert.Single(applied).Value);
        }
        Assert.Equal(keepRunning ? "Keep running" : "Pause", data.Settings["On focus loss"]);
        Assert.Equal("Global", Assert.Single(SettingsPlacement.All, item => item.LegacyKey == "On focus loss").Scope);
        preferences.Save(path);

        bool active = true;
        HostPhysicalInput input = new(true, () => active, () => default, () => default, () => default);
        using RecreateGame game = new(new LaunchOptions { SettingsDirectory = directory, MuteAudio = true }, new GameSession(new GameState()), inputSource: input);
        FieldInfo pause = typeof(RecreateGame).GetField("focusPaused", BindingFlags.Instance | BindingFlags.NonPublic)!;
        game.SetWindowActive(true);
        Assert.True(input.CanRead);
        active = false;
        game.SetWindowActive(false);
        Assert.Equal(!keepRunning, (bool)pause.GetValue(game)!);
        Assert.False(input.CanRead);
        active = true;
        game.SetWindowActive(true);
        Assert.False((bool)pause.GetValue(game)!);
        Assert.True(input.CanRead);
    }
}
