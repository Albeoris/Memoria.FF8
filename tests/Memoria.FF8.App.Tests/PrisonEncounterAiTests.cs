using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class PrisonEncounterAiTests
{
    [Fact]
    public void InstalledPrisonAuraStoneUsesTheOriginalRecipientAndSurvivesAFork()
    {
        string manifest = TestResources.FixturePath("App.Tests.PrisonEncounterAiTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(808, original.FieldId);
        Assert.Equal(161, original.PendingBattleEncounter?.Formation);
        Assert.Null(original.Battle);

        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("selected-prison-ai");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods), connectEncounterMods: true);
        using GameAssets selected = new(directory, resources: resources.Resources);
        Assert.Equal(original.CharacterVitals!.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();
        NativeBattleCompletion request = Assert.IsType<NativeBattleCompletion>(world.Events.PendingInteractiveBattle);
        Assert.Equal(161, request.Encounter);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: saved.StrategicBattleAtbMode!.Value, NativeSeed: checked((byte)saved.Seed)));

        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        Assert.Equal(161, battle.EncounterId);
        BattleCombatant elite = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.SceneSlot == 2 && actor.ModelId == 72);
        NativeBattleAiDefinition ai = Assert.IsType<NativeBattleAiDefinition>(elite.NativeAi);
        Assert.Equal(1, ai.LevelBand);
        Assert.Equal(new NativeBattleAiAbility(4, 11, 20), ai.Abilities[23]);
        Assert.Equal(new byte[] { 2, 9, 200, 3, 17, 0, 46, 0 }, ai.Scripts[1][810..818]);
        Assert.Equal(new byte[] { 38, 0, 17, 3, 24, 12, 7 }, ai.Scripts[1][943..950]);
        Assert.Single(world.BattleResources.NativeActions, action => action is { Command: 4, ActionId: 20, KernelSection: 7, KernelIndex: 20, MagicId: 111, Power: 0, Statuses1: 0x100 });
        string[] recipients = battle.Combatants.Where(actor => !actor.IsPlayer && actor.ModelId == 1).Select(actor => actor.Id).ToArray();
        Assert.Equal(2, recipients.Length);

        HashSet<int> previousUses = saved.StrategicCombatActions ?? [];
        TimeSpan elapsed = PresentationTiming.SimulationStep * saved.StrategicBattleSpeedMultiplier!.Value;
        for (int frame = 0; frame < 3000 && battle.Outcome == BattleOutcome.Active && !UsingAuraStone(battle); frame++)
        {
            previousUses.UnionWith(battle.StrategicAutoPlayCompletedUses);
            BattleInput input = battle.PlanStrategicAutoPlayInput(previousUses);
            if (input.Kind != BattleInputKind.Tick)
            {
                world.ApplyBattleInput(input);
            }
            battle.AdvanceNativeGraphicsPresentation(elapsed);
            world.SynchronizeBattlePresentation();
        }
        Assert.True(UsingAuraStone(battle), "The original Elite Soldier turn did not select Aura Stone.");
        BattleSnapshot selectedTurn = battle.Capture();
        BattleSession restored = battle.ForkForContinuation();
        for (int frame = 0; frame < 600 && UsingAuraStone(battle); frame++)
        {
            battle.AdvanceNativeGraphicsPresentation(elapsed);
            restored.AdvanceNativeGraphicsPresentation(elapsed);
            Assert.Equal(battle.ActiveAction, restored.ActiveAction);
        }
        Assert.False(UsingAuraStone(battle));
        BattleSnapshot completedTurn = battle.Capture();
        BattleCombatantSnapshot target = Assert.Single(completedTurn.Combatants, actor => (actor.NativeStatus!.Battle & 0x100) != 0);
        Assert.Contains(target.Id, recipients);
        Assert.Equal(selectedTurn.Combatants.Single(actor => actor.Id == target.Id).CurrentHp, target.CurrentHp);
        Assert.Equal(selectedTurn.Items, completedTurn.Items);
        Assert.Equal(JsonSerializer.Serialize(completedTurn), JsonSerializer.Serialize(restored.Capture()));
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Original field 808 formation 161: Elite Soldier at level {elite.Level} selected item 20 and applied Aura to {target.Id} (frames {selectedTurn.Frame}–{completedTurn.Frame}).");

        static bool UsingAuraStone(BattleSession current)
        {
            return current.ReadStrategicAutoPlayHostedProgress() is { AiStage: 1, SelectedAction: 20, SelectedEffect: 111 };
        }
    }
}
