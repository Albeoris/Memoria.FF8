using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleBreath129ContinuationTests
{
    [Fact]
    public void SelectedWinhillEnemyActionRetiresBreath()
    {
        string manifest = TestResources.FixturePath("App.Tests.NativeBattleBreath129ContinuationTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameSession session = new(AutoPlayCheckpointStore.Load(snapshot));
        GameState original = session.State;
        Assert.Equal(665, original.FieldId);
        Assert.Equal(2, original.CharacterVitals!.GetBattlePartyRows(3).Length);
        Assert.Null(original.Battle);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("selected-breath-continuation");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods), connectEncounterMods: true);
        using GameAssets selected = new(directory, resources: resources.Resources);
        Assert.Equal(original.CharacterVitals.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
        GameWorld? world = null;
        GameWorld OpenWorld() => world ??= new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods) { AutoPlayFastMovement = true };
        void Restore(GameState state)
        {
            world?.Dispose();
            world = null;
            session.Restore(state);
        }

        try
        {
            using AutoPlayController controller = new(session, OpenWorld, Restore, output, deadlineTime: new AutoPlayFullBattleTests.PausedInspectionClock())
            {
                StrategicCombat = true,
                ForwardOnlyDialogue = true,
                RequestedStrategicBattleAtbMode = saved.StrategicBattleAtbMode,
                RequestedStrategicBattleSpeedMultiplier = saved.StrategicBattleSpeedMultiplier,
                CaptureBudgetMiB = 192
            };
            controller.StartFromCurrentState();
            controller.State.StrategicScanSeeded = saved.StrategicScanSeeded;
            controller.State.StrategicCombatActions = saved.StrategicCombatActions;
            controller.State.DialogueSelections = saved.DialogueSelections;
            for (int step = 0; step < 1024 && world?.Battle is null; step++)
            {
                controller.Advance(1);
                Assert.True(controller.Error is null, controller.Error);
            }

            BattleSession battle = Assert.IsType<BattleSession>(world?.Battle);
            Assert.Equal(1005, battle.EncounterId);
            BattleCombatant enemy = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.SceneSlot == 1 && actor.IsActive);
            NativeBattleAiDefinition ai = Assert.IsType<NativeBattleAiDefinition>(enemy.NativeAi);
            BattleNativeAction action = Assert.Single(world!.BattleResources.NativeActions, candidate => candidate is { Command: 8, ActionId: 102, MagicId: 129, KernelSection: 3 });
            int slot = Assert.Single(Enumerable.Range(0, 16), index => ai.Abilities[16 * ai.LevelBand + index] is { Command: 8, Id: 102 });
            NativeBattleAiAbility row = ai.Abilities[16 * ai.LevelBand + slot];
            BattleDiagnosticEnemyAbility selection = new(enemy.ModelId, 1, ai.LevelBand, slot, row.Command, row.Id, row.Sequence, TargetSelector: 204);
            Assert.Equal(action.ActionId, selection.ActionId);
            battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: enemy.Id);

            long? launch = null;
            long? retirement = null;
            for (int step = 0; step < 2_000 && ReferenceEquals(world?.Battle, battle); step++)
            {
                if (battle.LastDiagnosticEnemySubmission is null && battle.CanSubmitDiagnosticEnemyAbility(enemy.Id, selection))
                {
                    battle.SubmitDiagnosticEnemyAbility(enemy.Id, selection, 129);
                }
                battle.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep * saved.StrategicBattleSpeedMultiplier!.Value);
                world!.SynchronizeBattlePresentation();
                if (battle.Presentation?.Graphics is { OriginalEffect: { ReturnedDescriptor: > 0, Binding.Effect: 129 } } graphics)
                {
                    launch ??= graphics.Callback;
                }
                else if (launch is not null)
                {
                    retirement = battle.Presentation!.Graphics!.Callback;
                    break;
                }
            }

            Assert.True(launch is not null && retirement is not null, "Breath did not acquire and retire its original native descriptor.");
            Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
            Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Breath effect 129 from model {enemy.ModelId}, native ability slot {slot}, command {row.Command}, action {row.Id}, sequence {row.Sequence}, admitted at callback {launch}, retired by {retirement}.");
        }
        finally
        {
            world?.Dispose();
        }
    }
}
