using System.Text.Json;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class StrategicProtectedEnemyTests
{
    [Fact]
    public void AuthoredDefeatActorSurvivesOrdinaryStrategicCombat()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicProtectedEnemyTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(349, original.FieldId);
        Assert.Null(original.PendingBattleEncounter);
        Assert.Null(original.Battle);

        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-protected-enemy");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(original);
        MovieClock clock = new(session, directory, Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS"), resources.ResolveGameFile);
        using GameWorld world = new(session, directory, clock, resources: resources.Resources, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods)
        {
            AutoPlayFastMovement = true
        };
        using AutoPlayController controller = new(session, () => world, _ => throw new InvalidOperationException("The selected battle must continue from its live native request."), output, deadlineTime: new AutoPlayFullBattleTests.PausedInspectionClock())
        {
            StrategicCombat = true,
            ForwardOnlyDialogue = true,
            PlayMovies = true,
            RequestedStrategicBattleAtbMode = saved.StrategicBattleAtbMode,
            RequestedStrategicBattleSpeedMultiplier = saved.StrategicBattleSpeedMultiplier,
            CaptureBudgetMiB = 64
        };
        controller.StartFromCurrentState();
        controller.State.StrategicScanSeeded = saved.StrategicScanSeeded;
        controller.State.StrategicCombatActions = saved.StrategicCombatActions;
        controller.State.DialogueSelections = saved.DialogueSelections;
        for (int step = 0; step < 3000 && world.Battle is null; step++)
        {
            controller.Advance(1, advanceMoviePresentation: (_, _) => clock.AdvanceFrames(3));
            Assert.Null(controller.Error);
        }

        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        Assert.Equal(796, battle.EncounterId);
        string occurrence = Assert.IsType<BattleEncounterOccurrence>(session.State.PendingBattleEncounter).OccurrenceId;
        BattleCombatant hostage = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.ModelId == 113 && actor.SceneSlot == 1);
        BattleCombatant adel = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.ModelId == 112 && actor.SceneSlot == 0);
        Assert.Equal(new byte[] { 24, 1, 57, 0 }, hostage.NativeAi!.Scripts[3].Take(4));
        CheckTargetSafety(battle, hostage, adel);
        NativeCharacterVitals prepared = session.State.CharacterVitals!;
        byte[] activeRows = prepared.GetBattlePartyRows(3);
        Assert.All(activeRows, row => Assert.Equal(0, original.CharacterVitals!.GetMagicCount(row, 23)));
        Assert.Equal(2, activeRows.Count(row => prepared.GetMagicCount(row, 23) == 1));
        Assert.All(activeRows, row => Assert.Equal(0u, original.CharacterVitals!.Records[row].Junction.Abilities));
        Assert.Equal(2, activeRows.Count(row => prepared.Records[row].Junction.Abilities != 0));
        Assert.Equal(original.CharacterVitals!.Records.Sum(actor => actor.MagicInventory.Where(stock => stock.SpellId == 23).Sum(stock => stock.Count)),
            prepared.Records.Sum(actor => actor.MagicInventory.Where(stock => stock.SpellId == 23).Sum(stock => stock.Count)));
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Native preparation: {string.Join(", ", battle.Combatants.Where(actor => actor.IsPlayer).Select(actor => $"{actor.Id} strength {actor.Attack}, maximum HP {actor.MaximumHp}"))}.");
        HashSet<int> usedActions = saved.StrategicCombatActions!;
        HashSet<(string Actor, int Spell)> hostageCasts = [];
        List<string> hostageCastAdmissions = [];
        HashSet<int> limits = [];
        bool regen = false;
        bool shell = false;
        TimeSpan elapsed = PresentationTiming.SimulationStep * saved.StrategicBattleSpeedMultiplier!.Value;
        const int callbackHorizon = 30_000;
        Queue<string> trend = new();
        int lastHp = hostage.CurrentHp;
        uint lastStatuses = hostage.NativeStatus1;
        for (int step = 0; step < 50_000 && battle.NativeHostCallbacks.GetValueOrDefault() < callbackHorizon && battle.Outcome == BattleOutcome.Active; step++)
        {
            usedActions.UnionWith(battle.StrategicAutoPlayCompletedUses);
            BattleInput input = battle.PlanStrategicAutoPlayInput(usedActions);
            if (input.Kind != BattleInputKind.Tick)
            {
                if (input.Kind == BattleInputKind.Action && !input.StrategicEmergencyCure && input.Ability is BattleAbility.Magic or BattleAbility.Item or BattleAbility.GuardianForce)
                {
                    Assert.True(battle.CanUseStrategicResource(input.ActorId!, input.Ability, input.ActionId));
                }
                if (input.Kind == BattleInputKind.Action && input.Ability == BattleAbility.LimitBreak)
                {
                    limits.Add(input.ActionId >> 16);
                }
                if (input.Kind == BattleInputKind.Action && input.TargetId == hostage.Id)
                {
                    Assert.True(input.Ability is BattleAbility.Magic or BattleAbility.Item or BattleAbility.NativeCommand);
                    if (input.Ability == BattleAbility.Magic)
                    {
                        Assert.True(hostageCasts.Add((input.ActorId!, input.ActionId)));
                        hostageCastAdmissions.Add($"{battle.NativeHostCallbacks}:{input.ActorId}/{input.ActionId}@{hostage.CurrentHp}");
                    }
                }
                world.ApplyBattleInput(input);
            }
            try
            {
                battle.AdvanceNativeGraphicsPresentation(elapsed);
                world.SynchronizeBattlePresentation();
                regen |= (hostage.NativeStatus1 & 0x10) != 0;
                shell |= (hostage.NativeStatus1 & 0x40) != 0;
                if (hostage.CurrentHp != lastHp || lastStatuses != hostage.NativeStatus1)
                {
                    if (Math.Abs(hostage.CurrentHp - lastHp) > 400 || lastStatuses != hostage.NativeStatus1)
                    {
                        trend.Enqueue($"{battle.NativeHostCallbacks}: {lastHp}>{hostage.CurrentHp} {lastStatuses:X}>{hostage.NativeStatus1:X}, by {hostage.LastAttackerId}/{hostage.LastNativeAction?.Command}/{hostage.LastNativeAction?.ActionId}.");
                        if (trend.Count > 10)
                        {
                            trend.Dequeue();
                        }
                    }
                    lastHp = hostage.CurrentHp;
                    lastStatuses = hostage.NativeStatus1;
                }
            }
            catch
            {
                BattleNativeAction? action = battle.ActiveAction?.NativeAction;
                Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Native callback {battle.NativeHostCallbacks}, frame {battle.Frame}, command/action/effect {action?.Command}/{action?.ActionId}/{action?.MagicId}; Adel {adel.CurrentHp}, hostage {hostage.CurrentHp}.");
                throw;
            }
        }

        string result = $"Callback {battle.NativeHostCallbacks}, frame {battle.Frame}, outcome {battle.Outcome}, Adel {adel.CurrentHp}, hostage {hostage.CurrentHp}, chosen hostage spells {hostageCasts.Count}, Regen {regen}, Shell {shell}, Limit commands {string.Join(",", limits)}.";
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine(result);
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Native hostage casts: {string.Join(", ", hostageCastAdmissions)}.");
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine(string.Join(Environment.NewLine, trend));
        Assert.True(battle.Outcome == BattleOutcome.Victory && battle.NativeResult == 4 && hostage.CurrentHp > 0, result);
        Assert.True(regen && shell, result);
        Assert.DoesNotContain(battle.Events, item => item.TargetId == hostage.Id && item.Amount > 0 && item.Ability != BattleAbility.EnemyAbility && item.Kind is "Damage" or "EffectDamage" &&
            battle.Combatants.Any(actor => actor.Id == item.ActorId && actor.IsPlayer));
        Assert.Null(world.Battle);
        NativeLastBattle returned = Assert.IsType<NativeLastBattle>(session.State.LastNativeBattle);
        Assert.Equal((ushort)796, returned.Formation);
        Assert.Equal((byte)4, returned.Result);
        Assert.Equal(occurrence, returned.OccurrenceId);
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds.Take(original.AppliedBattleResultIds.Length));
        Assert.Equal(original.AppliedBattleResultIds.Length + 1, session.State.AppliedBattleResultIds.Length);
        Assert.Equal(occurrence, session.State.AppliedBattleResultIds[^1]);
    }

    private static void CheckTargetSafety(BattleSession battle, BattleCombatant hostage, BattleCombatant adel)
    {
        BattleCombatant caster = battle.Combatants.First(actor => actor.IsPlayer);
        BattleCombatant ally = battle.Combatants.First(actor => actor.IsPlayer && actor != caster);
        BattleActionDefinition single = battle.ReadDefinition().ActionDefinitions.Single(action => action.Ability == BattleAbility.Magic && action.Id == 1);
        BattleActionDefinition group = single with { AllTargets = true, NativeAction = single.NativeAction! with { TargetFlags = 0x40 } };
        Assert.False(battle.CanUseStrategicActionWithProtectedEnemy(caster, single, hostage, hostage));
        Assert.False(battle.CanUseStrategicActionWithProtectedEnemy(caster, group, adel, hostage));
        Assert.True(battle.CanUseStrategicActionWithProtectedEnemy(caster, single, adel, hostage));

        BattleActionDefinition cure = battle.ReadDefinition().ActionDefinitions.Single(action => action.Ability == BattleAbility.Magic && action.Id == 22);
        int originalHp = hostage.CurrentHp;
        uint originalStatus = ally.NativeStatus1;
        try
        {
            // These forecasts do not submit an action or advance the real encounter.
            hostage.CurrentHp = hostage.MaximumHp / 2;
            Assert.True(BattleSession.IsValidSelectedActionTarget(caster, cure, hostage));
            Assert.True(battle.CanUseStrategicActionWithProtectedEnemy(caster, cure, hostage, hostage));
            Assert.True(battle.CanUseStrategicActionWithProtectedEnemy(caster, cure, ally, hostage));
            ally.NativeStatus1 |= 0x80;
            Assert.False(battle.CanUseStrategicActionWithProtectedEnemy(caster, cure, ally, hostage));
        }
        finally
        {
            hostage.CurrentHp = originalHp;
            ally.NativeStatus1 = originalStatus;
        }
    }
}
