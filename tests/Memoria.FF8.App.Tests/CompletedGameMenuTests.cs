using System.Reflection;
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
        }, slot => selected = slot);
        Assert.Equal(0, writes);
        Assert.Equal(0, selected);
        await menu.UpdateAsync(new InputFrame(0, 0, true, false, false, false), _ => Task.CompletedTask, slot => selected = slot);
        Assert.Equal(2, selected);
        Assert.False(menu.IsOpen);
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
