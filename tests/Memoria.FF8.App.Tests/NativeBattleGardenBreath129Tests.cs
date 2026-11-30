using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleGardenBreath129Tests
{
    [Fact]
    public void SelectedGardenBreathRetiresItsNativeDescriptor()
    {
        string manifest = TestResources.FixturePath("App.Tests.NativeBattleGardenBreath129Tests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(168, original.FieldId);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("selected-garden-breath");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods), connectEncounterMods: true);
        using GameAssets selected = new(directory, resources: resources.Resources);
        Assert.Equal(original.CharacterVitals!.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();
        BattleSession battle = world.PrepareBattleEntry(41, flags: 0, seed: checked((byte)saved.Seed), mode: saved.StrategicBattleAtbMode!.Value).Battle;
        BattleCombatant caster = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.SceneSlot == 0 && actor.IsActive);
        NativeBattleAiDefinition ai = Assert.IsType<NativeBattleAiDefinition>(caster.NativeAi);
        int slot = Assert.Single(Enumerable.Range(0, 16), index => ai.Abilities[16 * ai.LevelBand + index] is { Id: 102, Command: 8 });
        NativeBattleAiAbility row = ai.Abilities[16 * ai.LevelBand + slot];
        Assert.Single(world.BattleResources.NativeActions, candidate => candidate is { Command: 8, ActionId: 102, MagicId: 129 });
        BattleDiagnosticEnemyAbility selection = new(caster.ModelId, 0, ai.LevelBand, slot, row.Command, row.Id, row.Sequence, TargetSelector: 204);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: caster.Id);
        long? launch = null;
        long? retirement = null;
        for (int step = 0; step < 1200 && battle.Outcome == BattleOutcome.Active; step++)
        {
            if (battle.LastDiagnosticEnemySubmission is null && battle.CanSubmitDiagnosticEnemyAbility(caster.Id, selection))
            {
                battle.SubmitDiagnosticEnemyAbility(caster.Id, selection, 129);
            }
            battle.AdvanceNativeGraphicsPresentation(TimeSpan.FromTicks(333_334));
            if (battle.Presentation?.Graphics is { OriginalEffect: { Binding.Effect: 129, ReturnedDescriptor: > 0 } } graphics)
            {
                launch ??= graphics.Callback;
            }
            else if (launch is not null)
            {
                retirement = battle.Presentation!.Graphics!.Callback;
                break;
            }
        }
        Assert.True(launch is not null && retirement is not null, "Breath did not acquire and retire its native descriptor.");
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Model {caster.ModelId}, native callbacks {launch}–{retirement}.");
    }
}
