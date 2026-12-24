using Memoria.FF8.Platform;
using System.Diagnostics;
using System.Net.Http;
using Memoria.FF8;
using Memoria.FF8.Resources;

namespace Memoria.Launcher.Tests;

public sealed class LauncherTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "Memoria.Launcher.Tests", Guid.NewGuid().ToString("N"));

    public LauncherTests()
    {
        Directory.CreateDirectory(directory);
    }

    [Fact]
    public void Ff7DebugUsesTheSharedHostArgumentsAndKeepsTheTitleDefault()
    {
        string secondary = Path.Combine(directory, "FF7 resources");
        string media = Path.Combine(directory, "media tools");
        ProcessStartInfo normal = GameInstallationSelection.CreateStartInfo(directory, directory, true, media, Memoria.FF8.Platform.GraphicsBackend.Vulkan, ff7GameDirectory: secondary);
        ProcessStartInfo debug = GameInstallationSelection.CreateStartInfo(directory, directory, true, media, Memoria.FF8.Platform.GraphicsBackend.Vulkan, ff7GameDirectory: secondary, ff7Debug: true);
        Assert.Equal(normal.FileName, debug.FileName);
        Assert.Equal(normal.WorkingDirectory, debug.WorkingDirectory);
        Assert.Equal(normal.ArgumentList.Append("--ff7-debug").Order(), debug.ArgumentList.Order());
        Assert.DoesNotContain("--ff7-new-game", debug.ArgumentList);
        Assert.False(debug.UseShellExecute);
        Assert.True(debug.RedirectStandardOutput && debug.RedirectStandardError);
        Assert.Throws<ArgumentException>(() => GameInstallationSelection.CreateStartInfo(directory, directory, ff7Debug: true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ff7CanStartAloneWithNoInheritedFf8Selection(bool redirectOutput)
    {
        string ff7 = Path.Combine(directory, "English Steam 2013");
        ProcessStartInfo start = GameInstallationSelection.CreateStartInfo(directory, null, resourceLanguage: "de", modelSourceDirectory: Path.Combine(directory, "stale"), redirectOutput: redirectOutput, ff7GameDirectory: ff7, ff7Debug: true, ff7ResourceLanguage: "en");

        Assert.Equal(Path.Combine(directory, "Data"), start.WorkingDirectory);
        Assert.Equal(redirectOutput, start.RedirectStandardOutput);
        Assert.Equal(redirectOutput, start.RedirectStandardError);
        Assert.Contains("--ff7-debug", start.ArgumentList);
        Assert.Equal(ff7, start.ArgumentList[start.ArgumentList.IndexOf("--ff7-game-dir") + 1]);
        Assert.Equal("en", start.ArgumentList[start.ArgumentList.IndexOf("--ff7-resource-language") + 1]);
        Assert.DoesNotContain("--game-dir", start.ArgumentList);
        Assert.DoesNotContain("--resource-language", start.ArgumentList);
        Assert.DoesNotContain("--model-source-dir", start.ArgumentList);
        Assert.DoesNotContain("--ff7-new-game", start.ArgumentList);
        Assert.False(start.Environment.ContainsKey("MEMORIA_FF8_GAME_DIR"));
        Assert.False(start.Environment.ContainsKey("FF8_GAME_DIRECTORY"));
        Assert.False(start.Environment.ContainsKey("MEMORIA_FF8_MODEL_SOURCE_DIR"));
        Assert.Throws<ArgumentNullException>(() => GameInstallationSelection.CreateStartInfo(directory, null, ff7GameDirectory: ff7));
        Assert.Throws<ArgumentException>(() => GameInstallationSelection.CreateStartInfo(directory, null, ff7Debug: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ff7ConfigurationPersistsAndDoesNotReplaceFf8Launch(bool ff7Debug)
    {
        string secondary = Path.Combine(directory, "FF7 resources");
        string settingsPath = Path.Combine(directory, "ff7-launcher.json");
        new LauncherSettings(directory, ResourceLanguage: "de", Ff7GameDirectory: secondary) { Ff7ResourceLanguage = "fr" }.Save(settingsPath);
        LauncherSettings settings = LauncherSettings.Load(settingsPath);
        Assert.Equal(directory, settings.LastGameDirectory);
        Assert.Equal(secondary, settings.Ff7GameDirectory);
        Assert.Equal("de", settings.ResourceLanguage);
        Assert.Equal("fr", settings.Ff7ResourceLanguage);
        ProcessStartInfo start = GameInstallationSelection.CreateStartInfo(directory, settings.LastGameDirectory!, resourceLanguage: settings.ResourceLanguage, ff7GameDirectory: settings.Ff7GameDirectory, ff7Debug: ff7Debug, ff7ResourceLanguage: settings.Ff7ResourceLanguage);
        Assert.Equal(Path.GetFullPath(directory), start.ArgumentList[start.ArgumentList.IndexOf("--game-dir") + 1]);
        Assert.Equal(Path.GetFullPath(secondary), start.ArgumentList[start.ArgumentList.IndexOf("--ff7-game-dir") + 1]);
        Assert.Equal("de", start.ArgumentList[start.ArgumentList.IndexOf("--resource-language") + 1]);
        Assert.Equal("fr", start.ArgumentList[start.ArgumentList.IndexOf("--ff7-resource-language") + 1]);
        Assert.Equal(ff7Debug, start.ArgumentList.Contains("--ff7-debug"));
        Assert.Contains("Memoria.FF8", Path.GetFileName(start.FileName));
        Assert.False(start.Environment.ContainsKey("MEMORIA_FF7_GAME_DIR"));
    }

    [Fact]
    public void AutomaticFf7LanguageKeepsOlderSettingsAndIgnoresAChoiceWithoutAnInstallation()
    {
        string settingsPath = Path.Combine(directory, "ff7-launcher.json");
        File.WriteAllText(settingsPath, "{\"LastGameDirectory\":\"primary\"}");
        LauncherSettings settings = LauncherSettings.Load(settingsPath);
        Assert.Null(settings.Ff7GameDirectory);
        Assert.Null(settings.Ff7ResourceLanguage);
        settings.Save(settingsPath);
        Assert.DoesNotContain("Ff7ResourceLanguage", File.ReadAllText(settingsPath), StringComparison.Ordinal);

        ProcessStartInfo standalone = GameInstallationSelection.CreateStartInfo(directory, directory, ff7ResourceLanguage: "fr");
        Assert.DoesNotContain("--ff7-game-dir", standalone.ArgumentList);
        Assert.DoesNotContain("--ff7-resource-language", standalone.ArgumentList);

        ProcessStartInfo automatic = GameInstallationSelection.CreateStartInfo(directory, directory, ff7GameDirectory: directory);
        Assert.Contains("--ff7-game-dir", automatic.ArgumentList);
        Assert.DoesNotContain("--ff7-resource-language", automatic.ArgumentList);
    }

    [Fact]
    public void LauncherInstanceIdentityPreservesUnixPackagePathCase()
    {
        string first = UpdateInstaller.MutexName(Path.Combine(directory, "Game"));
        string second = UpdateInstaller.MutexName(Path.Combine(directory, "game"));
        Assert.Equal(OperatingSystem.IsWindows(), first == second);
    }

    [Fact]
    public void PortableSteamDiscoveryUsesLibraryDescriptorsWithoutRegistryAccess()
    {
        string game = CreateSteamInstallation("39150", false);
        string root = Path.Combine(directory, "Steam library");
        File.WriteAllText(Path.Combine(root, "steamapps", "appmanifest_39150.acf"), "\"AppState\" { \"appid\" \"39150\" \"Universe\" \"1\" \"name\" \"FINAL FANTASY VIII\" \"installdir\" \"Game files\" }");
        string escapedRoot = root.Replace("\\", "\\\\");
        File.WriteAllText(Path.Combine(root, "steamapps", "libraryfolders.vdf"), $"\"libraryfolders\" {{ \"0\" {{ \"path\" \"{escapedRoot}\" \"apps\" {{ \"39150\" \"0\" }} }} }}");
        List<string> warnings = [];
        GameInstallation installation = Assert.Single(GameInstallationDiscovery.FindSteamInstallations([root], warnings.Add, TestContext.Current.CancellationToken));
        Assert.Equal(game, installation.Directory);
        Assert.Empty(warnings);
    }

    [Fact]
    public void DiscoveryHonorsCancellationBeforeInspectingTheHost()
    {
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => GameInstallationDiscovery.Find(_ => throw new InvalidOperationException("Discovery must not start."), cancellation.Token));
    }

    [Fact]
    public void PlatformCapabilitiesRequireASupportedX64DesktopOrAppleSilicon()
    {
        bool desktop = OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();
        System.Runtime.InteropServices.Architecture architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture;
        bool x64 = desktop && architecture == System.Runtime.InteropServices.Architecture.X64;
        bool appleSilicon = OperatingSystem.IsMacOS() && architecture == System.Runtime.InteropServices.Architecture.Arm64;
        Assert.Equal(x64 || appleSilicon, LauncherCapabilities.CanUpdate);
        Assert.Equal(x64 || appleSilicon, LauncherCapabilities.CanLaunchGame);
        Assert.Contains("x64", LauncherCapabilities.GameStatus);
        Assert.Contains("another operating system cannot be installed", LauncherCapabilities.UpdateStatus);
    }

    [Fact]
    public void PathIdentityMatchesHostFileSystem()
    {
        Assert.Equal(OperatingSystem.IsWindows(), LauncherCapabilities.PathComparer.Equals("Game", "game"));
    }

    [Fact]
    public void LastUsedInstallationIsFirstAndNotDuplicated()
    {
        string other = Path.Combine(directory, "Other");
        Directory.CreateDirectory(other);

        string duplicate = OperatingSystem.IsWindows() ? directory.ToUpperInvariant() : directory;
        IReadOnlyList<GameInstallation> result = GameInstallationSelection.Order(directory, [new GameInstallation(other, "Steam"), new GameInstallation(duplicate + Path.DirectorySeparatorChar, "Detected")]);

        Assert.Equal(2, result.Count);
        Assert.Equal("Last used", result[0].Release);
        Assert.Equal(directory, result[0].Directory);
        Assert.Equal(other, result[1].Directory);
    }

    [Fact]
    public void MissingLastUsedInstallationFallsBackToDiscovery()
    {
        IReadOnlyList<GameInstallation> result = GameInstallationSelection.Order(Path.Combine(directory, "Gone"), [new GameInstallation(directory, "Steam")]);

        Assert.Single(result);
        Assert.Equal("Steam", result[0].Release);
    }

    [Fact]
    public void SettingsRoundTripAndCorruptSettingsRecover()
    {
        string settingsPath = Path.Combine(directory, "settings", "launcher.json");
        new LauncherSettings(directory).Save(settingsPath);

        Assert.Equal(directory, LauncherSettings.Load(settingsPath).LastGameDirectory);
        File.WriteAllText(settingsPath, "{broken");
        Assert.Null(LauncherSettings.Load(settingsPath).LastGameDirectory);
        Assert.Null(LauncherSettings.Load(Path.Combine(directory, "absent.json")).LastGameDirectory);
    }

    [Fact]
    public void CloseAfterLaunchIsOptInAndDoesNotPipeOutputToTheLauncher()
    {
        string settingsPath = Path.Combine(directory, "launcher.json");
        File.WriteAllText(settingsPath, "{}");
        Assert.False(LauncherSettings.Load(settingsPath).CloseAfterLaunch);

        new LauncherSettings(CloseAfterLaunch: true).Save(settingsPath);
        Assert.True(LauncherSettings.Load(settingsPath).CloseAfterLaunch);
        ProcessStartInfo start = GameInstallationSelection.CreateStartInfo(directory, directory, redirectOutput: false);
        Assert.False(start.RedirectStandardOutput);
        Assert.False(start.RedirectStandardError);
        Assert.Null(start.StandardOutputEncoding);
        Assert.Null(start.StandardErrorEncoding);
    }

    [Fact]
    public void ManageModsRequestsExplicitStartupNavigationForTheSelectedInstallation()
    {
        ProcessStartInfo normal = GameInstallationSelection.CreateStartInfo(directory, directory);
        ProcessStartInfo manage = GameInstallationSelection.CreateStartInfo(directory, directory, openModManager: true);
        Assert.DoesNotContain("--open-mod-manager", normal.ArgumentList);
        Assert.Contains("--open-mod-manager", manage.ArgumentList);
        Assert.Equal(normal.ArgumentList, manage.ArgumentList.Where(argument => argument != "--open-mod-manager"));
    }

    [Fact]
    public void LocalOnlySelectionSurvivesSettingsAndLaunch()
    {
        string settingsPath = Path.Combine(directory, "launcher.json");
        new LauncherSettings(directory, true).Save(settingsPath);
        Assert.True(LauncherSettings.Load(settingsPath).AchievementsLocalOnly);
        Assert.Contains("--achievements-local-only", GameInstallationSelection.CreateStartInfo(directory, directory, true).ArgumentList);
        Assert.DoesNotContain("--achievements-local-only", GameInstallationSelection.CreateStartInfo(directory, directory).ArgumentList);
    }

    [Fact]
    public void ResourceLanguageSelectionSurvivesSettingsAndLaunch()
    {
        string settingsPath = Path.Combine(directory, "launcher.json");
        new LauncherSettings(directory, true, "fr").Save(settingsPath);
        LauncherSettings settings = LauncherSettings.Load(settingsPath);
        Assert.Equal(directory, settings.LastGameDirectory);
        Assert.True(settings.AchievementsLocalOnly);
        Assert.Equal("fr", settings.ResourceLanguage);
        ProcessStartInfo start = GameInstallationSelection.CreateStartInfo(directory, directory, settings.AchievementsLocalOnly, graphicsBackend: GraphicsBackend.Vulkan, resourceLanguage: settings.ResourceLanguage);
        int argument = start.ArgumentList.IndexOf("--resource-language");
        Assert.True(argument >= 0);
        Assert.Equal("fr", start.ArgumentList[argument + 1]);
        Assert.Contains("--game-dir", start.ArgumentList);
        Assert.DoesNotContain("--mods-dir", start.ArgumentList);
        Assert.Contains("--media-tools", start.ArgumentList);
        Assert.Contains("--graphics-backend", start.ArgumentList);
        Assert.Contains("--achievements-local-only", start.ArgumentList);
    }

    [Fact]
    public void OlderSettingsAndAutoKeepInstalledResourceLanguage()
    {
        string settingsPath = Path.Combine(directory, "launcher.json");
        File.WriteAllText(settingsPath, "{\"AchievementsLocalOnly\":true}");
        LauncherSettings settings = LauncherSettings.Load(settingsPath);
        Assert.True(settings.AchievementsLocalOnly);
        Assert.Null(settings.ResourceLanguage);
        Assert.DoesNotContain("--resource-language", GameInstallationSelection.CreateStartInfo(directory, directory).ArgumentList);
        Assert.DoesNotContain("--resource-language", GameInstallationSelection.CreateStartInfo(directory, directory, resourceLanguage: "auto").ArgumentList);
    }

    [Fact]
    public void ModelResourceSelectionPersistsWithoutChangingTheGameplayInstallation()
    {
        string modelDirectory = Path.Combine(directory, "Other installation");
        string settingsPath = Path.Combine(directory, "model-source.json");
        new LauncherSettings(directory, false, "fr", modelDirectory).Save(settingsPath);
        LauncherSettings settings = LauncherSettings.Load(settingsPath);
        Assert.Equal(modelDirectory, settings.ModelSourceDirectory);
        ProcessStartInfo start = GameInstallationSelection.CreateStartInfo(directory, directory, resourceLanguage: settings.ResourceLanguage, modelSourceDirectory: settings.ModelSourceDirectory);
        Assert.Equal(Path.GetFullPath(directory), start.ArgumentList[start.ArgumentList.IndexOf("--game-dir") + 1]);
        Assert.Equal(Path.GetFullPath(modelDirectory), start.ArgumentList[start.ArgumentList.IndexOf("--model-source-dir") + 1]);
        Assert.Equal("fr", start.ArgumentList[start.ArgumentList.IndexOf("--resource-language") + 1]);
        Assert.False(start.Environment.ContainsKey("MEMORIA_FF8_MODEL_SOURCE_DIR"));
        File.WriteAllText(settingsPath, "{}");
        Assert.Null(LauncherSettings.Load(settingsPath).ModelSourceDirectory);
        Assert.DoesNotContain("--model-source-dir", GameInstallationSelection.CreateStartInfo(directory, directory).ArgumentList);
    }

    [Fact]
    public void ResourceLanguageLaunchArgumentIsNormalizedAndValidated()
    {
        ProcessStartInfo start = GameInstallationSelection.CreateStartInfo(directory, directory, resourceLanguage: "FR");
        Assert.Equal("fr", start.ArgumentList[start.ArgumentList.IndexOf("--resource-language") + 1]);
        Assert.Throws<ArgumentException>(() => GameInstallationSelection.CreateStartInfo(directory, directory, resourceLanguage: "unknown"));
    }

    [Fact]
    public void BackendOverridePreservesLaunchArguments()
    {
        ProcessStartInfo start = GameInstallationSelection.CreateStartInfo(directory, directory, true, directory, Memoria.FF8.Platform.GraphicsBackend.Vulkan);
        Assert.Contains("--game-dir", start.ArgumentList);
        Assert.DoesNotContain("--mods-dir", start.ArgumentList);
        Assert.Contains("--media-tools", start.ArgumentList);
        Assert.Contains("--achievements-local-only", start.ArgumentList);
        int argument = start.ArgumentList.IndexOf("--graphics-backend");
        Assert.True(argument >= 0);
        Assert.Equal("Vulkan", start.ArgumentList[argument + 1]);
        Assert.DoesNotContain("--graphics-backend", GameInstallationSelection.CreateStartInfo(directory, directory).ArgumentList);
    }

    [Theory]
    [InlineData("39150", false)]
    [InlineData("1026680", true)]
    public void ManualRememberedAndDiscoveredSelectionsResolveTheSameProduct(string appId, bool remastered)
    {
        string game = CreateSteamInstallation(appId, remastered);
        GamePlatformContext manual = new GameInstallation(game, "Selected folder").ResolvePlatformContext();
        GamePlatformContext remembered = GameInstallationSelection.Order(game, []).Single().ResolvePlatformContext();
        GamePlatformContext discovered = new GameInstallation(game, "Untrusted display text").ResolvePlatformContext();
        Assert.Equal(GameDistributionProvider.Steam, manual.Provider);
        Assert.Equal(appId, manual.ProductId);
        Assert.Equal(remastered ? GameDataEdition.Remastered : GameDataEdition.Classic, manual.ResourceEdition);
        Assert.Equal(manual.ProductId, remembered.ProductId);
        Assert.Equal(manual.ProductId, discovered.ProductId);
        Assert.True(manual.CanInitializeExternalBackend);
        Assert.Equal(GameIntegrationTransport.SteamApi, manual.Transport);
    }

    [Fact]
    public void LooseFolderAndDllNamesDoNotSelectSteam()
    {
        WriteEdition(directory, true);
        File.WriteAllText(Path.Combine(directory, "steam_api.dll"), "not platform evidence");
        File.WriteAllText(Path.Combine(directory, "Galaxy.dll"), "not platform evidence");
        GamePlatformContext context = GamePlatformContextResolver.Resolve(directory);
        Assert.Equal(GameDistributionProvider.Unknown, context.Provider);
        Assert.Null(context.ProductId);
        Assert.False(context.CanInitializeExternalBackend);
    }

    [Fact]
    public void GogProductDoesNotBecomeSteamWhenBothLibrariesExist()
    {
        WriteEdition(directory, true);
        File.WriteAllText(Path.Combine(directory, "goggame-1086370078.info"), "{\"gameId\":\"1086370078\"}");
        File.WriteAllText(Path.Combine(directory, "steam_api.dll"), "wrapper candidate");
        File.WriteAllText(Path.Combine(directory, "Galaxy.dll"), "Galaxy candidate");
        GamePlatformContext context = GamePlatformContextResolver.Resolve(directory);
        Assert.Equal(GameDistributionProvider.Gog, context.Provider);
        Assert.Equal("1086370078", context.ProductId);
        Assert.Equal(GameIntegrationTransport.None, context.Transport);
        Assert.False(context.CanInitializeExternalBackend);
        Assert.True(GamePlatformContextResolver.Resolve(directory, true).LocalOnly);
    }

    [Fact]
    public void ConflictingStorefrontMetadataAndWrongEditionRemainLocal()
    {
        string game = CreateSteamInstallation("1026680", true);
        File.WriteAllText(Path.Combine(game, "goggame-1086370078.info"), "{\"gameId\":\"1086370078\"}");
        GamePlatformContext conflict = GamePlatformContextResolver.Resolve(game);
        Assert.Equal(GameDistributionProvider.Unknown, conflict.Provider);
        Assert.Contains("Conflicting", conflict.Diagnostic);
        File.Delete(Path.Combine(game, "goggame-1086370078.info"));
        File.WriteAllText(Path.Combine(game, "FF8_EN.exe"), "");
        Assert.Equal(GameDistributionProvider.Unknown, GamePlatformContextResolver.Resolve(game).Provider);
    }

    [Theory]
    [InlineData("\"AppState\" { \"appid\" \"39150\" \"installdir\" \"Game files\"")]
    [InlineData("\"AppState\" { \"appid\" \"1026680\" \"installdir\" \"Game files\" }")]
    [InlineData("\"AppState\" { \"appid\" \"39150\" \"appid\" \"39150\" \"installdir\" \"Game files\" }")]
    public void MalformedOrConflictingSteamMetadataCannotSelectAProvider(string metadata)
    {
        string game = CreateSteamInstallation("39150", false);
        File.WriteAllText(Path.Combine(directory, "Steam library", "steamapps", "appmanifest_39150.acf"), metadata);
        Assert.Equal(GameDistributionProvider.Unknown, GamePlatformContextResolver.Resolve(game).Provider);
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("[]")]
    [InlineData("{\"gameId\":\"other-product\"}")]
    public void InvalidGogMetadataCannotEnableDelivery(string metadata)
    {
        WriteEdition(directory, true);
        File.WriteAllText(Path.Combine(directory, "goggame-1086370078.info"), metadata);
        GamePlatformContext context = GamePlatformContextResolver.Resolve(directory);
        Assert.Equal(GameDistributionProvider.Unknown, context.Provider);
        Assert.False(context.CanInitializeExternalBackend);
    }

    private string CreateSteamInstallation(string appId, bool remastered)
    {
        string steamApps = Path.Combine(directory, "Steam library", "steamapps");
        string game = Path.Combine(steamApps, "common", "Game files");
        Directory.CreateDirectory(game);
        WriteEdition(game, remastered);
        File.WriteAllText(Path.Combine(steamApps, $"appmanifest_{appId}.acf"), $"\"AppState\" {{ \"appid\" \"{appId}\" \"installdir\" \"Game files\" }}");
        return game;
    }

    private static void WriteEdition(string path, bool remastered)
    {
        foreach (string file in remastered ? new[] { "main.zzz", "other.zzz", "FFVIII_EN.exe.dat" } : new[] { "FF8_EN.exe" })
        {
            File.WriteAllText(Path.Combine(path, file), "");
        }
    }

    [Fact]
    public void LaunchArgumentsKeepPathsWithSpacesAsSeparateValues()
    {
        string package = Path.Combine(directory, "Memoria package");
        string game = Path.Combine(directory, "Game files");

        ProcessStartInfo result = GameInstallationSelection.CreateStartInfo(package, game);

        Assert.Equal(Path.Combine(package, "Data", Memoria.FF8.Platform.HostPlatforms.Current.ExecutableName("Memoria.FF8")), result.FileName);
        Assert.Equal(Path.Combine(package, "Data"), result.WorkingDirectory);
        Assert.Equal(new[] { "--game-dir", game, "--media-tools", MediaToolsInstallation.ResolveDirectory() }, result.ArgumentList);
        Assert.Equal(package, result.Environment[ApplicationInstallation.ModPackageDirectoryVariable]);
        string nextPackage = Path.Combine(directory, "Next release");
        Assert.Equal(nextPackage, GameInstallationSelection.CreateStartInfo(nextPackage, game).Environment[ApplicationInstallation.ModPackageDirectoryVariable]);
        Assert.False(result.UseShellExecute);
        Assert.True(result.RedirectStandardOutput);
        Assert.True(result.RedirectStandardError);
        Assert.True(result.CreateNoWindow);
    }

    [Fact]
    public async Task ValidInstalledMediaToolsAreReusedWithoutNetworkOrConsent()
    {
        using HttpClient client = new(new OfflineHandler());
        MediaToolsInstallation installation = new(client, new FfmpegDownloadOptions(new Uri("https://example.invalid/"), "ffmpeg-win64-lgpl.zip"), validate: path => Task.FromResult(path == directory));

        bool ready = await installation.EnsureAsync(directory, _ => throw new InvalidOperationException("Installed tools must not request download consent."), _ => throw new InvalidOperationException("Installed tools must not report download progress."), cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(ready);
    }

    [Fact]
    public void ValidationRejectsUnsupportedAndIncompleteInstallations()
    {
        Assert.Contains("English Steam (2013)", GameInstallationSelection.ValidateForEngine(directory));
        File.WriteAllText(Path.Combine(directory, "FF8_EN.exe"), "");
        Assert.Contains("main.fs", GameInstallationSelection.ValidateForEngine(directory));
        string data = Path.Combine(directory, "Data", "lang-en");
        Directory.CreateDirectory(data);
        foreach (string archive in new[] { "main", "menu", "field", "battle", "world", "magic" })
        {
            foreach (string extension in new[] { ".fs", ".fi", ".fl" })
            {
                File.WriteAllText(Path.Combine(data, archive + extension), "");
            }
        }
        Assert.Null(GameInstallationSelection.ValidateForEngine(directory));
        File.Delete(Path.Combine(data, "field.fi"));
        Assert.Contains("field.fi", GameInstallationSelection.ValidateForEngine(directory));
    }

    [Fact]
    public void RemasteredInstallationAllowsTheGuestImageToComeFromArchives()
    {
        foreach (string file in new[] { "main.zzz", "other.zzz", "FFVIII_EFIGS.dll" })
        {
            File.WriteAllText(Path.Combine(directory, file), "");
        }

        Assert.Null(GameInstallationSelection.ValidateForEngine(directory));
        Assert.False(File.Exists(Path.Combine(directory, "FFVIII_EN.exe.dat")));
        Assert.False(File.Exists(Path.Combine(directory, "FF8_EN.exe")));
        Assert.False(Directory.Exists(Path.Combine(directory, "Data")));
    }

    [Theory]
    [InlineData("main.zzz")]
    [InlineData("other.zzz")]
    [InlineData("FFVIII_EFIGS.dll")]
    public void RemasteredValidationNamesEachMissingRequiredFile(string missing)
    {
        foreach (string file in new[] { "main.zzz", "other.zzz", "FFVIII_EFIGS.dll" })
        {
            if (file != missing)
            {
                File.WriteAllText(Path.Combine(directory, file), "");
            }
        }

        string error = Assert.IsType<string>(GameInstallationSelection.ValidateForEngine(directory));

        Assert.Contains("Remastered", error);
        Assert.Contains(missing, error);
    }

    public void Dispose()
    {
        Directory.Delete(directory, true);
    }

    private sealed class OfflineHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Installed tools must not access the network.");
        }
    }
    [Theory]
    [InlineData(HostPlatform.Windows, "Memoria.FF8.exe")]
    [InlineData(HostPlatform.Linux, "Memoria.FF8")]
    [InlineData(HostPlatform.MacOS, "Memoria.FF8")]
    public void LaunchFactoryPassesPackageAndConfigurationToThePlatformExecutable(HostPlatform platform, string executable)
    {
        string package = Path.Combine(directory, "package.app", "Contents", "MacOS");
        string configuration = Path.Combine(directory, "user configuration");
        ProcessStartInfo start = GameInstallationSelection.CreateStartInfo(package, directory, hostPlatform: platform, configurationDirectory: configuration);
        Assert.Equal(Path.Combine(package, "Data", executable), start.FileName);
        Assert.Equal(package, start.Environment[ApplicationInstallation.ModPackageDirectoryVariable]);
        Assert.Equal("--settings-dir", start.ArgumentList[2]);
        Assert.Equal(configuration, start.ArgumentList[3]);
        Assert.Equal(Path.Combine(package, "Data"), start.WorkingDirectory);
    }
}
