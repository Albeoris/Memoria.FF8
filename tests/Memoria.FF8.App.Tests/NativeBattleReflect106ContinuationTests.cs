using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleReflect106ContinuationTests
{
    [Fact]
    public void SelectedGardenEnemyRetiresItsOriginalReflectCast()
    {
        string manifest = TestResources.FixturePath("App.Tests.NativeBattleReflect106ContinuationTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(171, original.FieldId);
        Assert.Null(original.Battle);

        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("selected-reflect-continuation");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods), connectEncounterMods: true);
        using GameAssets selected = new(directory, resources: resources.Resources);
        Assert.Equal(original.CharacterVitals!.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();
        BattleSession battle = world.PrepareBattleEntry(42, flags: 0, seed: checked((byte)saved.Seed), mode: saved.StrategicBattleAtbMode!.Value).Battle;
        BattleCombatant caster = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.SceneSlot == 0 && actor.IsActive);
        NativeBattleAiDefinition ai = Assert.IsType<NativeBattleAiDefinition>(caster.NativeAi);
        int slot = Assert.Single(Enumerable.Range(0, 16), index => ai.Abilities[16 * ai.LevelBand + index] is { Id: 31, Command: 2 });
        NativeBattleAiAbility row = ai.Abilities[16 * ai.LevelBand + slot];
        byte[] authoredSelection = [4, 200, 12, (byte)slot];
        Assert.True(ai.Scripts[1].AsSpan().IndexOf(authoredSelection) >= 0);
        Assert.Single(world.BattleResources.NativeActions, candidate => candidate is { Command: 2, ActionId: 31, MagicId: 106, KernelSection: 1 });
        BattleDiagnosticEnemyAbility selection = new(caster.ModelId, 0, ai.LevelBand, slot, row.Command, row.Id, row.Sequence, TargetSelector: 200);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: caster.Id);
        BattleEnemyActorModel owner = new(new(caster.Id));
        long? launch = null;
        long? retirement = null;
        for (int step = 0; step < 2_000 && battle.Outcome == BattleOutcome.Active; step++)
        {
            if (battle.LastDiagnosticEnemySubmission is null && battle.CanSubmitDiagnosticEnemyAbility(caster.Id, selection))
            {
                battle.SubmitDiagnosticEnemyAbility(caster.Id, selection, 106);
            }
            battle.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep);
            if (battle.Presentation?.Graphics is { OriginalEffect: { ReturnedDescriptor: > 0, Binding.Effect: 106 } effect } graphics && effect.Parameters?.Source == owner)
            {
                Assert.Equal(NativeBattleReflectController.RootDescriptor, effect.ReturnedDescriptor);
                launch ??= graphics.Callback;
            }
            else if (launch is not null)
            {
                retirement = battle.Presentation!.Graphics!.Callback;
                break;
            }
        }
        Assert.True(launch is not null && retirement is not null, "Reflect did not acquire and retire its original descriptor.");
        Assert.NotEqual(0u, caster.NativeStatus1 & (1u << ((int)NativeStatusId.Reflect - 16)));
        Assert.Null(world.Battle);
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Model {caster.ModelId} level {caster.Level} band {ai.LevelBand}, command {row.Command}, action {row.Id}, sequence {row.Sequence}, native callbacks {launch}–{retirement}.");
    }
}
