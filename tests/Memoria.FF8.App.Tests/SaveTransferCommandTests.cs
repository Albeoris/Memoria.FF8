using Memoria.FF8.Runtime;
using Memoria.FF8.Events;

namespace Memoria.FF8.App.Tests;

public sealed class SaveTransferCommandTests : IDisposable
{
    [Fact]
    public void FfNxSourceKernelFingerprintIsAnImportOnlyDigest()
    {
        string digest = new('a', 64);
        SaveTransferCommand.Options options = SaveTransferCommand.Parse(["source.ff8", "--output", "new.json", "--source-kernel-sha256", digest], true);
        Assert.Equal(digest, options.SourceKernelSha256);
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse(["source.ff8", "--output", "new.json", "--source-kernel-sha256", "kernel.bin"], true));
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse(["source.ff8", "--output", "new.json", "--source-kernel-sha256", digest, "--source-kernel-sha256", digest], true));
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse(["source.json", "--output", "export.ff8", "--source-kernel-sha256", digest], false));
    }

    private readonly string directory = Path.Combine(Path.GetTempPath(), "Memoria.FF8-save-transfer-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(3, 0)]
    [InlineData(4, 0)]
    [InlineData(11, 10)]
    public void Original_export_allows_expanded_battle_preferences_without_additional_members(int capacity, int additionalEnemies)
    {
        GameSession session = GameSession.CreateColdProcess();
        session.StartNewGame();
        GameState state = session.State with
        {
            GameplayPreferences = session.State.GameplayPreferences with { BattleAllyCount = capacity, AdditionalEnemies = additionalEnemies },
            PendingGameplayPreferences = session.State.GameplayPreferences with { BattleAllyCount = 11, AdditionalEnemies = 10 }
        };

        PlayerSaveStore.ValidateOriginalBattleRoster(state);
    }

    [Fact]
    public void Combined_world_save_export_is_refused_before_extracting_FF8_or_creating_output()
    {
        Directory.CreateDirectory(directory);
        string source = Path.Combine(directory, "combined.ffsave");
        string output = Path.Combine(directory, "original.ff8");
        Memoria.FF7.Runtime.CombinedSessionSave combined = new() { ActiveGame = Memoria.FF7.Runtime.SessionGame.Ff8, Ff8Payload = [1, 2, 3], Ff8PayloadFormat = "opaque-test-payload" };
        Memoria.FF7.Runtime.CombinedSessionCodec.Save(source, combined);
        byte[] original = File.ReadAllBytes(source);
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => SaveTransferCommand.Run([source, "--output", output], false));
        Assert.Contains("Memoria format", error.Message);
        Assert.False(File.Exists(output));
        Assert.Equal(original, File.ReadAllBytes(source));
    }
    [Fact]
    public void ImportCanSelectModelResourcesWithoutChangingTheGameSource()
    {
        string primary = Path.Combine(directory, "game");
        string models = Path.Combine(directory, "models");
        SaveTransferCommand.Options options = SaveTransferCommand.Parse([Path.Combine(directory, "source.ff8"), "--output", Path.Combine(directory, "new.json"), "--game-dir", primary, "--model-source-dir", models], true);
        Assert.Equal(Path.GetFullPath(primary), options.GameDirectory);
        Assert.Equal(Path.GetFullPath(models), options.ModelSourceDirectory);
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse(["source.ff8", "--output", "new.ff8", "--model-source-dir", models], false));
    }

    [Fact]
    public void ExportCanDeclareTargetGameDefinitionsAndExplicitGuardianForceLoss()
    {
        SaveTransferCommand.Options options = SaveTransferCommand.Parse(["source.json", "--output", "out.ff8", "--game-dir", "game", "--allow-gf-loss"], false);
        Assert.Equal(Path.GetFullPath("game"), options.GameDirectory);
        Assert.True(options.AllowGuardianForceLoss);
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse(["source.json", "--output", "out.ff8", "--game-dir", "game", "--allow-gf-loss", "--allow-gf-loss"], false));
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse(["source.ff8", "--output", "out.json", "--game-dir", "game", "--allow-gf-loss"], true));
    }

    [Fact]
    public void Export_can_accept_the_reviewed_chocobo_conversion()
    {
        SaveTransferCommand.Options options = SaveTransferCommand.Parse(["source.json", "--output", "out.ff8", "--allow-chocobo-conversion"], false);
        Assert.True(options.AllowChocoboConversion);
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse(["source.json", "--output", "out.ff8", "--allow-chocobo-conversion", "--allow-chocobo-conversion"], false));
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse(["source.ff8", "--output", "out.json", "--allow-chocobo-conversion"], true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Transfer_requires_a_source_and_separate_output(bool import)
    {
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse([], import));
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse(["--output", "out.ff8"], import));
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse(["source.ff8"], import));
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse(["source.ff8", "--output"], import));
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse(["source.ff8", "--output", "--game-dir"], import));
        string source = Path.Combine(directory, "source.ff8");
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse([source, "--output", Path.Combine(directory, ".", "source.ff8")], import));
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse([source, "--output", source.ToUpperInvariant()], import));
    }

    [Fact]
    public void Transfer_rejects_unknown_duplicate_and_inapplicable_options()
    {
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse(["source.ff8", "--output", "out.json", "--force"], true));
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse(["source.ff8", "--output", "one.json", "--output", "two.json"], true));
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse(["source.ff8", "--output", "out.json", "--game-dir", "one", "--game-dir", "two"], true));
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse(["source.json", "--output", "out.ff8", "--allow-gf-loss"], false));
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse(["source.json", "--output", "out.ff8", "--mods-dir", "mods"], false));
        Assert.Throws<ArgumentException>(() => SaveTransferCommand.Parse(["source.ff8", "--output", "out.json", "--mods-dir", "one", "--mods-dir", "two"], true));
    }

    [Fact]
    public void Import_resolves_explicit_paths_before_loading_installed_resources()
    {
        SaveTransferCommand.Options options = SaveTransferCommand.Parse(["source.ff8", "--output", "out.json", "--game-dir", "game", "--mods-dir", "mods"], true);
        Assert.Equal(Path.GetFullPath("source.ff8"), options.SourcePath);
        Assert.Equal(Path.GetFullPath("out.json"), options.OutputPath);
        Assert.Equal(Path.GetFullPath("game"), options.GameDirectory);
        Assert.Equal(Path.GetFullPath("mods"), options.ModsDirectory);
        SaveTransferCommand.Options export = SaveTransferCommand.Parse(["source.json", "--output", "out.ff8"], false);
        Assert.Null(export.GameDirectory);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Transfer_preserves_existing_output_and_source_before_decoding(bool import)
    {
        Directory.CreateDirectory(directory);
        string source = Path.Combine(directory, "source.bin");
        string output = Path.Combine(directory, "output.bin");
        File.WriteAllText(source, "source bytes");
        File.WriteAllText(output, "existing output");
        Assert.Throws<IOException>(() => SaveTransferCommand.Run([source, "--output", output], import));
        Assert.Equal("source bytes", File.ReadAllText(source));
        Assert.Equal("existing output", File.ReadAllText(output));
        Assert.Equal(2, Directory.GetFiles(directory).Length);
    }

    [Fact]
    public void Transfer_requires_an_existing_source_and_preserves_output_directory()
    {
        string source = Path.Combine(directory, "missing.ff8");
        string output = Path.Combine(directory, "output");
        Assert.Throws<FileNotFoundException>(() => SaveTransferCommand.Run([source, "--output", output], true));
        Directory.CreateDirectory(output);
        File.WriteAllText(source, "source bytes");
        Assert.Throws<IOException>(() => SaveTransferCommand.Run([source, "--output", output], false));
        Assert.True(Directory.Exists(output));
        Assert.Empty(Directory.GetFileSystemEntries(output));
    }

    [Fact]
    public void Original_pc_fixture_imports_and_exports_without_changing_source()
    {
        string? fixture = Environment.GetEnvironmentVariable("MEMORIA_FF8_PC_SAVE_FIXTURE");
        string gameDirectory = LaunchOptions.ConfiguredGameDirectory;
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(fixture) && Directory.Exists(gameDirectory), "Set MEMORIA_FF8_PC_SAVE_FIXTURE and MEMORIA_FF8_GAME_DIR to test original PC save transfer.");
        byte[] source = File.ReadAllBytes(fixture!);
        string snapshot = Path.Combine(directory, "imported.json");
        string exported = Path.Combine(directory, "exported.ff8");
        Assert.Equal(0, SaveTransferCommand.Run([fixture!, "--output", snapshot, "--game-dir", gameDirectory], true));
        GameState state = PlayerStateLoader.Load(snapshot, gameDirectory);
        Assert.Null(state.OriginalSave);
        Assert.NotNull(state.NativeSaveInteroperability);
        Assert.True(state.Scene == SceneKind.WorldMap || state.EventState is not null);
        Assert.Equal(0, SaveTransferCommand.Run([snapshot, "--output", exported], false));
        Assert.NotEmpty(File.ReadAllBytes(exported));
        Assert.Equal(source, File.ReadAllBytes(fixture!));
        GameSession resumed = new(state);
        using GameWorld world = new(resumed, gameDirectory, validateWorldPresentation: false);
        world.EnsureField();
        Assert.True(world.Apply(new PlayerAction(PlayerActionKind.Wait, Frames: 1)).Accepted);
        Assert.Null(world.Events.LastFault);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
