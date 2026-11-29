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
        VerifyEffectCompletion("App.Tests.NativeBattleEffect207PreludeTests.1", 207);
    }

    [Fact]
    public void SelectedNativeEncounterRetiresBio22()
    {
        VerifyEffectCompletion("App.Tests.NativeBattleEffect207PreludeTests.2", 22, nativeEnemyAbility: 12);
    }

    private static void VerifyEffectCompletion(string fixture, ushort effect, int? nativeEnemyAbility = null)
    {
        string manifest = TestResources.FixturePath(fixture);
        AutoPlayRunState run = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, run.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, run.SnapshotIndexSha256);
        GameSession session = new(AutoPlayCheckpointStore.Load(snapshot));
        BattleEncounterOccurrence pending = Assert.IsType<BattleEncounterOccurrence>(session.State.PendingBattleEncounter);
        Assert.Equal(136, pending.Formation);
        Assert.Null(session.State.Battle);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile($"effect-{effect}-pending");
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
        BattleCombatant? enemy = null;
        BattleDiagnosticEnemyAbility? selection = null;
        if (nativeEnemyAbility is int abilitySlot)
        {
            enemy = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.IsActive);
            NativeBattleAiDefinition ai = Assert.IsType<NativeBattleAiDefinition>(enemy.NativeAi);
            NativeBattleAiAbility row = ai.Abilities[16 * ai.LevelBand + abilitySlot];
            Assert.Equal((88, 0, (byte)2, (ushort)12, (byte)11), (enemy.ModelId, enemy.SceneSlot, row.Command, row.Id, row.Sequence));
            selection = new(enemy.ModelId, enemy.SceneSlot!.Value, ai.LevelBand, abilitySlot, row.Command, row.Id, row.Sequence, TargetSelector: 204);
            // Wait for the original caster to become ready, then exercise the installed row through native command admission.
            battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: enemy.Id);
        }

        long? launch = null;
        long? retirement = null;
        HashSet<ushort> observedEffects = [];
        HashSet<int> usedActions = run.StrategicCombatActions!;
        for (int tick = 0; tick < 1_200; tick++)
        {
            if (selection is not null)
            {
                if (battle.LastDiagnosticEnemySubmission is null && battle.CanSubmitDiagnosticEnemyAbility(enemy!.Id, selection))
                {
                    battle.SubmitDiagnosticEnemyAbility(enemy.Id, selection, effect);
                }
            }
            else
            {
                usedActions.UnionWith(battle.StrategicAutoPlayCompletedUses);
                BattleInput input = battle.PlanStrategicAutoPlayInput(usedActions);
                Assert.NotEqual(BattleInputKind.Return, input.Kind);
                if (input.Kind != BattleInputKind.Tick)
                {
                    world.ApplyBattleInput(input);
                }
            }
            battle.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep * run.StrategicBattleSpeedMultiplier!.Value);
            world.SynchronizeBattlePresentation();
            if (battle.Presentation?.Graphics?.OriginalEffect is { } original)
            {
                observedEffects.Add(original.Binding.Effect);
                if (original.Binding.Effect == effect && original.ReturnedDescriptor != 0)
                {
                    launch ??= battle.Presentation.Graphics.Callback;
                    continue;
                }
            }
            if (launch is not null)
            {
                retirement = battle.Presentation!.Graphics!.Callback;
                break;
            }
        }
        Assert.True(launch is not null && retirement is not null, $"Expected native effect {effect} to start and retire. Observed effects: {string.Join(", ", observedEffects.Order())}.");
        Assert.Equal(pending, session.State.PendingBattleEncounter);
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Native effect {effect} started at callback {launch} and retired by callback {retirement}.");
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
