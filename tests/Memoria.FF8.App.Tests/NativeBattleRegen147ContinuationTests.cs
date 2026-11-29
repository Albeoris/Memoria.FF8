using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleRegen147ContinuationTests
{
    [Fact]
    public void SelectedPrisonEncounterRetiresAnEarnedRegenCast()
    {
        string manifest = TestResources.FixturePath("App.Tests.NativeBattleRegen147ContinuationTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameSession session = new(AutoPlayCheckpointStore.Load(snapshot));
        GameState original = session.State;
        Assert.Equal(795, original.FieldId);
        Assert.Equal(3, original.CharacterVitals!.GetBattlePartyRows(3).Length);
        Assert.Null(original.Battle);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("selected-regen-continuation");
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
            Assert.Equal(153, battle.EncounterId);
            BattleCombatant caster = Assert.Single(battle.Combatants, actor => actor.IsPlayer && actor.Id == "party-0");
            Assert.Single(world!.BattleResources.NativeActions, action => action is { Command: 2, ActionId: 26, MagicId: 147, KernelSection: 1 });
            BattleCombatant source = battle.Combatants.First(actor => !actor.IsPlayer && actor.IsActive && actor.NativeDrawSlots.Any(slot => slot.Id == 26));
            Assert.DoesNotContain(caster.NativeMagicInventory, row => row.SpellId == 26);
            int stockAtCast = 0;
            battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: caster.Id);

            bool queued = false;
            long? launch = null;
            long? retirement = null;
            for (int step = 0; step < 2_000 && ReferenceEquals(world?.Battle, battle); step++)
            {
                if (!queued && battle.CanChoosePlayerCommand(caster.Id))
                {
                    stockAtCast = caster.NativeMagicInventory.SingleOrDefault(row => row.SpellId == 26)?.Count ?? 0;
                    if (stockAtCast == 0)
                    {
                        world!.ApplyBattleInput(new(BattleInputKind.Action, ActorId: caster.Id, TargetId: source.Id, Ability: BattleAbility.Draw, ActionId: 26));
                    }
                    else
                    {
                        world!.ApplyBattleInput(new(BattleInputKind.Action, ActorId: caster.Id, TargetId: caster.Id, Ability: BattleAbility.Magic, ActionId: 26));
                        queued = true;
                    }
                }
                battle.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep * saved.StrategicBattleSpeedMultiplier!.Value);
                world!.SynchronizeBattlePresentation();
                if (battle.Presentation?.Graphics is { OriginalEffect: { ReturnedDescriptor: 0x2476678, Binding.Effect: 147 } } graphics)
                {
                    launch ??= graphics.Callback;
                }
                else if (launch is not null)
                {
                    retirement = battle.Presentation!.Graphics!.Callback;
                    break;
                }
            }

            Assert.True(queued && launch is not null && retirement is not null, "Regen did not acquire and retire its original native descriptor.");
            Assert.NotEqual(0u, caster.NativeStatus1 & (1u << ((int)NativeStatusId.Regen - 16)));
            Assert.Equal(stockAtCast - 1, caster.NativeMagicInventory.SingleOrDefault(row => row.SpellId == 26)?.Count ?? 0);
            Assert.Contains(battle.Events, entry => entry.Kind == "Draw" && entry.Amount > 0 && entry.ActorId == caster.Id);
            Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
            Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Regen effect 147 admitted at callback {launch}, retired by {retirement}.");
        }
        finally
        {
            world?.Dispose();
        }
    }
}
