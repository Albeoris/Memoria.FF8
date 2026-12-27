using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Memoria.FF8.Platform;
using Mods = Memoria.FF8.Mods;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.Launcher.Tests;

[Collection("Incident dialog UI")]
public sealed class Ff9LaunchTests(LauncherHeadlessFixture fixture) : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("Memoria.Ff9Launch.").FullName;

    [Theory]
    [InlineData("ru-RU", "US")]
    [InlineData("en-GB", "UK")]
    [InlineData("ja", "JP")]
    [InlineData("de-DE", "GR")]
    [InlineData("es-MX", "ES")]
    [InlineData("it", "IT")]
    [InlineData("fr-CA", "FR")]
    public void LanguageDefaultsUseEventCodes(string locale, string code)
    {
        Assert.Equal(code, Ff9Launch.DefaultLanguage(CultureInfo.GetCultureInfo(locale)));
        Assert.True(Ff9Resources.SupportsLanguage(code));
    }

    [Fact]
    public void CombinedSaveKeepsItsLanguageAndCarriesOnlyConfiguredWorlds()
    {
        string path = Path.Combine(root, "journey.ffsave");
        Memoria.FF7.Runtime.CombinedSessionCodec.Save(path, new()
        {
            ActiveGame = Memoria.FF7.Runtime.SessionGame.Ff8,
            Ff8Payload = [1],
            Ff8PayloadFormat = "test",
            Ff9Payload = """{"Version":1,"Language":"UK"}"""u8.ToArray()
        });
        Ff9Launch launch = Ff9Launch.Prepare(root, "FR", path);
        Assert.Equal("UK", launch.Language);
        ProcessStartInfo start = GameInstallationSelection.CreateFf9StartInfo(root, launch, root, GraphicsBackend.Auto, ff7GameDirectory: root, ff7ResourceLanguage: "en");
        Assert.Contains("--ff7-game-dir", start.ArgumentList);
        Assert.Contains("--ff7-resource-language", start.ArgumentList);
        Assert.DoesNotContain("--ff8-game-dir", start.ArgumentList);
        ProcessStartInfo eighth = GameInstallationSelection.CreateStartInfo(root, root, mediaToolsDirectory: root, ff9GameDirectory: root, ff9ResourceLanguage: "UK");
        Assert.Contains("--ff9-game-dir", eighth.ArgumentList);
        Assert.Contains("--ff9-resource-language", eighth.ArgumentList);
    }

    [Fact]
    public void StandaloneGameAndQuickSaveUseOnlyFf9AndPresentationArguments()
    {
        string game = Path.Combine(root, "FINAL FANTASY IX");
        string media = Path.Combine(root, "media tools");
        string save = Path.Combine(root, "quick.ffsave");
        File.WriteAllText(save, """{"Version":1,"Language":"GR"}""");
        Ff9Launch newGame = Ff9Launch.Prepare(game, "JP", null);
        ProcessStartInfo start = GameInstallationSelection.CreateFf9StartInfo(root, newGame, media, GraphicsBackend.Auto);
        Assert.Equal(["--ff9", "--game-dir", game, "--language", "JP", "--media-tools", media, "--graphics-backend", "Auto"], start.ArgumentList);
        Assert.True(start.RedirectStandardOutput);
        Assert.True(start.RedirectStandardError);

        Ff9Launch continuation = Ff9Launch.Prepare(game, "JP", save);
        ProcessStartInfo resume = GameInstallationSelection.CreateFf9StartInfo(root, continuation, media, GraphicsBackend.Vulkan, redirectOutput: false);
        Assert.Equal(["--ff9", "--game-dir", game, "--language", "GR", "--resume", save, "--media-tools", media, "--graphics-backend", "Vulkan"], resume.ArgumentList);
        Assert.False(resume.RedirectStandardOutput);
        Assert.False(resume.RedirectStandardError);
        Assert.Equal(start.FileName, resume.FileName);
        Assert.Equal(Path.Combine(root, "Data"), resume.WorkingDirectory);
        Assert.Equal("JP", newGame.Language);
    }

    [Fact]
    public void LauncherContinueReopensTheWritableQuickSlotAndPassesLocalAchievementsToOtherWorlds()
    {
        Ff9Launch continuation = new(root, "UK", ApplicationPaths.Current.Ff9QuickSave);
        ProcessStartInfo start = GameInstallationSelection.CreateFf9StartInfo(root, continuation, root, GraphicsBackend.Auto, achievementsLocalOnly: true);
        Assert.Contains("--continue", start.ArgumentList);
        Assert.DoesNotContain("--resume", start.ArgumentList);
        Assert.Contains("--achievements-local-only", start.ArgumentList);
        ProcessStartInfo normal = GameInstallationSelection.CreateFf9StartInfo(root, continuation, root, GraphicsBackend.Auto);
        Assert.DoesNotContain("--achievements-local-only", normal.ArgumentList);
    }

    [Fact]
    public void InvalidQuickSaveDoesNotStartANewGame()
    {
        string save = Path.Combine(root, "quick.ffsave");
        Assert.Throws<FileNotFoundException>(() => Ff9Launch.Prepare(root, "US", save));
        File.WriteAllText(save, "{");
        Assert.Throws<JsonException>(() => Ff9Launch.Prepare(root, "US", save));
        File.WriteAllText(save, """{"Version":1,"Language":"de"}""");
        Assert.Throws<InvalidDataException>(() => Ff9Launch.Prepare(root, "US", save));
    }

    [Fact]
    public void Ff9SettingsAreOptionalAndIndependentOfBothEarlierGames()
    {
        string path = Path.Combine(root, "launcher.json");
        File.WriteAllText(path, """{"LastGameDirectory":"eight","ResourceLanguage":"fr","Ff7GameDirectory":"seven","Ff7ResourceLanguage":"en"}""");
        LauncherSettings original = LauncherSettings.Load(path);
        Assert.Null(original.Ff9GameDirectory);
        Assert.Null(original.Ff9ResourceLanguage);
        LauncherSettings updated = original with { Ff9GameDirectory = "nine", Ff9ResourceLanguage = "FR" };
        updated.Save(path);
        Assert.Equal(updated, LauncherSettings.Load(path));
        Assert.Equal(original, LauncherSettings.Load(path) with { Ff9GameDirectory = null, Ff9ResourceLanguage = null });
    }

    [Fact]
    public async Task SelectionRequiresTheInstalledPluginAndKeepsModProfilesSeparate()
    {
        string data = Directory.CreateDirectory(Path.Combine(root, "x64", "FF9_Data")).FullName;
        Directory.CreateDirectory(Path.Combine(data, "Managed"));
        Directory.CreateDirectory(Path.Combine(data, "Plugins"));
        File.WriteAllText(Path.Combine(data, "Managed", "Assembly-CSharp.dll"), "");
        File.WriteAllText(Path.Combine(data, "resources.assets"), "");
        string plugin = Path.Combine(data, "Plugins", "FF9SpecialEffectPlugin.dll");
        Assert.Equal(Path.GetRelativePath(root, plugin), Ff9Launch.MissingResource(root));

        await fixture.Session.Dispatch(async () =>
        {
            LauncherWindow window = new();
            try
            {
                ComboBox game = Get<ComboBox>(window, "selectedGame");
                game.SelectedIndex = (int)LauncherGame.Ff9;
                window.SetFf9Languages("JP");
                Assert.True(await window.PopulateFf9InstallationsAsync(() => LauncherWindow.InstallationChoices(root, []), TestContext.Current.CancellationToken));
                Button play = Get<Button>(window, "startFf9");
                Assert.True(play.IsVisible);
                Assert.False(play.IsEnabled);
                Assert.False(Get<Button>(window, "play").IsVisible);
                Assert.False(Get<Button>(window, "startFf7").IsVisible);
                var profile = Assert.IsType<LauncherWindow.LauncherModProfile>(window.SelectedModProfile);
                Assert.Equal("FFIX", profile.Edition);
                Assert.True(profile.IsCompatible(Mods.ModFormat.MemoriaIX));
                Assert.False(profile.IsCompatible(Mods.ModFormat.SeventhHeaven));
                Assert.False(profile.IsCompatible(Mods.ModFormat.Junction));
                if (OperatingSystem.IsWindows() && HostPlatforms.IsSupportedArchitecture)
                {
                    Assert.Contains("FF9SpecialEffectPlugin.dll", Get<TextBlock>(window, "ff9Status").Text);
                }
                else
                {
                    Assert.Equal(Ui.Get("Ff9.Platform"), Get<TextBlock>(window, "ff9Status").Text);
                }
                CheckBox resume = Get<CheckBox>(window, "continueFf9");
                ComboBox languages = Get<ComboBox>(window, "ff9ResourceLanguage");
                Assert.Equal(7, languages.ItemCount);
                resume.IsChecked = true;
                Assert.False(languages.IsEnabled);
                resume.IsChecked = false;
                Assert.True(languages.IsEnabled);
                Assert.Equal(Ui.Get("Mods.LanguageNameJapanese"), languages.SelectedItem?.ToString());
            }
            finally
            {
                window.Close();
            }
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task DelayedDiscoveryLeavesTheManualInstallationAndLanguageSelected()
    {
        string manual = Directory.CreateDirectory(Path.Combine(root, "manual")).FullName;
        await fixture.Session.Dispatch(async () =>
        {
            LauncherWindow window = new();
            using ManualResetEventSlim release = new(false);
            try
            {
                int uiThread = Environment.CurrentManagedThreadId;
                TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
                Task<bool> delayed = window.PopulateFf9InstallationsAsync(() =>
                {
                    started.SetResult();
                    Assert.NotEqual(uiThread, Environment.CurrentManagedThreadId);
                    Assert.True(release.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
                    return LauncherWindow.InstallationChoices(null, [new GameInstallation(root, "Steam")]);
                }, TestContext.Current.CancellationToken);
                await started.Task.WaitAsync(TestContext.Current.CancellationToken);
                window.SetFf9Languages("JP");
                Assert.True(await window.PopulateFf9InstallationsAsync(() => LauncherWindow.InstallationChoices(manual, []), TestContext.Current.CancellationToken));
                release.Set();
                Assert.False(await delayed);
                ComboBox choices = Get<ComboBox>(window, "ff9Installations");
                Assert.Equal(manual, Assert.IsType<GameInstallation>(choices.SelectedItem).Directory);
                Assert.Equal(Ui.Get("Mods.LanguageNameJapanese"), Get<ComboBox>(window, "ff9ResourceLanguage").SelectedItem?.ToString());
            }
            finally
            {
                release.Set();
                window.Close();
            }
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task InstalledFf9CanStartAndResumeWithoutOtherGames()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "Configure MEMORIA_FF9_GAME_DIR for the installed FFIX launch check.");
        Assert.Null(Ff9Launch.MissingResource(directory));
        string path = Path.Combine(root, "quick.ffsave");
        using Ff9Resources resources = new(directory, "FR");
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Save(path);
        Ff9Launch request = Ff9Launch.Prepare(directory, "US", path);
        Assert.Equal("FR", request.Language);
        using Ff9Resources loaded = new(request.Directory, request.Language);
        Ff9Session restored = Ff9Session.Restore(loaded, File.ReadAllBytes(request.ResumePath!));
        Assert.Equal(session.Field.Id, restored.Field.Id);
        restored.Tick(default);
        Assert.True(restored.Progress.Ticks > session.Progress.Ticks);

        await fixture.Session.Dispatch(async () =>
        {
            LauncherWindow window = new();
            try
            {
                Get<ComboBox>(window, "selectedGame").SelectedIndex = (int)LauncherGame.Ff9;
                string detected = Environment.GetEnvironmentVariable("MEMORIA_FF9_OTHER_GAME_DIR") ?? root;
                window.SetFf9Languages("FR");
                Assert.True(await window.PopulateFf9InstallationsAsync(() => LauncherWindow.InstallationChoices(null, [new GameInstallation(detected, "Steam")]), TestContext.Current.CancellationToken));
                ComboBox choices = Get<ComboBox>(window, "ff9Installations");
                Assert.Equal(detected, Assert.IsType<GameInstallation>(choices.SelectedItem).Directory);
                GameInstallation[] existing = choices.Items.Cast<GameInstallation>().ToArray();
                Assert.True(await window.PopulateFf9InstallationsAsync(() => LauncherWindow.InstallationChoices(directory, existing), TestContext.Current.CancellationToken));
                Assert.Equal(OperatingSystem.IsWindows() && HostPlatforms.IsSupportedArchitecture, Get<Button>(window, "startFf9").IsEnabled);
                Assert.Equal(directory, Assert.IsType<GameInstallation>(choices.SelectedItem).Directory);
                Assert.Equal(2, choices.ItemCount);
                var profile = Assert.IsType<LauncherWindow.LauncherModProfile>(window.SelectedModProfile);
                Assert.Equal("FFIX", profile.Edition);
                Assert.True(profile.IsCompatible(Mods.ModFormat.MemoriaIX));
                Assert.False(profile.IsCompatible(Mods.ModFormat.SeventhHeaven));
                Assert.False(profile.IsCompatible(Mods.ModFormat.Junction));
            }
            finally
            {
                window.Close();
            }
        }, TestContext.Current.CancellationToken);
    }

    private static T Get<T>(LauncherWindow window, string name) => (T)typeof(LauncherWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;

    public void Dispose()
    {
        Directory.Delete(root, true);
    }
}
