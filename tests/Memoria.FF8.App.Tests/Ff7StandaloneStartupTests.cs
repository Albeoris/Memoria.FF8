using System.Text.Json;
using Memoria.FF7.Runtime;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7StandaloneStartupTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [Trait("Category", "GameplayRegression")]
    public void SetupErrorsAreAcknowledgedOnlyAfterADisplayedDialog(bool interactive, bool shown)
    {
        string receipt = TestResources.ArtifactFile(Guid.NewGuid().ToString("N"));
        using StringWriter errors = new();
        using SeventhHeavenMount mount = new();
        GameSetupException failure = Assert.Throws<GameSetupException>(() => GameInstallationCheck.OpenFf7(new LaunchOptions { Ff7GameDirectory = null }, mount));
        string? displayed = null;
        int exitCode = Program.ReportSetupProblem(failure.Message, interactive, message =>
        {
            displayed = message;
            return shown;
        }, receipt, errors);
        Assert.Contains("Final Fantasy VII", failure.Message);
        Assert.DoesNotContain("Final Fantasy VIII", failure.Message);
        Assert.Equal(interactive ? failure.Message : null, displayed);
        Assert.Equal(failure.Message, errors.ToString().Trim());
        Assert.Equal(shown ? 0 : 1, exitCode);
        Assert.Equal(shown, File.Exists(receipt));
        if (shown)
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(receipt));
            Assert.True(document.RootElement.GetProperty("setupHandled").GetBoolean());
            Assert.False(document.RootElement.GetProperty("graphicsInitialization").GetBoolean());
            Assert.Equal(Environment.ProcessId, document.RootElement.GetProperty("processId").GetInt32());
        }
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void OnlySavesWithGuestDataOrAppearanceMappingsRequireFf8()
    {
        LaunchOptions options = new() { GameDirectory = string.Empty };
        CombinedSessionSave standalone = new() { ActiveGame = SessionGame.Ff7, Ff7 = CrossoverSaveAdapterTests.Ff7Fixture() };
        GameInstallationCheck.CheckFf7Save(options, standalone);
        CombinedSessionSave mixed = standalone with { Ff8Payload = [1], Ff8PayloadFormat = "test" };
        GameSetupException failure = Assert.Throws<GameSetupException>(() => GameInstallationCheck.CheckFf7Save(options, mixed));
        Assert.Contains("This save", failure.Message);
        Assert.Contains("Final Fantasy VIII", failure.Message);
        Assert.Throws<GameSetupException>(() => GameInstallationCheck.CheckFf7Save(options, standalone with { Mappings = [new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, Ff7ModelAppearance.GeneralFieldProfileVersion)] }));
    }

    [Fact]
    public void InstalledFf7DoesNotOpenAnInvalidOptionalFf8Folder()
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7), "Select an installed FFVII game.");
        string directory = TestResources.ArtifactFile("invalid-optional-installation");
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, "main.zzz"), [1, 2]);
        LaunchOptions options = new() { Ff7GameDirectory = ff7, Ff7ResourceLanguage = "en", GameDirectory = directory, ModsDirectory = Path.Combine(directory, "Mods") };
        using SeventhHeavenMount mount = new();
        var selected = GameInstallationCheck.OpenFf7(options, mount);
        Assert.Equal("en", selected.Installation.Language);
        Assert.Throws<GameSetupException>(() => GameInstallationCheck.RequireFf8(options, "Switching worlds requires Final Fantasy VIII."));
    }

    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_GAME_DIR")]
    public void WorldTravelAcceptsTheSelectedFf8Edition(string variable)
    {
        string? directory = Environment.GetEnvironmentVariable(variable);
        Assert.SkipUnless(Directory.Exists(directory), "Select the corresponding installed FFVIII game.");
        Assert.Equal(directory, GameInstallationCheck.RequireFf8(new LaunchOptions { GameDirectory = directory! }, "Switching worlds requires Final Fantasy VIII."));
    }
}
