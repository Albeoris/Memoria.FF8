using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleInfirmarySequenceTests
{
    [Fact]
    public void OriginalInfirmaryEnemyEntryRetiresItsActionWithoutChangingHitPoints()
    {
        string manifest = TestResources.FixturePath("App.Tests.NativeBattleInfirmarySequenceTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(227, original.FieldId);
        Assert.Null(original.Battle);

        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("selected-infirmary-sequence");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods), connectEncounterMods: true);
        using GameAssets selected = new(directory, resources: resources.Resources);
        Assert.Equal(original.CharacterVitals!.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();
        BattleSession battle = world.PrepareBattleEntry(838, flags: 0, seed: checked((byte)saved.Seed), mode: saved.StrategicBattleAtbMode!.Value).Battle;
        BattleCombatant caster = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.SceneSlot == 0 && actor.IsActive);
        NativeBattleAiDefinition ai = Assert.IsType<NativeBattleAiDefinition>(caster.NativeAi);
        NativeBattleAiAbility row = Assert.Single(ai.Abilities.Skip(16 * ai.LevelBand).Take(16), candidate => candidate is { Id: 74, Command: 8 });
        BattleNativeAction attack = Assert.Single(world.BattleResources.NativeActions, candidate => candidate is { Command: 8, ActionId: 74, MagicId: 0 });
        Assert.Equal((69, (byte)12), (caster.ModelId, row.Sequence));
        Assert.Equal((0, 0, 0, 0u), ((int)attack.AttackType, (int)attack.Power, (int)attack.Statuses0, attack.Statuses1));
        NativeBattleGraphicsResource resource = battle.CaptureForContinuation().ReadFixtureGraphicsDefinition()!.Bindings.Single(binding => binding.ActorId == caster.Id).Resource;
        string program = Convert.ToHexString(resource.SequenceSection.AsSpan(resource.SequenceStart(row.Sequence), resource.SequenceEnd(row.Sequence) - resource.SequenceStart(row.Sequence)));
        Assert.Equal("BB01A806A000A1E6FD", program);
        BattleEnemyActorModel owner = new(new(caster.Id));
        int[] hp = battle.Combatants.Select(actor => actor.CurrentHp).ToArray();
        TimeSpan elapsed = PresentationTiming.SimulationStep * saved.StrategicBattleSpeedMultiplier!.Value;
        BattleSession? continuation = null;
        long? fadeCallback = null;
        for (int callback = 0; callback < 250; callback++)
        {
            battle.AdvanceNativeGraphicsPresentation(elapsed);
            if (continuation is not null)
            {
                continuation.AdvanceNativeGraphicsPresentation(elapsed);
            }
            else if (battle.Presentation?.Graphics is { } graphics && graphics.ActorModels.TryGet(owner, out NativeBattleGraphicsModel? model) && model.Kind5 == 6 &&
                battle.ReadStrategicAutoPlayHostedProgress() is { AiStage: 0, SelectedAction: 74, SelectedEffect: 0, ContactOccurrences: 0 })
            {
                fadeCallback = graphics.Callback;
                continuation = battle.ForkForContinuation();
            }
            if (continuation is not null && battle.NativeEntryReady && !caster.IsActive && battle.ReadStrategicAutoPlayHostedProgress() is not { SelectedAction: 74 })
            {
                break;
            }
        }
        Assert.True(battle.NativeEntryReady, $"Native entry stalled at {battle.Frame}/{battle.NativeHostCallbacks}: {battle.ReadStrategicAutoPlayHostedProgress()}.");
        Assert.NotNull(continuation);
        Assert.True(continuation.NativeEntryReady);
        Assert.Equal(battle.NativeHostCallbacks, continuation.NativeHostCallbacks);
        Assert.False(caster.IsActive);
        Assert.False(continuation.Combatants.Single(actor => actor.Id == caster.Id).IsActive);
        Assert.True(!battle.Presentation!.Graphics!.ActorModels.TryGet(owner, out NativeBattleGraphicsModel? retired) || retired.Flags0 == 0);
        Assert.Equal(hp, battle.Combatants.Select(actor => actor.CurrentHp));
        Assert.Equal(hp, continuation.Combatants.Select(actor => actor.CurrentHp));
        Assert.Null(world.Battle);
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Model {caster.ModelId} level {caster.Level} band {ai.LevelBand} ran native fade at callback {fadeCallback} and continued in both branches through entry at callback {battle.NativeHostCallbacks}.");
    }
}
