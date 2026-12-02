using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeParkedGardenPendingBattleRestoreTests
{
    [Fact]
    public void ANewNativePendingRequestKeepsTheResidentParkedGardenAllocation()
    {
        string fixture = TestResources.FixturePath("App.Tests.NativeParkedGardenPendingBattleRestoreTests.1");
        string directory = TestResources.GameDirectory;
        GameSession initial = new(GameSession.Load(fixture));
        WorldState departure = Assert.IsType<WorldState>(initial.State.World);
        Assert.NotNull(departure.NativeGardenRuntime);
        using WorldAssets locations = new(directory);
        NativeSavedWorldFootReturn retained = NativeSavedWorldFootReturn.RecordBattleDeparture(departure, checked((ushort)initial.State.FieldId), WorldEntryVariables.Read(initial.State).StoryWord, locations.GetNativeMapLocationId(departure.X, departure.Z));
        NativeSavedWorldState saved = initial.State.SavedWorld!.WithFootReturn(retained);
        GameSession reloaded = new(initial.State with { World = null, DepartingWorldState = departure, SavedWorld = saved });
        using (WorldMapScene allocation = new(reloaded, directory, battleReload: retained))
        {
            Assert.Equal(retained, allocation.State.NativeGardenRuntime!.Allocation.BattleReload);
        }

        using GameWorld explorer = new(reloaded, directory, validateWorldPresentation: false);
        explorer.EnsureField();
        explorer.ApplyBattleInput(new(BattleInputKind.ConfigurePlaythrough, FullCombat: true));
        explorer.ApplyBattleInput(new(BattleInputKind.ConfigureEncounters, RandomEncounters: true));
        for (int attempt = 0; attempt < 160 && reloaded.State.RandomEncounters?.Pending is null; attempt++)
        {
            Assert.True(explorer.Apply(new(PlayerActionKind.Move, Vertical: -1, Frames: 8)).Accepted);
        }
        RandomEncounterRequest pending = Assert.IsType<RandomEncounterRequest>(reloaded.State.RandomEncounters!.Pending);
        BattleEncounterOccurrence occurrence = Assert.IsType<BattleEncounterOccurrence>(reloaded.State.PendingBattleEncounter);
        Assert.NotEqual(retained.SourceWorldFrame, pending.Frame);
        Assert.Equal(pending.Frame, reloaded.State.SavedWorld!.FootReturn!.SourceWorldFrame);
        WorldState resident = Assert.IsType<WorldState>(reloaded.State.World);
        Assert.Equal(retained, resident.NativeGardenRuntime!.Allocation.BattleReload);

        using MemoryStream payload = new();
        reloaded.SaveCompactSnapshot(payload);
        payload.Position = 0;
        GameSession restored = new(GameSession.Load(payload));
        using GameWorld resumed = new(restored, directory, validateWorldPresentation: false);
        resumed.EnsureField();
        Assert.Equal(pending, restored.State.RandomEncounters!.Pending);
        Assert.Equal(occurrence, restored.State.PendingBattleEncounter);
        Assert.Equal(reloaded.State.SavedWorld.FootReturn, restored.State.SavedWorld!.FootReturn);
        Assert.Equal(reloaded.State.CrtRandom, restored.State.CrtRandom);
        Assert.Equal(reloaded.State.GlobalRandom, restored.State.GlobalRandom);
        Assert.Equal(reloaded.State.RandomEncounters, restored.State.RandomEncounters);
        Assert.Equal(reloaded.State.AppliedBattleResultIds, restored.State.AppliedBattleResultIds);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(resident), JsonSerializer.SerializeToElement(restored.State.World)));

        resumed.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: 1));
        Assert.Equal(pending.Formation, Assert.IsType<BattleSession>(resumed.Battle).EncounterId);
        Assert.Equal(occurrence, restored.State.PendingBattleEncounter);
        Assert.Equal(reloaded.State.AppliedBattleResultIds, restored.State.AppliedBattleResultIds);
    }
}
