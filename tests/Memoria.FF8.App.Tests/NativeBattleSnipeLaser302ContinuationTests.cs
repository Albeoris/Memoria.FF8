using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleSnipeLaser302ContinuationTests
{
    [Fact]
    public void SelectedPrisonEnemyTurnAcquiresAndRetiresSnipeLaser()
    {
        string manifest = TestResources.FixturePath("App.Tests.NativeBattleSnipeLaser302ContinuationTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameSession session = new(AutoPlayCheckpointStore.Load(snapshot));
        GameState original = session.State;
        Assert.Equal(796, original.FieldId);
        Assert.Null(original.Battle);

        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("selected-snipe-laser-continuation");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods), connectEncounterMods: true);
        using GameAssets selected = new(directory, resources: resources.Resources);
        Assert.Equal(original.CharacterVitals!.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
        using GameWorld world = new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();
        string fieldProgramHash = world.Events.Capture().GetProperty("ProgramHash").GetString()!;
        RandomEncounterSessionState encounters = session.State.RandomEncounters!;
        RandomEncounterRequest opening = new(SceneKind.Field, original.FieldId, world.Events.Frame, 156, fieldProgramHash);
        session.SetRandomEncounters(encounters with { Pending = opening });
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: saved.StrategicBattleAtbMode!.Value, NativeSeed: checked((byte)saved.Seed)));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        Assert.Equal(156, battle.EncounterId);

        long? launch = null;
        long? retirement = null;
        for (int step = 0; step < 2_500 && ReferenceEquals(world.Battle, battle); step++)
        {
            BattleInput input = battle.PlanStrategicAutoPlayInput(saved.StrategicCombatActions);
            if (input.Kind == BattleInputKind.Return)
            {
                break;
            }
            if (input.Kind != BattleInputKind.Tick)
            {
                world.ApplyBattleInput(input);
            }
            battle.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep * saved.StrategicBattleSpeedMultiplier!.Value);
            world.SynchronizeBattlePresentation();
            if (battle.Presentation?.Graphics is { OriginalEffect: { Binding.Effect: 302 } effect } graphics)
            {
                if (effect.ReturnedDescriptor is > 0)
                {
                    Assert.Equal(NativeBattleSnipeLaser302Profile.RootDescriptor, effect.ReturnedDescriptor);
                    Assert.NotNull(effect.Binding.SnipeLaser302Resources);
                    if (launch is null)
                    {
                        launch = graphics.Callback;
                        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Snipe Laser 302 action {battle.ActiveAction}, source {effect.Parameters?.Source}, callback {launch}.");
                    }
                }
            }
            else if (launch is not null)
            {
                retirement = battle.Presentation?.Graphics?.Callback;
                break;
            }
        }

        Assert.True(launch is not null && retirement > launch, "Snipe Laser did not acquire and retire its original native descriptor.");
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
    }
}
