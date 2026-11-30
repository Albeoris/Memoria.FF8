using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleDispel109ContinuationTests
{
    [Fact]
    public void SelectedNativeMagicUsesDispelResourcesThroughContactAndRetirement()
    {
        string manifest = TestResources.FixturePath("App.Tests.NativeBattleDispel109ContinuationTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        BattleEncounterOccurrence occurrence = Assert.IsType<BattleEncounterOccurrence>(original.PendingBattleEncounter);
        Assert.Equal(175, occurrence.Formation);
        Assert.Null(original.Battle);

        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("selected-dispel-continuation");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods), connectEncounterMods: true);
        using GameAssets selected = new(directory, resources: resources.Resources);
        Assert.Equal(original.CharacterVitals!.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);

        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: saved.StrategicBattleAtbMode!.Value, NativeSeed: checked((byte)saved.Seed)));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);

        using BattleAssets battleAssets = new(directory, resources.Resources);
        int dispel = Assert.Single(battleAssets.ActionDefinitions, action => action.Ability == BattleAbility.Magic && action.Name == "Dispel").Id;
        BattleCombatant ally = Assert.Single(battle.Combatants, actor => actor.Id == "party-4");
        TimeSpan elapsed = BattlePresentationTiming.ElapsedForCallbacks(1);
        long? launch = null;
        long? retirement = null;
        string? caster = null;
        int maximumTargetAge = 0;
        for (int frame = 0; frame < 1_500; frame++)
        {
            BattleInput input = battle.PlanStrategicAutoPlayInput(saved.StrategicCombatActions);
            if (caster is null && input is { Kind: BattleInputKind.Action, Ability: BattleAbility.Magic })
            {
                caster = input.ActorId;
                world.ApplyBattleInput(input with { ActionId = dispel, TargetId = ally.Id });
            }
            else if (input.Kind != BattleInputKind.Action && input.Kind != BattleInputKind.Tick)
            {
                world.ApplyBattleInput(input);
            }

            battle.AdvanceNativeGraphicsPresentation(elapsed);
            world.SynchronizeBattlePresentation();
            if (battle.Presentation?.Graphics is { OriginalEffect: { Binding.Effect: 109, Dispel109: not null } effect } graphics)
            {
                NativeBattleDispel109Resources effectResources = Assert.IsType<NativeBattleDispel109Resources>(effect.Binding.Dispel109Resources);
                Assert.Equal(0x4941Eu, effectResources.Sound);
                Assert.Equal(0x2E10, effectResources.Animation.Data.Length);
                Assert.Equal(0x828, effectResources.Camera.Data.Length);
                if (effect.ReturnedDescriptor == 0 && launch is not null)
                {
                    retirement = battle.Frame;
                    break;
                }
                Assert.Equal(0x2521AB0u, effect.ReturnedDescriptor);
                launch ??= battle.Frame;
                if (effect.Pools.Length > 1)
                {
                    foreach (NativeBattleModulePoolTask target in effect.Pools[1].Slots.Where(task => (task.Flags & 1) != 0))
                    {
                        maximumTargetAge = Math.Max(maximumTargetAge, target.ReadWord(12));
                    }
                }
            }
            else if (launch is not null)
            {
                retirement = battle.Frame;
                break;
            }
        }

        Assert.NotNull(caster);
        Assert.True(retirement > launch && maximumTargetAge >= 68, $"Dispel {dispel} cast by {caster}: launch={launch}, retirement={retirement}, target age={maximumTargetAge}, last frame={battle.Frame}.");
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Native Dispel cast by {caster}, battle frames {launch}–{retirement}, maximum target age {maximumTargetAge}.");
    }
}
