using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class StrategicSorceressSuccessionTests
{
    [Fact]
    public void AuthenticSorceressSuccessionSettlesThroughNativeCombat()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicSorceressSuccessionTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(976, original.FieldId);
        Assert.Null(original.PendingBattleEncounter);
        Assert.Null(original.Battle);

        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-sorceress-succession");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(original);
        MovieClock clock = new(session, directory, Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS"), resources.ResolveGameFile);
        using GameWorld world = new(session, directory, clock, resources: resources.Resources, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods)
        {
            AutoPlayFastMovement = true,
            ReadStrategicAutoPlayPartyEnabled = () => true
        };
        world.EnsureField();
        world.ApplyBattleInput(new(BattleInputKind.ConfigurePlaythrough, FullCombat: true));
        HashSet<string> contacted = [];
        for (int step = 0; step < 3000 && world.Events.PendingInteractiveBattle is null; step++)
        {
            world.PrepareStrategicAutoPlayParty(seedScan: false, saved.StrategicCombatActions);
            if (world.TryApplyStrategicFieldRecovery() || world.TryTransferStrategicRecoveryMagic())
            {
                continue;
            }
            bool moved = false;
            foreach (AutoPlayTarget line in world.DiscoverAutoPlayTargets().Where(target => target.CoverageId is "976:line:13" or "976:line:32" && !contacted.Contains(target.CoverageId)))
            {
                AutoPlayWalkResult walk = world.WalkAutoPlayApproach(line, () => { });
                if (!walk.Interrupted && walk.Arrived)
                {
                    walk = world.WalkAutoPlayContact(line, () => { });
                }
                if (walk.ContactTriggered)
                {
                    contacted.Add(line.CoverageId);
                    moved = true;
                    break;
                }
                if (walk.Interrupted)
                {
                    break;
                }
            }
            if (moved)
            {
                continue;
            }
            if (session.State.Scene == SceneKind.Movie)
            {
                clock.AdvanceFrames(3);
            }
            else if (world.CurrentDialogue is { CanConfirm: true } dialogue && world.Events.CanReceiveDialogueInput(dialogue))
            {
                Assert.Null(dialogue.FirstChoice);
                world.Apply(new(PlayerActionKind.Confirm));
            }
            else if (world.NextTrigger.Kind == PlayerTriggerKind.Dialogue)
            {
                world.AdvanceAutoPlayInputFrame();
            }
            else
            {
                world.Apply(new(PlayerActionKind.Wait, WaitWhilePlayable: true));
            }
        }
        Assert.True(contacted.Contains("976:line:32"), $"Field frame {world.NextTrigger.Frame}, trigger {world.NextTrigger.Kind}, contacts [{string.Join(", ", contacted)}], targets [{string.Join(", ", world.DiscoverAutoPlayTargets().Select(target => target.Id))}].");
        Assert.NotNull(world.Events.PendingInteractiveBattle);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: saved.StrategicBattleAtbMode!.Value, NativeSeed: checked((byte)saved.Seed)));
        BattleEncounterOccurrence occurrence = Assert.IsType<BattleEncounterOccurrence>(session.State.PendingBattleEncounter);

        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        Assert.Equal(813, battle.EncounterId);
        Assert.True(battle.ReadDefinition().StrategicPhoenixRecovery);
        BattleCombatant[] party = battle.Combatants.Where(actor => actor.IsPlayer).ToArray();
        Queue<string> observations = new();
        string? preceding = null;
        HashSet<int> usedActions = saved.StrategicCombatActions!;
        TimeSpan elapsed = PresentationTiming.SimulationStep * saved.StrategicBattleSpeedMultiplier!.Value;
        for (int step = 0; step < 60_000 && battle.NativeHostCallbacks.GetValueOrDefault() < 36_000 && battle.Outcome == BattleOutcome.Active; step++)
        {
            usedActions.UnionWith(battle.StrategicAutoPlayCompletedUses);
            BattleInput input = battle.PlanStrategicAutoPlayInput(usedActions);
            if (input.Kind != BattleInputKind.Tick)
            {
                world.ApplyBattleInput(input);
            }
            try
            {
                battle.AdvanceNativeGraphicsPresentation(elapsed);
                world.SynchronizeBattlePresentation();
                BattleCombatant? sorceress = battle.Combatants.LastOrDefault(actor => actor is { IsPlayer: false, IsActive: true, ModelId: 117 });
                if (sorceress is not null)
                {
                    string state = $"{sorceress.CurrentHp}/{sorceress.NativeStatus0:X}/{sorceress.NativeStatus1:X}/{sorceress.Untargetable} | " +
                        string.Join(", ", party.Select(actor => $"{actor.CurrentHp}/{actor.NativeStatus0:X}/{actor.NativeStatus1:X}"));
                    if (state != preceding)
                    {
                        observations.Enqueue($"{battle.NativeHostCallbacks}/{battle.Frame}: {state}; action {battle.ActiveAction?.ActorId}/{battle.ActiveAction?.NativeAction?.Command}/{battle.ActiveAction?.NativeAction?.ActionId}; KO from {string.Join("; ", party.Where(actor => actor.CurrentHp == 0).Select(actor => $"{actor.Id}:{actor.LastAttackerId}/{actor.LastNativeAction?.Command}/{actor.LastNativeAction?.ActionId}"))}.");
                        if (observations.Count > 20)
                        {
                            observations.Dequeue();
                        }
                        preceding = state;
                    }
                }
            }
            catch
            {
                BattleNativeAction? action = battle.ActiveAction?.NativeAction;
                Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Native callback {battle.NativeHostCallbacks}, frame {battle.Frame}, command/action/effect {action?.Command}/{action?.ActionId}/{action?.MagicId}.");
                throw;
            }
        }
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine(string.Join(Environment.NewLine, observations));
        string result = $"Callback {battle.NativeHostCallbacks}, frame {battle.Frame}, outcome {battle.Outcome}, result {battle.NativeResult}.";
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine(result);
        Assert.True(battle.Outcome == BattleOutcome.Victory && battle.NativeResult == 4, result);
        if (world.Battle == battle)
        {
            world.ApplyBattleInput(new(BattleInputKind.Return));
        }
        Assert.Null(world.Battle);
        NativeLastBattle returned = Assert.IsType<NativeLastBattle>(session.State.LastNativeBattle);
        Assert.Equal(occurrence.OccurrenceId, returned.OccurrenceId);
        Assert.Equal((ushort)813, returned.Formation);
        Assert.Equal((byte)4, returned.Result);
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds.Take(original.AppliedBattleResultIds.Length));
        Assert.Equal(original.AppliedBattleResultIds.Length + 1, session.State.AppliedBattleResultIds.Length);
        Assert.Equal(occurrence.OccurrenceId, session.State.AppliedBattleResultIds[^1]);
    }
}
