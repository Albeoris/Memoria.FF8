using System.Diagnostics;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class StrategicWorldRecoveryTests(ITestOutputHelper testLog)
{
    [Fact]
    public void RetainedWorldFieldIsCapturedOnceAtItsOriginalBoundary()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicWorldRecoveryTests.3");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(SceneKind.WorldMap, original.Scene);
        Assert.Null(original.PendingBattleEncounter);
        Assert.Null(original.Battle);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("world-capture");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();
        Assert.NotNull(world.Field);
        Assert.NotNull(world.WorldScene);
        int captures = 0;
        world.Events.PreparingCheckpoint += () => captures++;
        using (AutoPlayController controller = new(session, () => world, session.Restore, output))
        {
            long start = Stopwatch.GetTimestamp();
            session.SetEventState(world.Events.Capture());
            GameState previousCapture = session.PrepareSnapshot();
            double previousMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Assert.Equal(2, captures);

            start = Stopwatch.GetTimestamp();
            GameState currentCapture = controller.CaptureState(world);
            double currentMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Assert.Equal(3, captures);
            Assert.True(JsonElement.DeepEquals(previousCapture.EventState!.Value, currentCapture.EventState!.Value));
            Assert.Equal(previousCapture.World, currentCapture.World);
            Assert.Equal(previousCapture.CrtRandom, currentCapture.CrtRandom);
            Assert.Equal(previousCapture.AppliedBattleResultIds, currentCapture.AppliedBattleResultIds);
            testLog.WriteLine($"Retained world VM capture: {previousMilliseconds:F1} ms with two serializations, {currentMilliseconds:F1} ms with one.");
        }
    }

    [Fact]
    public void WorldPreparationSpendsExistingStockAndJunctionsLearnedStatusDefense()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicWorldRecoveryTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(SceneKind.WorldMap, original.Scene);
        Assert.Null(original.PendingBattleEncounter);
        Assert.Null(original.Battle);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-world-recovery");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        using GameAssets selected = new(directory, resources: resources.Resources);
        NativeCharacterVitals before = original.CharacterVitals!;
        Assert.Equal(before.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();
        Assert.True(world.PrepareStrategicAutoPlayParty(seedScan: false, saved.StrategicCombatActions));
        NativeCharacterVitals prepared = session.State.CharacterVitals!;
        int defender = Assert.Single(prepared.GetBattlePartyRows(3), row => prepared.JunctionMagicSlotAvailable(row, 15));
        Assert.True(prepared.Records[defender].Junction.MagicJunctions[15] > 0);
        BattleNativePlayerStatRules rules = world.BattleResources.ReadPlayerNativeStatRules(prepared, defender);
        Assert.True(rules.ProjectStatusResistances(prepared.GetMagicInventory(defender))[(int)NativeStatusId.Petrify] > 100);
        int Stock(NativeCharacterVitals vitals) => vitals.Records.SelectMany(record => record.MagicInventory).Where(stock => stock.SpellId is 21 or 22 or 23).Sum(stock => stock.Count);
        Assert.True(world.TryApplyStrategicFieldRecovery());
        NativeCharacterVitals healed = session.State.CharacterVitals!;
        Assert.True(healed.Records[2].HitPoints.Minimum > prepared.Records[2].HitPoints.Minimum);
        Assert.Equal(Stock(prepared) - 1, Stock(healed));
        Assert.Equal(original.Economy, session.State.Economy);
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        Assert.Equal(original.World!.Frame, session.State.World!.Frame);
        Assert.Equal(original.CrtRandom, session.State.CrtRandom);
    }

    [Fact]
    public void TheOptionalWorldEncounterSettlesThroughNativeInput()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicWorldRecoveryTests.2");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(SceneKind.WorldMap, original.Scene);
        Assert.Null(original.PendingBattleEncounter);
        Assert.Null(original.Battle);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-world-encounter");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.ReadStrategicAutoPlayPartyEnabled = () => true;
        world.EnsureField();
        for (int preparation = 0; preparation < 8; preparation++)
        {
            Assert.True(world.PrepareStrategicAutoPlayParty(seedScan: false, saved.StrategicCombatActions));
            if (!world.TryApplyStrategicFieldRecovery())
            {
                break;
            }
        }
        Assert.True(world.Apply(new(PlayerActionKind.Wait, Frames: 24)).Accepted);
        WorldAutoPlayTarget target = Assert.Single(world.DiscoverAutoPlayWorldTargets(), entry => entry.Id == "world-entry:545:29");
        Assert.Equal(PlayerTriggerKind.Battle, world.ExecuteAutoPlayWorldTarget(target).Action.Trigger.Kind);
        RandomEncounterRequest request = Assert.IsType<RandomEncounterRequest>(session.State.RandomEncounters?.Pending);
        Assert.Equal(SceneKind.WorldMap, request.Scene);
        Assert.Equal(719, request.Formation);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: saved.StrategicBattleAtbMode!.Value, NativeSeed: checked((byte)saved.Seed)));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        BattleEncounterOccurrence owner = Assert.IsType<BattleEncounterOccurrence>(session.State.PendingBattleEncounter);
        Assert.Equal(request.Frame, owner.SourceFrame);
        Assert.Equal(request.SourceHash, owner.SourceHash);
        Assert.Equal(request.Frame, session.State.SavedWorld!.FootReturn!.SourceWorldFrame);
        HashSet<int> usedActions = saved.StrategicCombatActions!;
        TimeSpan elapsed = PresentationTiming.SimulationStep * saved.StrategicBattleSpeedMultiplier!.Value;
        List<string> observations = [];
        string? status = null;
        string? action = null;
        for (int step = 0; step < 30000 && battle.Outcome == BattleOutcome.Active; step++)
        {
            usedActions.UnionWith(battle.StrategicAutoPlayCompletedUses);
            BattleInput input = battle.PlanStrategicAutoPlayInput(usedActions, allowSoloPetrifyWithdrawal: true, allowGroupEmergencyWithdrawal: true);
            if (input.Kind != BattleInputKind.Tick)
            {
                world.ApplyBattleInput(input);
            }
            battle.AdvanceNativeGraphicsPresentation(elapsed);
            world.SynchronizeBattlePresentation();
            string ailments = string.Join(",", battle.Combatants.Where(actor => actor.IsPlayer).Select(actor => $"{actor.Id}:{actor.CurrentHp}:{actor.NativeStatus0:X}/{actor.NativeStatus1:X}:{actor.CanAct}"));
            if (ailments != status)
            {
                status = ailments;
                observations.Add($"{battle.Frame} {status} escape={battle.Escape.Held}/{battle.Escape.HeldFrames}");
            }
            string native = battle.ActiveAction is { } active ? $"{active.ActorId}:{active.NativeAction?.Name}:{active.NativeAction?.Statuses0:X}/{active.NativeAction?.Statuses1:X}" : "";
            if (native != action && native != "")
            {
                action = native;
                observations.Add($"{battle.Frame} action {native}");
            }
        }
        Assert.True(battle.Outcome == BattleOutcome.Escaped && battle.Escape.Completed && battle.NativeResult == 2, string.Join("\n", observations.TakeLast(25)));
    }
}
