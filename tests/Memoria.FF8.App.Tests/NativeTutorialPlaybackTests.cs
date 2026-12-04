using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeTutorialPlaybackTests
{
    [Fact]
    public void ConfirmBeforeTheDialogAppearsDoesNotCarryOver()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        NativeTutorialPlayer player = new(assets.ReadNativeTutorialCatalog(), LiveMenuCatalog.ReadInstalled(assets), 4);
        Assert.True(player.Apply(new PlayerAction(PlayerActionKind.Wait, Frames: 30)));
        Assert.False(player.WaitingForInput);
        Assert.True(player.Apply(new PlayerAction(PlayerActionKind.Confirm, Frames: 120)));
        Assert.True(player.WaitingForInput);
        Assert.Equal(0, player.Capture().GetProperty("TextId").GetInt32());
        Assert.True(player.Apply(new PlayerAction(PlayerActionKind.Confirm, Frames: 120)));
        Assert.True(player.WaitingForInput);
        Assert.Equal(1, player.Capture().GetProperty("TextId").GetInt32());
    }

    [Fact]
    public void OriginalSixtyCallbackPauseLastsOneMenuSecond()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed original tutorial resources are required.");
        using GameAssets assets = new(directory);
        NativeTutorialPlayer player = new(assets.ReadNativeTutorialCatalog(), LiveMenuCatalog.ReadInstalled(assets), 4);
        Assert.Equal(60, NativeTutorialPlayer.CallbacksPerSecond);
        for (int tick = 0; tick < 3000; tick++)
        {
            JsonElement state = JsonSerializer.SerializeToElement(player.Status);
            if (state.GetProperty("Delay").GetInt32() == 60)
            {
                int pc = state.GetProperty("ProgramCounter").GetInt32();
                player.Apply(new PlayerAction(PlayerActionKind.Wait, Frames: NativeTutorialPlayer.CallbacksPerSecond - 1));
                state = JsonSerializer.SerializeToElement(player.Status);
                Assert.Equal(pc, state.GetProperty("ProgramCounter").GetInt32());
                Assert.Equal(1, state.GetProperty("Delay").GetInt32());
                player.Apply(new PlayerAction(PlayerActionKind.Wait));
                Assert.True(JsonSerializer.SerializeToElement(player.Status).GetProperty("ProgramCounter").GetInt32() > pc);
                return;
            }
            player.Apply(new PlayerAction(player.WaitingForInput ? PlayerActionKind.Confirm : PlayerActionKind.Wait));
        }
        Assert.Fail("Original GF demonstration did not reach its sixty-callback pause.");
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(6, false)]
    [InlineData(7, false)]
    [InlineData(8, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    [InlineData(6, true)]
    [InlineData(7, true)]
    [InlineData(8, true)]
    public void EveryOriginalLessonCompletesWithExactRestoreAtMenuInputsAndBarriers(int id, bool classic)
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed original tutorial resources are required.");
        using GameAssets assets = new(directory);
        NativeTutorialCatalog catalog = assets.ReadNativeTutorialCatalog();
        LiveMenuCatalog menuCatalog = LiveMenuCatalog.ReadInstalled(assets);
        NativeTutorialDefinition definition = catalog.Get(id);
        GameSession live = new(new GameState { CharacterVitals = assets.ReadNewGameCharacterVitals() });
        JsonElement liveBefore = JsonSerializer.SerializeToElement(live.State);
        UiPreferences preferences = classic ? new() { MenuPresentation = MenuPresentation.Classic, CustomJunctionLayout = JunctionMenuLayout.Classic } : new() { MenuPresentation = MenuPresentation.Vector };
        NativeTutorialPlayer player = new(catalog, menuCatalog, id, readPreferences: () => preferences);
        NativeTutorialPlayer restored = new(catalog, menuCatalog, id, readPreferences: () => preferences);
        List<int> executed = [];
        List<ushort> callbackWords = [];
        int? pointerPreparedAt = null;
        player.OperationExecuted += (pc, word) =>
        {
            executed.Add(pc);
            callbackWords.Add(word);
        };
        int restoredBoundaries = 0;
        int ticks;
        for (ticks = 0; ticks < 30000 && !player.IsComplete; ticks++)
        {
            callbackWords.Clear();
            if (player.WaitingForInput)
            {
                JsonElement dialog = JsonSerializer.SerializeToElement(player.Status);
                Assert.True(player.Apply(new PlayerAction(PlayerActionKind.Wait, Frames: 120)));
                Assert.True(restored.Apply(new PlayerAction(PlayerActionKind.Wait, Frames: 120)));
                Assert.True(player.WaitingForInput);
                Assert.Equal(dialog.GetProperty("ProgramCounter").GetInt32(), JsonSerializer.SerializeToElement(player.Status).GetProperty("ProgramCounter").GetInt32());
                Assert.Empty(callbackWords);
            }
            PlayerAction action = new(player.WaitingForInput ? PlayerActionKind.Confirm : PlayerActionKind.Wait);
            Assert.True(player.Apply(action));
            Assert.True(restored.Apply(action));
            if (id <= 3)
            {
                Assert.Equal(!classic, player.Menu.IsJunctionDashboard);
                Assert.NotNull(player.Menu.Character?.JunctionEffects);
                Assert.Equal(8, player.Menu.Character!.JunctionEffects!.Elements.Count);
                Assert.Equal(13, player.Menu.Character.JunctionEffects.Statuses.Count);
            }
            JsonElement status = JsonSerializer.SerializeToElement(player.Status);
            Assert.True(JsonElement.DeepEquals(status, JsonSerializer.SerializeToElement(restored.Status)), $"Tutorial {id} diverged after restored callback {ticks}, {status}.");
            if (classic && id <= 3 && callbackWords.LastOrDefault() >> 12 == 9)
            {
                Assert.Equal(callbackWords[^1] & 4095, status.GetProperty("Delay").GetInt32());
            }
            int pointerDelay = status.GetProperty("ActionDelay").GetInt32();
            bool pointerPrepared = pointerDelay == 17;
            if (pointerPrepared)
            {
                Assert.Null(pointerPreparedAt);
                pointerPreparedAt = ticks;
            }
            if (callbackWords.Any(word => word >> 12 == 1))
            {
                Assert.Equal(ticks - 17, pointerPreparedAt);
                pointerPreparedAt = null;
            }
            bool meaningful = pointerPrepared || callbackWords.Any(word => word >> 12 is 1 or 9) || player.WaitingForInput || player.IsComplete;
            if (meaningful)
            {
                JsonElement snapshot = player.Capture();
                Assert.True(JsonElement.DeepEquals(snapshot, restored.Capture()), $"Tutorial {id} restored party or navigation diverged after callback {ticks}, {status}.");
                restored = new NativeTutorialPlayer(catalog, menuCatalog, id, snapshot, readPreferences: () => preferences);
                JsonElement restoredSnapshot = restored.Capture();
                Assert.True(JsonElement.DeepEquals(snapshot, restoredSnapshot), $"Tutorial {id} lost its exact boundary at {JsonSerializer.Serialize(player.Status)}. Navigation: {snapshot.GetProperty("Navigation")} -> {restoredSnapshot.GetProperty("Navigation")}.");
                Assert.Equal(player.Menu.ScreenId, restored.Menu.ScreenId);
                Assert.Equal(player.Menu.SelectedEntry?.Id, restored.Menu.SelectedEntry?.Id);
                Assert.True(JsonElement.DeepEquals(liveBefore, JsonSerializer.SerializeToElement(live.State)), "Tutorial menu actions changed a live game owner.");
                restoredBoundaries++;
            }
        }
        Assert.True(player.IsComplete, $"Tutorial{id} did not complete within30000 callbacks: {JsonSerializer.Serialize(player.Status)}.");
        int terminal = definition.Inputs.IndexOf((ushort)0xF000);
        Assert.Equal(Enumerable.Range(0, terminal + 1), executed);
        Assert.True(restoredBoundaries > 1);
        Assert.True(JsonElement.DeepEquals(liveBefore, JsonSerializer.SerializeToElement(live.State)));
        Assert.NotSame(live.State.CharacterVitals, player.Party);
        if (id == 4)
        {
            Assert.Equal((byte)10, player.Party.GuardianForces[1].Learning);
        }
        Console.WriteLine($"Original tutorial{id}: {ticks} callbacks, {executed.Count} original words, {restoredBoundaries} independently restored menu/input/delay boundaries; live owners unchanged.");
    }
}
