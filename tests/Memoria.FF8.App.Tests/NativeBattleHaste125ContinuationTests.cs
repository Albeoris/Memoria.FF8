using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleHaste125ContinuationTests
{
    [Fact]
    public void SelectedWinhillEncounterRetiresAnEarnedHasteCast()
    {
        string manifest = TestResources.FixturePath("App.Tests.NativeBattleHaste125ContinuationTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameSession session = new(AutoPlayCheckpointStore.Load(snapshot));
        GameState original = session.State;
        Assert.Equal(669, original.FieldId);
        Assert.Equal(2, original.CharacterVitals!.GetBattlePartyRows(3).Length);
        Assert.Null(original.Battle);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("selected-haste-continuation");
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
            Assert.Equal(122, battle.EncounterId);
            BattleCombatant caster = Assert.Single(battle.Combatants, actor => actor.IsPlayer && actor.Id == "party-0");
            int stock = caster.NativeMagicInventory.Single(row => row.SpellId == 35).Count;
            Assert.True(stock > 0);
            battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: caster.Id);

            bool queued = false;
            long? launch = null;
            long? retirement = null;
            for (int step = 0; step < 2_000 && ReferenceEquals(world?.Battle, battle); step++)
            {
                if (!queued && battle.CanChoosePlayerCommand(caster.Id))
                {
                    world!.ApplyBattleInput(new(BattleInputKind.Action, ActorId: caster.Id, TargetId: caster.Id, Ability: BattleAbility.Magic, ActionId: 35));
                    queued = true;
                }
                battle.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep * saved.StrategicBattleSpeedMultiplier!.Value);
                world!.SynchronizeBattlePresentation();
                if (battle.Presentation?.Graphics is { OriginalEffect: { ReturnedDescriptor: > 0, Binding.Effect: 125 } } graphics)
                {
                    launch ??= graphics.Callback;
                }
                else if (launch is not null)
                {
                    retirement = battle.Presentation!.Graphics!.Callback;
                    break;
                }
            }

            Assert.True(queued && launch is not null && retirement is not null, "Haste did not acquire and retire its original native descriptor.");
            Assert.NotEqual(0u, caster.NativeStatus1 & (1u << ((int)NativeStatusId.Haste - 16)));
            Assert.Equal(stock - 1, caster.NativeMagicInventory.Single(row => row.SpellId == 35).Count);
            Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
            Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Haste effect 125 admitted at callback {launch}, retired by {retirement}.");
        }
        finally
        {
            world?.Dispose();
        }
    }
}
