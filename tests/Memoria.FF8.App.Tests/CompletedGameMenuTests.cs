using System.Reflection;
using ImageMagick;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CompletedGameMenuTests : IDisposable
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly string directory = Path.Combine(Path.GetTempPath(), "Memoria-completed-picker-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void EndingOpensTheSavePickerDirectlyWithoutUsingTheOpeningInput()
    {
        using RecreateGame game = CreateCompletedHost(directory);
        Assert.True(BindCompletedUpdate(game)(default(InputFrame) with { Confirm = true }));

        PlayerSaveMenu menu = GetHostField<PlayerSaveMenu>(game, "saveMenu");
        Assert.True(menu.IsOpen);
        Assert.Equal(PlayerSaveMenuMode.SaveCompleted, menu.Mode);
        Assert.Empty(GetHostField<PlayerSaveStore>(game, "ff8PlayerSaves").ReadCompletedEntries());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EndingReturnsToTitleAfterSaveOrCancel(bool save)
    {
        using RecreateGame game = CreateCompletedHost(TestResources.GameDirectory);
        Func<InputFrame, bool> update = BindCompletedUpdate(game);
        Assert.True(update(default));

        Assert.True(update(default(InputFrame) with { Confirm = save, Cancel = !save }));
        update(default);

        Assert.Equal(SceneKind.Title, GetHostField<GameSession>(game, "session").State.Scene);
        Assert.False(GetHostField<PlayerSaveMenu>(game, "saveMenu").IsOpen);
        Assert.Equal(save ? 1 : 0, GetHostField<PlayerSaveStore>(game, "ff8PlayerSaves").ReadCompletedEntries().Count);
    }

    [Fact]
    public async Task SourcePickerFiltersOrdinarySavesAndOwnsCardAndQuickSaveInput()
    {
        PlayerSaveStore store = new(Path.Combine(directory, "diagnostic.json"), directory, discoverOriginalSaves: false);
        store.SaveCompleted(2, CompletedSaveFixture.Document());
        store.Save(1, new GameSession(new GameState { Scene = SceneKind.Field, FieldId = 180 }));
        PlayerSaveMenu menu = new(store);
        menu.Open(PlayerSaveMenuMode.CompletedSource);
        Assert.Equal(2, Assert.Single(menu.Entries).Slot);
        Assert.False(menu.CanTransfer);
        Assert.False(menu.SelectBank(1));
        menu.RequestTransfer();
        Assert.False(menu.IsTransferring);
        int writes = 0;
        int selected = 0;
        await menu.UpdateAsync(new InputFrame(0, 0, false, false, false, true, CardChallenge: true), _ =>
        {
            writes++;
            return Task.CompletedTask;
        }, _ => throw new InvalidOperationException("Unexpected load."));
        Assert.Equal(0, writes);
        Assert.Equal(0, selected);
        await menu.UpdateAsync(new InputFrame(0, 0, true, false, false, false), _ => Task.CompletedTask, slot =>
        {
            selected = slot;
            return Task.CompletedTask;
        });
        Assert.Equal(2, selected);
        Assert.False(menu.IsOpen);
    }

    [Fact]
    public async Task ColdHardcoreSourcePickerWaitsForPublicationAndRetainsTheDraftOnFailure()
    {
        GameplayPreferences hardcore = (new GameplayPreferences { Difficulty = BattleDifficulty.Hardcore }).NormalizeForDifficulty();
        GameplaySaveComponentDocument completed = CompletedGameData.Capture(CompletedSaveFixture.State() with { GameplayPreferences = hardcore });
        await StartHardcoreRun(completed);
    }

    [Fact]
    public async Task InstalledHardcoreCompletedSaveUsesTheColdSourcePicker()
    {
        using FileStream source = File.OpenRead(TestResources.FixturePath("new-game-plus-completed"));
        await StartHardcoreRun(GameplaySaveCodec.Read(source));
    }

    private async Task StartHardcoreRun(GameplaySaveComponentDocument completed)
    {
        Assert.Equal(BattleDifficulty.Hardcore, completed.CompletedGame!.Settings.Difficulty);
        string gameDirectory = TestResources.GameDirectory;
        string mods = Path.Combine(directory, "Mods");
        string package = Path.Combine(mods, "Memoria", "Texture preparation");
        string textureFile = new TextureTarget("ff8", "field/sample/model.mch", "texture/0").CanonicalPath();
        string texturePath = Path.Combine(package, textureFile);
        Directory.CreateDirectory(Path.GetDirectoryName(texturePath)!);
        File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"texture-preparation","name":"Texture preparation","package":"Memoria","description":{"en":"Test texture"}}""");
        using (MagickImage image = new(MagickColors.Magenta, 2, 2))
        {
            image.Write(texturePath);
        }
        string encounterPackage = Path.Combine(mods, "Memoria", "Encounter preparation");
        string encounters = Path.Combine(encounterPackage, "gameplay", "encounters");
        Directory.CreateDirectory(encounters);
        File.WriteAllText(Path.Combine(encounterPackage, "mod.json"), """{"id":"encounter-preparation","name":"Encounter preparation","package":"Memoria","description":{"en":"Test encounter"}}""");
        File.WriteAllText(Path.Combine(encounters, "encounter.json"), """
            {
              "schemaVersion": 1,
              "documentId": "fixture.encounter-preparation",
              "encounter": "ff8.disc1.edea",
              "atomic": true,
              "operations": [
                { "id": "hp", "kind": "SetActorProperty", "actor": "original", "property": "stats.maximumHpMultiplier", "expectedValue": 1.0, "value": 1.25 }
              ]
            }
            """);

        LaunchOptions options = new() { MuteAudio = true, ControlExclusive = true, SettingsDirectory = directory, GameDirectory = gameDirectory, SavePath = Path.Combine(directory, "diagnostic.json"), ModLocations = new(mods, [mods], mods, mods), AchievementsLocalOnly = true };
        GameSession title = GameWorld.CreateColdProcess(options);
        using RecreateGame game = new(options, title);
        GameResourceHost resources = new(gameDirectory, watch: false, modLocations: options.ModLocations);
        typeof(RecreateGame).GetField("resourceHost", PrivateInstance)!.SetValue(game, resources);
        typeof(RecreateGame).GetField("gameMenus", PrivateInstance)!.SetValue(game, new MenuController());
        // Session menu replacement connects settings callbacks even in this logic-only fixture.
        typeof(RecreateGame).GetField("uiCanvas", PrivateInstance)!.SetValue(game, new MonoGameUiCanvas(null!, null!, null!, null!, gameDirectory, resources.Resources));
        Assert.False(resources.Mods.Catalog.Hardcore);
        Assert.Contains(resources.Mods.Catalog.Packages, candidate => candidate.Id == "Memoria/texture-preparation" && candidate.Status == ModEffectiveStatus.Active);
        Assert.Equal("Memoria/encounter-preparation", Assert.Single(resources.EncounterMods.Layers).PackageId);

        PlayerSaveStore store = GetHostField<PlayerSaveStore>(game, "ff8PlayerSaves");
        store.SaveCompleted(1, completed);
        byte[] sourceBytes = File.ReadAllBytes(store.GetPath(1));
        PlayerSaveMenu picker = GetHostField<PlayerSaveMenu>(game, "saveMenu");
        picker.Open(PlayerSaveMenuMode.CompletedSource);
        Func<int, Task> load = typeof(RecreateGame).GetMethod("LoadPlayerSlotAsync", PrivateInstance)!.CreateDelegate<Func<int, Task>>(game);
        PlayerLoadTransition transition = GetHostField<PlayerLoadTransition>(game, "playerLoadTransition");
        GameDialogContext context = GetHostField<GameDialogContext>(game, "dialogContext");
        SynchronizationContext? previous = SynchronizationContext.Current;
        Task pending;
        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            pending = picker.UpdateAsync(default(InputFrame) with { Confirm = true }, _ => Task.CompletedTask, load);
            for (int frame = 0; frame < 60 && !pending.IsCompleted; frame++)
            {
                transition.Advance(TimeSpan.FromMilliseconds(50));
                transition.Presented();
                context.Drain();
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
        Assert.True(pending.IsCompleted);
        await pending;

        Assert.False(picker.IsOpen, picker.Message);
        Assert.True(GetHostField<MenuController>(game, "gameMenus").IsNewGamePlusSetup);
        Assert.Same(title, GetHostField<GameSession>(game, "session"));
        Assert.False(resources.Mods.Catalog.Hardcore);
        typeof(RecreateGame).GetMethod("ConfigureNewGamePlus", PrivateInstance)!.CreateDelegate<Action>(game)();
        NewGamePlusDraft draft = GetHostField<NewGamePlusDraft>(game, "newGamePlusDraft");
        Action<NewGamePlusDraft> begin = typeof(RecreateGame).GetMethod("BeginNewGamePlus", PrivateInstance)!.CreateDelegate<Action<NewGamePlusDraft>>(game);

        resources.PrepareGuardianForcePublication = (_, catalog) => catalog.Hardcore
            ? new(false, Diagnostics: [new("test-profile-blocked", "Test profile publication failed.")])
            : ModPreparationResult.Accepted;
        begin(draft);
        Assert.Same(title, GetHostField<GameSession>(game, "session"));
        Assert.Same(draft, GetHostField<NewGamePlusDraft>(game, "newGamePlusDraft"));
        Assert.False(resources.Mods.Catalog.Hardcore);
        Assert.Contains("Test profile publication failed.", GetHostField<NoticeWindow>(game, "noticeWindow").Text);

        int attempts = 0;
        resources.PrepareGuardianForcePublication = (_, catalog) => catalog.Hardcore && attempts++ == 0
            ? new(false) { Deferred = true }
            : ModPreparationResult.Accepted;
        begin(draft);

        GameState started = GetHostField<GameSession>(game, "session").State;
        Assert.True(attempts >= 2);
        Assert.True(resources.Mods.Catalog.Hardcore);
        Assert.True(started.NewGamePlus?.StartingChoicesApplied);
        Assert.Equal(BattleDifficulty.Hardcore, started.GameplayPreferences.Difficulty);
        Assert.Null(started.CompletedGame);
        Assert.Equal(sourceBytes, File.ReadAllBytes(store.GetPath(1)));
    }

    [Fact]
    public void CompletedWriterOffersOnlyManualMemoriaDestinations()
    {
        PlayerSaveStore store = new(Path.Combine(directory, "diagnostic.json"), directory, discoverOriginalSaves: false);
        PlayerSaveMenu menu = new(store);
        menu.Open(PlayerSaveMenuMode.SaveCompleted);
        Assert.True(menu.IsSaving);
        Assert.All(menu.Entries, entry => Assert.InRange(entry.Slot, 1, PlayerSaveStore.MemoriaSlotCount));
        Assert.False(menu.CanTransfer);
        Assert.False(menu.SelectBank(2));
    }

    private RecreateGame CreateCompletedHost(string gameDirectory)
    {
        LaunchOptions options = new() { MuteAudio = true, ControlExclusive = true, SettingsDirectory = directory, GameDirectory = gameDirectory, SavePath = Path.Combine(directory, "diagnostic.json"), AchievementsLocalOnly = true };
        return new RecreateGame(options, new GameSession(CompletedSaveFixture.State()));
    }

    private static Func<InputFrame, bool> BindCompletedUpdate(RecreateGame game)
    {
        return typeof(RecreateGame).GetMethod("UpdateCompletedGame", PrivateInstance)!.CreateDelegate<Func<InputFrame, bool>>(game);
    }

    private static T GetHostField<T>(RecreateGame game, string name)
    {
        return (T)typeof(RecreateGame).GetField(name, PrivateInstance)!.GetValue(game)!;
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, true);
        }
    }
}
