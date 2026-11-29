using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class StrategicMissileBaseBattleTests
{
    [Fact]
    public void LethalPressureDefersStockAndTheOriginalPartyWins()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicMissileBaseBattleTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(769, original.FieldId);
        Assert.Null(original.PendingBattleEncounter);

        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("selected-strategic-battle");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods), connectEncounterMods: true);
        using GameAssets selected = new(directory, resources: resources.Resources);
        Assert.Equal(original.CharacterVitals!.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods) { AutoPlayFastMovement = true };
        world.EnsureField();
        AutoPlayTarget line = Assert.Single(world.DiscoverAutoPlayTargets(), target => target.Id == "769:line:24:0:0");
        Assert.True(world.WalkAutoPlayApproach(line, () => { }).ContactTriggered);
        PlayerAction wait = new(PlayerActionKind.Wait, Frames: 300, WaitWhilePlayable: true);
        Assert.True(world.Apply(wait).Accepted);
        Assert.True(world.Apply(wait).Accepted);
        for (int dialogue = 0; dialogue < 24 && world.Events.PendingInteractiveBattle is null; dialogue++)
        {
            Assert.NotNull(world.Events.CurrentDialogue);
            PlayerActionResult confirmation = world.Apply(new(PlayerActionKind.Confirm) { DialogueTextPresented = true });
            Assert.True(confirmation.Accepted, confirmation.Detail);
            PlayerActionResult advance = world.Apply(wait);
            Assert.True(advance.Accepted, advance.Detail);
        }
        NativeBattleCompletion request = Assert.IsType<NativeBattleCompletion>(world.Events.PendingInteractiveBattle);
        Assert.Equal((175, 21, 189, 3885, 129), ((int)request.Encounter, request.ObjectId, request.ScriptId, request.Operation, (int)request.Flags));
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: saved.StrategicBattleAtbMode!.Value, NativeSeed: checked((byte)saved.Seed)));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        Assert.True(battle.EscapeDisabled);
        Assert.Equal(new[] { 784, 762, 1853 }, battle.Combatants.Where(actor => actor.IsPlayer && actor.IsActive).Select(actor => actor.CurrentHp));

        HashSet<int> uses = saved.StrategicCombatActions ?? [];
        TimeSpan elapsed = PresentationTiming.SimulationStep * saved.StrategicBattleSpeedMultiplier!.Value;
        long? firstGuardian = null;
        List<long> stockChoices = [];
        for (int step = 0; step < 11_000 && ReferenceEquals(world.Battle, battle); step++)
        {
            uses.UnionWith(battle.StrategicAutoPlayCompletedUses);
            BattleInput input = battle.PlanStrategicAutoPlayInput(uses);
            if (input.Kind != BattleInputKind.Tick)
            {
                if (input.Ability == BattleAbility.GuardianForce)
                {
                    firstGuardian ??= battle.Frame;
                }
                if (input is { Ability: BattleAbility.Draw, DrawCast: false, ActionId: < 64 })
                {
                    stockChoices.Add(battle.Frame);
                }
                world.ApplyBattleInput(input);
            }
            if (battle.Outcome == BattleOutcome.Active || input.Kind == BattleInputKind.Tick)
            {
                battle.AdvanceNativeGraphicsPresentation(elapsed);
                world.SynchronizeBattlePresentation();
            }
        }

        Assert.Equal(BattleOutcome.Victory, battle.Outcome);
        Assert.True(firstGuardian.HasValue);
        Assert.Contains(stockChoices, frame => frame < firstGuardian.Value);
        Assert.Contains(stockChoices, frame => frame > firstGuardian.Value);
        Assert.Contains(battle.Capture().OriginalStockDrawOperations!, operation => operation.Result is { Failed: false, Added: > 0 });
        Assert.True(session.State.ScannedModels!.Contains(143));
        Assert.True(session.State.ScannedModels.Contains(64));
        Assert.Null(world.Battle);
        NativeLastBattle result = Assert.IsType<NativeLastBattle>(session.State.LastNativeBattle);
        Assert.Equal<ushort>(175, result.Formation);
        Assert.Equal<byte>(4, result.Result);
        Assert.Equal(original.AppliedBattleResultIds.Append(result.OccurrenceId), session.State.AppliedBattleResultIds);
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Native victory at frame {battle.Frame}; first GF at {firstGuardian}; stock choices at {string.Join(',', stockChoices)}.");
    }
}
