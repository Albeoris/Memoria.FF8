using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;
using Memoria.FF8.Resources;

namespace Memoria.FF8.App.Tests;

public sealed class StrategicCastleRetreatTests
{
    [Fact]
    public void NativeCastleExitPreservesTheNewSeal()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicCastleRetreatTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(571, original.FieldId);
        Assert.Null(original.PendingBattleEncounter);
        Assert.Null(original.Battle);

        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-castle-retreat");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods)
        {
            AutoPlayFastMovement = true,
            ReadStrategicAutoPlayPartyEnabled = () => true
        };
        world.EnsureField();
        world.PrepareStrategicAutoPlayParty(seedScan: false, saved.StrategicCombatActions);
        Assert.True(world.HasStrategicCastlePartyKnockouts());
        Assert.True(world.HasStrategicCastlePreparationStock());
        Assert.Equal(8, session.EventMemory.Read(334, 1).RequireExact());
        world.PrepareStrategicCastleRetreat();
        AutoPlayTarget[] approaches = world.DiscoverAutoPlayTargets().Where(target => target.CoverageId == "571:gateway:0").ToArray();
        foreach (AutoPlayTarget target in approaches)
        {
            AutoPlayWalkResult walk = world.WalkAutoPlayApproach(target, () => { });
            if (walk is { Arrived: true, Interrupted: false })
            {
                walk = world.WalkAutoPlayContact(target, () => { });
            }
            if (walk.Interrupted)
            {
                Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Walk {target.Id} interrupted at actual field {session.State.FieldId} frame {world.Events.Frame}.");
                break;
            }
        }
        if (session.State.FieldId == 569)
        {
            return;
        }

        Assert.NotNull(session.State.RandomEncounters?.Pending);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: saved.StrategicBattleAtbMode!.Value, NativeSeed: checked((byte)saved.Seed)));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        Assert.Equal(379, battle.EncounterId);
        BattleCombatant sole = battle.Combatants.Single(actor => actor.IsPlayer && actor.IsAlive);
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Native 379 party {sole.Id} HP {sole.CurrentHp}, VIT {sole.Defense}, SPR {sole.Spirit}; enemy Draw {string.Join(",",battle.Combatants.First(actor=>!actor.IsPlayer).NativeDrawSlots.Select(d=>d.Id))}.");
        TimeSpan elapsed = PresentationTiming.SimulationStep * 6;
        for (int step = 0; step < 2400 && battle.Outcome == BattleOutcome.Active; step++)
        {
            BattleInput input = battle.PlanStrategicAutoPlayInput(saved.StrategicCombatActions, allowGroupEmergencyWithdrawal: true, preferOptionalWithdrawal: true);
            if (input.Kind != BattleInputKind.Tick)
            {
                world.ApplyBattleInput(input);
            }
            battle.AdvanceNativeGraphicsPresentation(elapsed);
            world.SynchronizeBattlePresentation();
        }
        string receipt = $"Native outcome {battle.Outcome}/{battle.NativeResult} f{battle.Frame}, HP {sole.CurrentHp}, killer {sole.LastNativeAction?.Command}/{sole.LastNativeAction?.ActionId}, latest contacts {string.Join("|", battle.Events.Where(e => e.Kind == "Damage").TakeLast(6).Select(e => $"{e.Frame}:{e.ActorId}>{e.TargetId}:{e.Amount}"))}.";
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine(receipt);
        Assert.Equal((byte)2, battle.NativeResult);
    }

    [Fact]
    public void RecoveryVisitRequiresANewSealAndActualExteriorReturn()
    {
        Assert.Null(AutoPlayController.AdvanceCastleRecovery(null, 0, 571, 576, true));
        Assert.Null(AutoPlayController.AdvanceCastleRecovery(null, 8, 571, 576, false));
        CastleRecoveryVisit visit = Assert.IsType<CastleRecoveryVisit>(AutoPlayController.AdvanceCastleRecovery(null, 8, 571, 576, true));
        Assert.False(visit.ReturnedInside);
        Assert.Same(visit, AutoPlayController.AdvanceCastleRecovery(visit, 8, 596, 569, false));
        CastleRecoveryVisit returned = Assert.IsType<CastleRecoveryVisit>(AutoPlayController.AdvanceCastleRecovery(visit, 8, 569, 596, false));
        Assert.True(returned.ReturnedInside);
        Assert.Same(returned, AutoPlayController.AdvanceCastleRecovery(returned, 8, 571, 576, true));
        Assert.Equal(new CastleRecoveryVisit(10, false), AutoPlayController.AdvanceCastleRecovery(returned, 10, 570, 569, true));
    }
}