using Memoria.FF8.GameUi;
using Memoria.FF8.Platform;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class GraphicsBackendPreferencesTests
{
    [Fact]
    public void ExistingPreferencesRemainCompatibleAndSharedBackendRoundTrips()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(path, "{\"Graphics\":{\"MsaaSamples\":4}}");
            UiPreferences preferences = UiPreferences.Load(path);
            Assert.Equal(GraphicsBackend.Auto, preferences.Graphics.Backend);
            preferences = preferences.WithInstallationSetting("Graphics backend", "Vulkan", activeGame: true);
            Assert.Equal(4, preferences.Graphics.MsaaSamples);
            preferences.Save(path);
            Assert.Equal(GraphicsBackend.Vulkan, GraphicsBackendPreferences.Read(path));
            GraphicsBackendPreferences.Write(path, GraphicsBackend.Direct3D12);
            Assert.Equal(GraphicsBackend.Direct3D12, UiPreferences.Load(path).Graphics.Backend);
            Assert.Equal(4, UiPreferences.Load(path).Graphics.MsaaSamples);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("\"direct3d11\"")]
    [InlineData("1")]
    [InlineData("\"1\"")]
    public void DirectGameSettingsLoadMigratesAnOldConfigurationWithoutLosingItsContents(string value)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(path, $$$"""{"WindowWidth":1280,"Graphics":{"Backend":{{{value}}},"MsaaSamples":4,"Future":[true]}}""");
            GraphicsBackend expected = GraphicsBackendSelection.HasDirect3D12Runtime(HostPlatforms.Current) ? GraphicsBackend.Direct3D12 : GraphicsBackend.Vulkan;
            UiPreferences preferences = UiPreferences.Load(path);
            Assert.Equal(expected, preferences.Graphics.Backend);
            Assert.Equal(1280, preferences.WindowWidth);
            Assert.Equal(4, preferences.Graphics.MsaaSamples);
            string migrated = File.ReadAllText(path);
            Assert.Contains("\"Future\"", migrated);
            Assert.Contains($"\"{expected}\"", migrated);
            Assert.Equal(expected, UiPreferences.Load(path).Graphics.Backend);
            Assert.Equal(migrated, File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ConfigOffersRestartPreferenceAndCopiedUnavailablePreferenceCanRecover()
    {
        MenuData data = new();
        data.Settings["Graphics backend"] = "Direct3D12";
        data.SupportedActions.Add("config:Graphics backend");
        MenuAction? applied = null;
        MenuController menus = new(() => data, action => applied = action);
        menus.Open("config-graphics", false);
        MenuEntry entry = Assert.Single(menus.Entries, entry => entry.Id == "Graphics backend");
        Assert.Contains("Requires restart", entry.Help);
        Assert.Equal(GraphicsBackendSelection.HasDirect3D12Runtime(HostPlatforms.Current), GraphicsBackendSelection.UnavailableReason(GraphicsBackend.Direct3D12, HostPlatforms.Current) is null);
        Assert.True(entry.Enabled);
        menus.SelectEntry("config-graphics", entry.Id);
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal("config-graphics-api", menus.ScreenId);
        Assert.Null(applied);
        Assert.DoesNotContain(menus.Entries, option => option.Id == "graphics-api-Direct3D11");
        MenuEntry vulkan = Assert.Single(menus.Entries, option => option.Id == "graphics-api-Vulkan");
        Assert.True(vulkan.Enabled);
        menus.SelectEntry("config-graphics-api", vulkan.Id);
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal(new MenuAction("config", "Graphics backend", Value: "Vulkan"), applied);
    }

    [Fact]
    public void Saved_api_can_be_selected_again_and_only_the_running_api_is_green()
    {
        MenuData data = new();
        string nextApi = GraphicsBackendSelection.HasDirect3D12Runtime(HostPlatforms.Current) && GraphicsHostReadiness.Backend == "Vulkan" ? "Direct3D12" : "Vulkan";
        data.Settings["Graphics backend"] = nextApi;
        data.SupportedActions.Add("config:Graphics backend");
        MenuAction? applied = null;
        MenuController menus = new(() => data, action => applied = action);
        menus.Open("config-graphics-api");
        menus.SelectEntry("config-graphics-api", "graphics-api-" + GraphicsHostReadiness.Backend);
        UiActionSettingRow active = Assert.IsType<UiActionSettingRow>(menus.BuildView().FocusedElement);
        Assert.False(active.LabelLocked);
        Assert.True(active.LabelColor is { } color && color.G > color.R && color.G > color.B);

        menus.SelectEntry("config-graphics-api", "graphics-api-" + nextApi);
        UiActionSettingRow saved = Assert.IsType<UiActionSettingRow>(menus.BuildView().FocusedElement);
        Assert.False(saved.LabelLocked);
        if (nextApi != GraphicsHostReadiness.Backend)
        {
            Assert.Null(saved.LabelColor);
        }
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal(new MenuAction("config", "Graphics backend", Value: nextApi), applied);
    }
}
