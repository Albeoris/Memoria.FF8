using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleEffect313ContinuationTests
{
    [Fact]
    public void SelectedPrisonSoldierTurnRetiresEffect313()
    {
        string manifest = TestResources.FixturePath("App.Tests.NativeBattleEffect313ContinuationTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(808, original.FieldId);
        Assert.Equal(161, original.PendingBattleEncounter?.Formation);
        Assert.Null(original.Battle);

        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("selected-effect313-continuation");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods), connectEncounterMods: true);
        using GameAssets selected = new(directory, resources: resources.Resources);
        Assert.Equal(original.CharacterVitals!.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();
        Assert.Equal<ushort?>(161, world.Events.PendingInteractiveBattle?.Encounter);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: saved.StrategicBattleAtbMode!.Value, NativeSeed: checked((byte)saved.Seed)));

        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        BattleCombatant soldier = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.SceneSlot == 0 && actor.ModelId == 1);
        NativeBattleAiDefinition ai = Assert.IsType<NativeBattleAiDefinition>(soldier.NativeAi);
        int slot = Assert.Single(Enumerable.Range(0, 16), index => ai.Abilities[16 * ai.LevelBand + index] is { Id: 200, Command: 8 });
        NativeBattleAiAbility row = ai.Abilities[16 * ai.LevelBand + slot];
        BattleNativeAction action = Assert.Single(world.BattleResources.NativeActions, candidate => candidate.Command == row.Command && candidate.ActionId == row.Id && candidate.MagicId == 313);
        byte[] turn = ai.Scripts[1];
        Assert.True(turn[97] == 4 && turn[99] == 12 && turn[100] == slot, $"Unexpected effect 313 turn bytes: {Convert.ToHexString(turn[81..104])}.");
        BattleDiagnosticEnemyAbility selection = new(soldier.ModelId, 0, ai.LevelBand, slot, row.Command, row.Id, row.Sequence, TargetSelector: turn[98]);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: soldier.Id);
        BattleEnemyActorModel owner = new(new(soldier.Id));
        TimeSpan elapsed = PresentationTiming.SimulationStep * saved.StrategicBattleSpeedMultiplier!.Value;
        long? launch = null;
        long? retirement = null;
        for (int step = 0; step < 2500 && ReferenceEquals(world.Battle, battle); step++)
        {
            if (battle.LastDiagnosticEnemySubmission is null && battle.CanSubmitDiagnosticEnemyAbility(soldier.Id, selection))
            {
                battle.SubmitDiagnosticEnemyAbility(soldier.Id, selection, 313);
            }
            battle.AdvanceNativeGraphicsPresentation(elapsed);
            world.SynchronizeBattlePresentation();
            if (battle.Presentation?.Graphics is { OriginalEffect: { ReturnedDescriptor: > 0, Binding.Effect: 313 } effect } graphics && effect.Parameters?.Source == owner)
            {
                Assert.Equal(NativeBattleEffect313Profile.RootDescriptor, effect.ReturnedDescriptor);
                launch ??= graphics.Callback;
            }
            else if (launch is not null)
            {
                retirement = battle.Presentation!.Graphics!.Callback;
                break;
            }
        }

        Assert.True(launch is not null && retirement is not null, "The original Soldier turn did not acquire and retire the effect 313 descriptor.");
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"{action.Name}, model {soldier.ModelId}, level {soldier.Level} band {ai.LevelBand}, command {row.Command}, action {row.Id}, sequence {row.Sequence}, target selector {selection.TargetSelector}, admitted at callback {launch}, retired by {retirement}.");
    }
}
