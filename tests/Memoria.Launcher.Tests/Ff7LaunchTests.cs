using System.Reflection;
using Avalonia.Controls;
using Memoria.FF8.Mods;

namespace Memoria.Launcher.Tests;

[Collection("Incident dialog UI")]
public sealed class Ff7LaunchTests(LauncherHeadlessFixture fixture)
{
    [Fact]
    public async Task Ff7PlayAndModProfileAreIndependentOfFf8DiscoveryAndAvailability()
    {
        await fixture.Session.Dispatch(async () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "Memoria.Ff7Launch.Tests", Guid.NewGuid().ToString("N"));
            string seven = Path.Combine(root, "seven");
            string eight = Path.Combine(root, "eight");
            Directory.CreateDirectory(eight);
            LauncherWindow window = new();
            try
            {
                ComboBox game = Get<ComboBox>(window, "selectedGame");
                game.SelectedIndex = 1;
                Button play = Get<Button>(window, "startFf7");
                Assert.False(play.IsEnabled);
                Set(window, "selectedFf7GameDirectory", seven);
                Set(window, "effectiveFf7ResourceLanguage", "en");
                SetBusy(window, false);
                Assert.True(play.IsEnabled);
                Assert.False(Get<Button>(window, "play").IsEnabled);
                Assert.Null(await window.ResolveFf8ForCrossoverAsync());
                LauncherWindow.LauncherModProfile profile = Assert.IsType<LauncherWindow.LauncherModProfile>(window.SelectedModProfile);
                Assert.Equal((seven, seven, "FFVII", "en"), (profile.Directory, profile.LocationOwner, profile.Edition, profile.Language));
                Assert.True(profile.IsCompatible(ModFormat.SeventhHeaven));
                Assert.True(profile.IsCompatible(ModFormat.Memoria));
                Assert.False(profile.IsCompatible(ModFormat.Junction));

                Set(window, "updatingInstallationSelection", true);
                ComboBox installations = Get<ComboBox>(window, "installations");
                installations.ItemsSource = new[] { new GameInstallation(eight, "Remastered") };
                installations.SelectedIndex = 0;
                Set(window, "updatingInstallationSelection", false);
                Set(window, "pendingResourceLanguageDiscoveries", 1);
                SetBusy(window, false);
                Assert.True(play.IsEnabled);
                Assert.Null(await window.ResolveFf8ForCrossoverAsync());

                Set(window, "pendingResourceLanguageDiscoveries", 0);
                Set(window, "resourceLanguageInstallationDirectory", eight);
                Set(window, "configuredResourceLanguage", "fr");
                Set(window, "selectedInstallationPlayable", true);
                foreach (string file in new[] { "main.zzz", "other.zzz", "FFVIII_EFIGS.dll" })
                {
                    File.WriteAllText(Path.Combine(eight, file), "");
                }
                Assert.Equal(eight, await window.ResolveFf8ForCrossoverAsync());
                Assert.Equal(profile with { LocationOwner = eight }, window.SelectedModProfile);
                game.SelectedIndex = 0;
                Assert.Equal(eight, window.SelectedModProfile?.Directory);
                Assert.Equal("fr", window.SelectedModProfile?.Language);
                game.SelectedIndex = 1;
                File.Delete(Path.Combine(eight, "main.zzz"));
                Assert.Null(await window.ResolveFf8ForCrossoverAsync());
                Assert.Equal(profile, window.SelectedModProfile);
                SetBusy(window, true);
                Assert.False(play.IsEnabled);
                SetBusy(window, false);
                Assert.True(play.IsEnabled);
                return true;
            }
            finally
            {
                window.Close();
                Directory.Delete(root, true);
            }
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task IncompleteFf7ResourcesDisablePlayAndExplainTheProblem()
    {
        await fixture.Session.Dispatch(() =>
        {
            string root = Directory.CreateTempSubdirectory("Memoria.Ff7Launch.").FullName;
            LauncherWindow window = new();
            try
            {
                Get<ComboBox>(window, "selectedGame").SelectedIndex = 1;
                Directory.CreateDirectory(Path.Combine(root, "data"));
                File.WriteAllText(Path.Combine(root, "ff7_en.exe"), "");
                SelectFf7(window, root);
                Assert.False(Get<Button>(window, "startFf7").IsEnabled);
                Assert.Equal(Ui.Get("Ff7.NoResourceLanguages"), Get<TextBlock>(window, "ff7Status").Text);
                Assert.Null(window.SelectedModProfile);
            }
            finally
            {
                window.Close();
                Directory.Delete(root, true);
            }
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task InstalledFf7EnablesPlayWithoutFf8()
    {
        string root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR") ?? string.Empty;
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Configure MEMORIA_FF7_GAME_DIR to check an installed FFVII release.");
        await fixture.Session.Dispatch(() =>
        {
            LauncherWindow window = new();
            try
            {
                Get<ComboBox>(window, "selectedGame").SelectedIndex = 1;
                SelectFf7(window, root);
                SetBusy(window, false);
                Assert.True(Get<Button>(window, "startFf7").IsEnabled, Get<TextBlock>(window, "ff7Status").Text);
                Assert.False(Get<Button>(window, "play").IsEnabled);
                LauncherWindow.LauncherModProfile profile = Assert.IsType<LauncherWindow.LauncherModProfile>(window.SelectedModProfile);
                Assert.Equal("FFVII", profile.Edition);
                Assert.Equal(profile.Directory, profile.LocationOwner);
                if (File.Exists(Path.Combine(root, "ff7_en.exe")))
                {
                    Assert.Equal("en", profile.Language);
                }
            }
            finally
            {
                window.Close();
            }
        }, TestContext.Current.CancellationToken);
    }

    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    private static T Get<T>(LauncherWindow window, string name) => (T)typeof(LauncherWindow).GetField(name, PrivateInstance)!.GetValue(window)!;

    private static void Set(LauncherWindow window, string name, object value)
    {
        typeof(LauncherWindow).GetField(name, PrivateInstance)!.SetValue(window, value);
    }

    private static void SelectFf7(LauncherWindow window, string directory)
    {
        typeof(LauncherWindow).GetMethod("SetFf7GameDirectory", PrivateInstance)!.Invoke(window, [directory]);
    }

    private static void SetBusy(LauncherWindow window, bool busy)
    {
        typeof(LauncherWindow).GetMethod("SetBusy", PrivateInstance)!.Invoke(window, [busy]);
    }
}
