using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class StrategicWorldRagnarokRestoreTests(ITestOutputHelper testLog)
{
    [Fact]
    public void FreshPendingEncounterPreservesTheResidentParkedRagnarokAndStartsItsNativeBattle()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicWorldRecoveryTests.4");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(SceneKind.WorldMap, original.Scene);
        Assert.Null(original.PendingBattleEncounter);
        Assert.Null(original.Battle);

        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("parked-ragnarok-restore");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(original);
        using GameWorld world = OpenWorld(session);
        world.EnsureField();
        for (int step = 0; step < 300 && session.State.PendingBattleEncounter is null; step++)
        {
            WorldMapScene exploration = Assert.IsType<WorldMapScene>(world.WorldScene);
            world.Apply(exploration.PlanAutoPlayEncounterTraining(completed: false, desertPortal: false));
        }

        GameState pending = session.PrepareSnapshot();
        BattleEncounterOccurrence occurrence = Assert.IsType<BattleEncounterOccurrence>(pending.PendingBattleEncounter);
        NativeRagnarokWorldAllocation parked = pending.World!.NativeRagnarokRuntime!.Allocation;
        NativeSavedWorldFootReturn resident = Assert.IsType<NativeSavedWorldFootReturn>(parked.BattleReload);
        NativeSavedWorldFootReturn departure = Assert.IsType<NativeSavedWorldFootReturn>(pending.SavedWorld!.FootReturn);
        Assert.NotEqual(resident, departure);
        Assert.Equal(pending.World.Frame, departure.SourceWorldFrame);
        Assert.Equal(pending.World.NativeFootRuntime!.ReloadSourceWorldFrame, resident.SourceWorldFrame);
        testLog.WriteLine($"Formation {occurrence.Formation}, resident reload {resident.SourceWorldFrame} at {resident.Pose0}, pending departure {departure.SourceWorldFrame} at {departure.Pose0}.");

        GameSession restored = new(pending);
        using GameWorld restoredWorld = OpenWorld(restored);
        restoredWorld.EnsureField();
        Assert.Same(parked, restored.State.World!.NativeRagnarokRuntime!.Allocation);
        Assert.Equal(departure, restored.State.SavedWorld!.FootReturn);
        Assert.Equal(pending.CrtRandom, restored.State.CrtRandom);
        Assert.Equal(occurrence, restored.State.PendingBattleEncounter);
        Assert.Equal(original.AppliedBattleResultIds, restored.State.AppliedBattleResultIds);

        restoredWorld.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: saved.StrategicBattleAtbMode!.Value, NativeSeed: checked((byte)saved.Seed)));
        BattleSession battle = Assert.IsType<BattleSession>(restoredWorld.Battle);
        Assert.Equal(occurrence.Formation, battle.EncounterId);
        Assert.Equal(0, battle.NativeHostCallbacks);
        for (int step = 0; step < 8 && battle.NativeHostCallbacks == 0; step++)
        {
            battle.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep);
            restoredWorld.SynchronizeBattlePresentation();
        }
        Assert.True(battle.NativeHostCallbacks > 0);
        Assert.Equal(occurrence, restored.State.PendingBattleEncounter);
        Assert.Equal(original.AppliedBattleResultIds, restored.State.AppliedBattleResultIds);

        short wrongMap = departure.MapLocationId == sbyte.MaxValue ? (short)(departure.MapLocationId - 1) : (short)(departure.MapLocationId + 1);
        NativeSavedWorldState wrongSavedFootReturn = pending.SavedWorld.WithFootReturn(departure with { MapLocationId = wrongMap });
        using GameWorld unauthenticated = OpenWorld(new GameSession(pending with { SavedWorld = wrongSavedFootReturn }));
        InvalidDataException failure = Assert.Throws<InvalidDataException>(() => unauthenticated.EnsureField());
        Assert.Contains("pending native battle departure", failure.Message, StringComparison.Ordinal);

        GameWorld OpenWorld(GameSession owner) => new(owner, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
    }
}
