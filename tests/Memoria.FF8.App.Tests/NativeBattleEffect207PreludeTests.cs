using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleEffect207PreludeTests
{
    [Fact]
    public void SelectedNativeEncounterRetiresTheOriginalEffect207()
    {
        string manifest = TestResources.FixturePath("App.Tests.NativeBattleEffect207PreludeTests.1");
        AutoPlayRunState run = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, run.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, run.SnapshotIndexSha256);
        GameSession session = new(AutoPlayCheckpointStore.Load(snapshot));
        BattleEncounterOccurrence pending = Assert.IsType<BattleEncounterOccurrence>(session.State.PendingBattleEncounter);
        Assert.Equal(136, pending.Formation);
        Assert.Null(session.State.Battle);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("effect207-pending");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1\n");
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods), connectEncounterMods: true);
        using GameAssets selected = new(directory, resources: resources.Resources);
        Assert.Equal(session.State.CharacterVitals!.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
        using GameWorld world = new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();
        Assert.NotNull(world.Events.PendingInteractiveBattle);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: run.StrategicBattleAtbMode ?? session.State.GameplayPreferences.AtbMode, NativeSeed: checked((byte)run.Seed)));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        Assert.Equal(pending.Formation, battle.EncounterId);
        long? launch = null;
        long? token = null;
        HashSet<int> usedActions = run.StrategicCombatActions!;
        for (int tick = 0; tick < 1_200; tick++)
        {
            usedActions.UnionWith(battle.StrategicAutoPlayCompletedUses);
            BattleInput input = battle.PlanStrategicAutoPlayInput(usedActions);
            Assert.NotEqual(BattleInputKind.Return, input.Kind);
            if (input.Kind != BattleInputKind.Tick)
            {
                world.ApplyBattleInput(input);
            }
            battle.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep * run.StrategicBattleSpeedMultiplier!.Value);
            world.SynchronizeBattlePresentation();
            if (battle.Presentation is { ActiveActionToken: long active, Graphics.OriginalEffect: { Binding.Effect: 207, ReturnedDescriptor: > 0 } })
            {
                launch ??= battle.Presentation.Graphics!.Callback;
                token ??= active;
            }
            if (launch is not null && battle.Presentation?.ActiveActionToken != token)
            {
                break;
            }
        }
        Assert.NotNull(launch);
        Assert.NotEqual(token, battle.Presentation?.ActiveActionToken);
        Assert.Equal(pending, session.State.PendingBattleEncounter);
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Native effect 207 started at callback {launch} and retired by callback {battle.Presentation!.Graphics!.Callback}.");
    }

    [Fact]
    public void Original_ordinary_prelude_completes_its_contact_free_linked_sequences()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? recipe = Environment.GetEnvironmentVariable("MEMORIA_FF8_PRELUDE_RECIPE");
        Assert.SkipUnless(game is not null && recipe is not null && File.Exists(recipe), "Select installed resources and an external ordinary prelude recipe.");
        JsonSerializerOptions json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, PropertyNameCaseInsensitive = true, Converters = { new JsonStringEnumConverter() } };
        DiagnosticBattleRequest request = JsonSerializer.Deserialize<DiagnosticBattleRequest>(File.ReadAllText(recipe!), json)!;
        request.Validate();
        Assert.Equal(120, request.Encounter);
        Assert.Equal((ushort)207, request.Driver!.ExpectedEffect);
        Assert.Equal(87, request.Prelude!.DefeatedModel);
        GameSession session = GameWorld.CreateColdProcess(game!);
        session.StartNewGame();
        using GameWorld world = new(session, game!);
        BattleSession battle = world.StartDiagnosticBattle(request);
        world.PrepareDiagnosticEntryBeforePresentation(request);
        Assert.True(battle.NativeEntryReady);
        Assert.NotNull(world.VerifyDiagnosticTarget());
    }
}
