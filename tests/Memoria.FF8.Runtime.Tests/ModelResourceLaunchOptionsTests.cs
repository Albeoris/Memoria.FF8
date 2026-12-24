using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Tests;

[CollectionDefinition("FFVII launch environment", DisableParallelization = true)]
public sealed class Ff7LaunchEnvironmentCollection;

[Collection("FFVII launch environment")]
public sealed class ModelResourceLaunchOptionsTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ff7OnlyLaunchUsesSelectedGameForGameRelativeMods(bool staleFf8)
    {
        string? configured = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? legacy = Environment.GetEnvironmentVariable("FF8_GAME_DIRECTORY");
        string? configuredFf7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        DirectoryInfo settings = Directory.CreateTempSubdirectory("memoria-ff7-");
        try
        {
            string ff7 = settings.CreateSubdirectory("Final Fantasy VII").FullName;
            string? ff8 = staleFf8 ? Path.Combine(settings.FullName, "removed") : null;
            Environment.SetEnvironmentVariable("MEMORIA_FF8_GAME_DIR", ff8);
            Environment.SetEnvironmentVariable("FF8_GAME_DIRECTORY", null);
            Environment.SetEnvironmentVariable("MEMORIA_FF7_GAME_DIR", null);
            string settingsPath = (ApplicationPaths.Current with { Configuration = settings.FullName }).LauncherSettings;
            new LauncherSettings(Ff7GameDirectory: ff7) { ModLocation = ModInstallationLocation.Game }.Save(settingsPath);
            LaunchOptions options = LaunchOptions.Parse(["--settings-dir", settings.FullName, "--ff7-debug"]);
            Assert.Equal(ff8 ?? string.Empty, options.GameDirectory);
            Assert.Equal(ff7, options.Ff7GameDirectory);
            Assert.Equal(Path.Combine(ff7, "Mods"), options.ModLocations?.Primary);
        }
        finally
        {
            Environment.SetEnvironmentVariable("MEMORIA_FF8_GAME_DIR", configured);
            Environment.SetEnvironmentVariable("FF8_GAME_DIRECTORY", legacy);
            Environment.SetEnvironmentVariable("MEMORIA_FF7_GAME_DIR", configuredFf7);
            settings.Delete(recursive: true);
        }
    }

    [Fact]
    public void Ff7ResourcesRemainSeparateFromFf8GameplayAndModels()
    {
        string primary = Path.Combine(Path.GetTempPath(), "FF8 primary");
        string secondary = Path.Combine(Path.GetTempPath(), "FF7 resources");
        string models = Path.Combine(Path.GetTempPath(), "FF8 models");
        LaunchOptions options = LaunchOptions.Parse(["--game-dir", primary, "--ff7-game-dir", secondary, "--model-source-dir", models, "--resource-language", "it", "--ff7-resource-language", "JP"]);
        Assert.Equal(Path.GetFullPath(primary), options.GameDirectory);
        Assert.Equal(Path.GetFullPath(secondary), options.Ff7GameDirectory);
        Assert.Equal(Path.GetFullPath(models), options.ModelSourceDirectory);
        Assert.Equal("it", options.ResourceLanguage);
        Assert.Equal("ja", options.Ff7ResourceLanguage);
        Assert.Equal(SceneKind.Title, options.InitialState.Scene);
        Assert.Throws<ArgumentException>(() => LaunchOptions.Parse(["--ff7-game-dir"]));
        Assert.Throws<ArgumentException>(() => LaunchOptions.Parse(["--ff7-resource-language", "it"]));
        Assert.Throws<ArgumentException>(() => LaunchOptions.Parse(["--ff7-resource-language"]));
    }

    [Fact]
    public void DirectLaunchUsesTheSavedFf7SelectionUnlessExplicitlyOverridden()
    {
        const string variable = "MEMORIA_FF7_GAME_DIR";
        string? original = Environment.GetEnvironmentVariable(variable);
        DirectoryInfo settings = Directory.CreateTempSubdirectory("memoria-launch-");
        try
        {
            string saved = Path.Combine(settings.FullName, "Saved FF7 resources");
            string environment = Path.Combine(settings.FullName, "Environment FF7 resources");
            string commandLine = Path.Combine(settings.FullName, "Command line FF7 resources");
            string settingsPath = (ApplicationPaths.Current with { Configuration = settings.FullName }).LauncherSettings;
            new LauncherSettings(Ff7GameDirectory: saved) { Ff7ResourceLanguage = "ja" }.Save(settingsPath);

            Environment.SetEnvironmentVariable(variable, null);
            LaunchOptions direct = LaunchOptions.Parse(["--settings-dir", settings.FullName]);
            Assert.Equal(saved, direct.Ff7GameDirectory);
            Assert.Equal("ja", direct.Ff7ResourceLanguage);
            Assert.Equal("de", LaunchOptions.Parse(["--settings-dir", settings.FullName, "--ff7-resource-language", "de"]).Ff7ResourceLanguage);
            Assert.Null(LaunchOptions.Parse(["--settings-dir", settings.FullName, "--ff7-resource-language", "auto"]).Ff7ResourceLanguage);
            Assert.False(direct.Ff7Debug);
            Assert.Equal(SceneKind.Title, direct.InitialState.Scene);

            Environment.SetEnvironmentVariable(variable, environment);
            Assert.Equal(environment, LaunchOptions.Parse(["--settings-dir", settings.FullName]).Ff7GameDirectory);
            Assert.Equal(commandLine, LaunchOptions.Parse(["--settings-dir", settings.FullName, "--ff7-game-dir", commandLine]).Ff7GameDirectory);

            Environment.SetEnvironmentVariable(variable, null);
            new LauncherSettings().Save(settingsPath);
            Assert.Null(LaunchOptions.Parse(["--settings-dir", settings.FullName]).Ff7GameDirectory);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, original);
            settings.Delete(recursive: true);
        }
    }

    [Fact]
    public void ModelSourceDoesNotReplaceGameplayDirectoryOrLanguage()
    {
        string primary = Path.Combine(Path.GetTempPath(), "Primary game");
        string models = Path.Combine(Path.GetTempPath(), "Model resources");
        LaunchOptions options = LaunchOptions.Parse(["--game-dir", primary, "--model-source-dir", models, "--resource-language", "fr"]);
        Assert.Equal(Path.GetFullPath(primary), options.GameDirectory);
        Assert.Equal(Path.GetFullPath(models), options.ModelSourceDirectory);
        Assert.Equal("fr", options.ResourceLanguage);
        Assert.Throws<ArgumentException>(() => LaunchOptions.Parse(["--model-source-dir"]));
    }
}
