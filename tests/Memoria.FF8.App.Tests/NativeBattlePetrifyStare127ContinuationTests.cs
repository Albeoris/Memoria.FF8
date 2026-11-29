using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattlePetrifyStare127ContinuationTests
{
    [Fact]
    public void SelectedWinhillEncounterRetiresPetrifyStare()
    {
        VerifyEffectCompletion("App.Tests.NativeBattlePetrifyStare127ContinuationTests.1", 127, 3, 29, 14);
    }

    [Fact]
    public void SelectedWinhillEncounterRetiresElectricDischarge()
    {
        VerifyEffectCompletion("App.Tests.NativeBattlePetrifyStare127ContinuationTests.2", 126, 2, 28, 15, submitNativeRow: true);
    }

    private static void VerifyEffectCompletion(string fixture, ushort effect, int abilitySlot, ushort actionId, byte sequence, bool submitNativeRow = false)
    {
        string manifest = TestResources.FixturePath(fixture);
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameSession session = new(AutoPlayCheckpointStore.Load(snapshot));
        GameState original = session.State;
        Assert.Equal(644, original.FieldId);
        Assert.Equal((byte)2, original.DiscProcess!.SavedDisc204);
        Assert.Null(original.Battle);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile($"winhill-effect-{effect}-continuation");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods), connectEncounterMods: true);
        using GameAssets selected = new(directory, resources: resources.Resources);
        Assert.Equal(original.CharacterVitals!.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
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
            for (int step = 0; step < 128 && world?.Battle is null; step++)
            {
                controller.Advance(1);
                Assert.True(controller.Error is null, controller.Error);
            }

            BattleSession battle = Assert.IsType<BattleSession>(world?.Battle);
            Assert.Equal(1016, battle.EncounterId);
            BattleCombatant enemy = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.SceneSlot == 2 && actor.IsActive);
            NativeBattleAiDefinition ai = Assert.IsType<NativeBattleAiDefinition>(enemy.NativeAi);
            NativeBattleAiAbility row = ai.Abilities[16 * ai.LevelBand + abilitySlot];
            Assert.Equal((16, (byte)8, actionId, sequence), (enemy.ModelId, row.Command, row.Id, row.Sequence));
            BattleDiagnosticEnemyAbility? selectedRow = null;
            if (submitNativeRow)
            {
                selectedRow = new(enemy.ModelId, 2, ai.LevelBand, abilitySlot, row.Command, row.Id, row.Sequence, TargetSelector: 204);
                battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: enemy.Id);
            }

            void AdvancePresentation(BattleSession active)
            {
                active.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep * saved.StrategicBattleSpeedMultiplier!.Value);
                world!.SynchronizeBattlePresentation();
            }

            long? launch = null;
            long? retirement = null;
            for (int step = 0; step < 2_000 && ReferenceEquals(world?.Battle, battle); step++)
            {
                if (selectedRow is null)
                {
                    controller.Advance(1, AdvancePresentation);
                    Assert.True(controller.Error is null, controller.Error);
                }
                else
                {
                    if (battle.LastDiagnosticEnemySubmission is null && battle.CanSubmitDiagnosticEnemyAbility(enemy.Id, selectedRow))
                    {
                        battle.SubmitDiagnosticEnemyAbility(enemy.Id, selectedRow, effect);
                    }
                    AdvancePresentation(battle);
                }
                if (battle.Presentation?.Graphics is { OriginalEffect: { ReturnedDescriptor: > 0 } originalEffect } graphics && originalEffect.Binding.Effect == effect)
                {
                    launch ??= graphics.Callback;
                }
                else if (launch is not null)
                {
                    retirement = battle.Presentation!.Graphics!.Callback;
                    break;
                }
            }

            Assert.True(launch is not null && retirement is not null, $"Native effect {effect} did not acquire and retire its descriptor.");
            Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
            Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Native effect {effect} started at callback {launch} and retired by callback {retirement}.");
        }
        finally
        {
            world?.Dispose();
        }
    }
}
