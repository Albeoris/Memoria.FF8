using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleChainGun190ContinuationTests
{
    [Fact]
    public void SelectedPrisonEnemyTurnRetiresChainGun()
    {
        string manifest = TestResources.FixturePath("App.Tests.NativeBattleChainGun190ContinuationTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameSession session = new(AutoPlayCheckpointStore.Load(snapshot));
        GameState original = session.State;
        Assert.Equal(796, original.FieldId);
        Assert.Equal(3, original.CharacterVitals!.GetBattlePartyRows(3).Length);
        Assert.Null(original.Battle);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("selected-chain-gun-continuation");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods), connectEncounterMods: true);
        using GameAssets selected = new(directory, resources: resources.Resources);
        Assert.Equal(original.CharacterVitals.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
        using GameWorld world = new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();
        string fieldProgramHash = world.Events.Capture().GetProperty("ProgramHash").GetString()!;
        RandomEncounterSessionState encounters = session.State.RandomEncounters!;
        RandomEncounterRequest opening = new(SceneKind.Field, original.FieldId, world.Events.Frame, 156, fieldProgramHash);
        session.SetRandomEncounters(encounters with { Pending = opening });
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: saved.StrategicBattleAtbMode!.Value, NativeSeed: checked((byte)saved.Seed)));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        Assert.Equal(156, battle.EncounterId);
        BattleCombatant enemy = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.SceneSlot == 1 && actor.IsActive);
        NativeBattleAiDefinition ai = Assert.IsType<NativeBattleAiDefinition>(enemy.NativeAi);
        Assert.Single(world.BattleResources.NativeActions, candidate => candidate is { Command: 8, ActionId: 154, MagicId: 190, KernelSection: 3 });
        int slot = Assert.Single(Enumerable.Range(0, 16), index => ai.Abilities[16 * ai.LevelBand + index] is { Command: 8, Id: 154 });
        NativeBattleAiAbility row = ai.Abilities[16 * ai.LevelBand + slot];

        BattleDiagnosticEnemyAbility selection = new(enemy.ModelId, 1, ai.LevelBand, slot, row.Command, row.Id, row.Sequence, TargetSelector: 201);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: enemy.Id);
        BattleEnemyActorModel owner = new(new(enemy.Id));
        long? launch = null;
        long? retirement = null;
        for (int step = 0; step < 2_500 && ReferenceEquals(world.Battle, battle); step++)
        {
            if (battle.LastDiagnosticEnemySubmission is null && battle.CanSubmitDiagnosticEnemyAbility(enemy.Id, selection))
            {
                battle.SubmitDiagnosticEnemyAbility(enemy.Id, selection, 190);
            }
            battle.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep * saved.StrategicBattleSpeedMultiplier!.Value);
            world.SynchronizeBattlePresentation();
            if (battle.Presentation?.Graphics is { OriginalEffect: { ReturnedDescriptor: > 0, Binding.Effect: 190 } effect } graphics && effect.Parameters?.Source == owner)
            {
                Assert.Equal(NativeBattleChainGun190Profile.RootDescriptor, effect.ReturnedDescriptor);
                launch ??= graphics.Callback;
            }
            else if (launch is not null)
            {
                retirement = battle.Presentation!.Graphics!.Callback;
                break;
            }
        }

        Assert.True(launch is not null && retirement is not null, "Chain Gun did not acquire and retire its original native descriptor.");
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Chain Gun effect 190, model {enemy.ModelId}, native ability slot {slot}, command {row.Command}, action {row.Id}, sequence {row.Sequence}, admitted at callback {launch}, retired by {retirement}.");
    }
}
