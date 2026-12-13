using System.Reflection;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleAiRegionalContinuationTests
{
    [Fact]
    public void TimedWithdrawalRequiresAnOptionalFieldEncounterAndAnActiveCountdown()
    {
        NativeExamTimerState timer = NativeExamTimerState.FromReachedSet(501).Display(20, 20) with { Event183Mask1 = false };
        Assert.True(AutoPlayController.PreferTimedFieldWithdrawal(true, timer));
        Assert.False(AutoPlayController.PreferTimedFieldWithdrawal(false, timer));
        Assert.False(AutoPlayController.PreferTimedFieldWithdrawal(true, timer.KillDisplay()));
        Assert.False(AutoPlayController.PreferTimedFieldWithdrawal(true, timer with { Event183Mask1 = true }));
        Assert.False(AutoPlayController.PreferTimedFieldWithdrawal(true, null));
    }

    [Fact]
    public void Strategic_withdrawal_matches_only_the_authenticated_first_Dollet_chase()
    {
        const string program = "8D301BFFACE5BA34C2C101DFC7FB3A813A6C9B59EE1B2558F4B92993EB00C917";
        NativeBattleCompletion chase = new(1, 308, program, 345, 0, 0, 0, 26, 0, 26, 0, false, NativeBattleBackend.Interactive, null, null, 0);
        Assert.True(AutoPlayController.IsAuthoredWithdrawal(chase));
        Assert.False(AutoPlayController.IsAuthoredWithdrawal(chase with { Encounter = 9 }));
        Assert.False(AutoPlayController.IsAuthoredWithdrawal(chase with { FieldId = 321 }));
        Assert.False(AutoPlayController.IsAuthoredWithdrawal(chase with { ProgramHash = new string('0', 64) }));
        Assert.False(AutoPlayController.IsAuthoredWithdrawal(chase with { Backend = NativeBattleBackend.AutomaticVictory }));
        Assert.False(AutoPlayController.IsAuthoredWithdrawal(chase with { ReturnFrame = 600 }));
        Assert.False(AutoPlayController.IsAuthoredWithdrawal(null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OriginalRegionalEncountersInitializeRunAnEnemyTurnAndContinueAfterFork(bool useCrt)
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed original regional encounter and battle resources are required.");
        using GameAssets assets = new(directory);
        using WorldAssets worldAssets = new(directory);
        ushort[] formations = new byte[] { 6, 4, 10, 24 }.SelectMany(ground => worldAssets.ReadRandomEncounterDefinition(24576, -29406, ground, 1)!.Formations).Distinct().Order().ToArray();
        Assert.Equal(Enumerable.Range(512, 10).Select(id => (ushort)id), formations);
        GameSession session = CreateSession(assets);
        if (useCrt)
        {
            GameplayTuning tuning = session.State.GameplayPreferences.Tuning with { UseCrtBattleRandom = true };
            session.ConfigureGameplayTuning(tuning, tuning);
        }
        AssertRegionalContinuation(directory, assets, formations, session);
    }

    [Fact]
    public void OriginalDolletEncountersInitializeRunAnEnemyTurnAndContinueAfterFork()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        ushort[] formations = new[] { 309, 310 }.SelectMany(field => Assert.IsType<NativeFieldEncounterDefinition>(assets.LoadField(field).RandomEncounters).Formations).Distinct().Order().ToArray();
        Assert.Equal(new ushort[] { 30, 31, 32, 33 }, formations);
        AssertRegionalContinuation(directory, assets, formations, LoadDolletParty());
    }

    [Fact]
    public void SelectedEncounterTableAdmitsEnemyDrawAndContinuesTheNativeTurnsAfterFork()
    {
        string manifest = TestResources.FixturePath("App.Tests.NativeBattleAiRegionalContinuationTests.Draw.1");
        var (path, json) = AutoPlayCampaignStore.ReadManifest(manifest);
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(path)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState source = AutoPlayCheckpointStore.Load(snapshot);
        RandomEncounterRequest request = Assert.IsType<RandomEncounterRequest>(source.RandomEncounters?.Pending);
        Assert.Equal(215, request.Formation);

        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("selected-enemy-draw-table");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost host = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new(mods, [mods], mods, mods));
        using GameAssets selected = new(directory, resources: host.Resources);
        Assert.Equal(source.CharacterVitals!.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
        NativeFieldEncounterDefinition table = Assert.IsType<NativeFieldEncounterDefinition>(selected.LoadField(source.FieldId).RandomEncounters);
        Assert.Equal(new ushort[] { 214, 215 }, table.Formations.Distinct().Order().ToArray());
        NativeBattleMusicEntryResources music = new NativeMusicCatalog(directory).ReadBattleEntryResources();
        foreach (ushort formation in table.Formations.Distinct())
        {
            GameSession session = new(source);
            using GameWorld world = new(session, directory, resources: host.Resources, modelOverrides: host, readSceneMods: () => host.SceneMods, readGameplayPolicy: () => host.GameplayPolicy, applyEncounterMods: host.ApplyEncounterMods);
            world.EnsureField();
            BattleNativeAction rapture = Assert.Single(world.BattleResources.NativeActions, action => action is { KernelSection: 1, Command: 2, ActionId: 54, MagicId: 288, StatusAttack: 200 });
            Assert.True(ExpandedBattleActionRules.SupportsDrawnEnemyMagic(rapture));
            BattleSession battle;
            if (formation == request.Formation)
            {
                world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.Normal, NativeSeed: checked((byte)saved.Seed)));
                battle = Assert.IsType<BattleSession>(world.Battle);
            }
            else
            {
                battle = StartBattle(world, selected, music, world.CreateEncounterBattle(formation), BattleAtbMode.Normal);
            }
            Assert.Equal(formation, battle.EncounterId);
            BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
            if (formation == 215)
            {
                BattleCombatant drawOwner = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.SceneSlot == 1 && actor.ModelId == 39);
                Assert.Equal(2, drawOwner.NativeAi!.LevelBand);
                Assert.Equal((byte)42, drawOwner.NativeAi.Scripts[1][119]);
            }
            for (int callback = 0; callback < 1200 && !process.EntryReady; callback++)
            {
                battle.Tick();
            }
            Assert.True(process.EntryReady);
            BattleCombatant enemy = battle.Combatants.First(actor => !actor.IsPlayer && actor.IsActive && actor.NativeAi is not null);
            enemy.Atb = BattleSession.AtbMaximum;
            for (int callback = 0; callback < 900 && !HasEnemyTurn(battle); callback++)
            {
                battle.Tick();
            }
            Assert.True(HasEnemyTurn(battle), $"Formation {formation} did not begin an original enemy turn.");
            BattleSession restored = battle.ForkForContinuation();
            battle.Tick();
            restored.Tick();
            Assert.Equal(battle.Presentation!.Graphics.Callback, restored.Presentation!.Graphics.Callback);
            Assert.Equal(battle.Capture().NativeGlobalRandomCalls, restored.Capture().NativeGlobalRandomCalls);
            Assert.Equal(battle.QueuedActions.Select(action => (action.ActorId, action.TargetId, action.ActionId)), restored.QueuedActions.Select(action => (action.ActorId, action.TargetId, action.ActionId)));
            Assert.Equal(source.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        }
    }

    [Fact]
    public void OriginalRepeatChaseAcceptsStrategicCombatCommandsAfterTheBridgeWithdrawal()
    {
        string directory = TestResources.GameDirectory;
        string manifest = TestResources.FixturePath("App.Tests.DolletRepeatChase.1");
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-dollet-chase-");
        try
        {
            string isolated = temporary.FullName;
            using GameResourceHost host = new(directory, watch: false, modLocations: new(isolated, [isolated], isolated, isolated));
            using GameAssets assets = new(directory, resources: host.Resources, modelOverrides: host);
            GameSession session = host.CreateColdSession();
            using GameWorld world = new(session, directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host);
            AutoPlayController controller = new(session, () => world, session.Restore, isolated, fullBattlePlaythroughOverride: true) { StrategicCombat = true };
            controller.ResumeFrom(manifest);
            Assert.Equal(328, session.State.FieldId);
            Assert.Equal((byte?)2, session.State.LastNativeBattle?.Result);
            Assert.True(session.State.NativeBattleMemory?.AllocationControl?.PauseGate);
            VerifyRepeatChase(controller, world);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    private static void VerifyRepeatChase(AutoPlayController controller, GameWorld world)
    {
        for (int step = 0; step < 350 && world.Battle is null && controller.Running; step++)
        {
            controller.Advance(1);
        }
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        Assert.Equal(151, world.Events.Frame);
        Assert.Equal(27, battle.EncounterId);
        Assert.Equal(BattleAtbMode.TurnBased, battle.Mode);
        Assert.Equal(new NativeBattleAllocationControl(0, false, false), battle.NativeScriptState.AllocationControl);
        Assert.Contains(battle.Combatants, actor => !actor.IsPlayer && actor.ModelId == 92);
        for (int step = 0; step < 450 && controller.Running; step++)
        {
            controller.Advance(1, active =>
            {
                active.Tick();
                world.SynchronizeBattlePresentation();
            });
            if (battle.QueuedActions.Any(command => command.Ability == BattleAbility.Draw) || battle.ActiveAction?.Ability == BattleAbility.Draw)
            {
                return;
            }
        }
        BattleSnapshot snapshot = battle.Capture();
        string queued = string.Join(';', battle.QueuedActions.Select(entry => $"{entry.ActorId}:{entry.Ability}/{entry.ActionId}/stage{entry.ExpandedAiCallback?.Stage}"));
        string tasks = string.Join(';', Enumerable.Range(0, snapshot.NativeScriptState.Tasks.Slots.Length).Where(snapshot.NativeScriptState.Tasks.Allocated).Select(index => $"{snapshot.NativeScriptState.Tasks.Slots[index].ReadDword(0):X}/{snapshot.NativeScriptState.Tasks.Slots[index].ReadWord(8)}"));
        Assert.Fail($"No player Draw at {world.Events.Frame}/{battle.Frame}: {controller.Error}. Clock {snapshot.NativeClock}, ready mask {battle.Presentation?.Graphics.UiServices?.ReadyMask}, hold {snapshot.NativeScriptState.AllocationControl}, tasks {tasks}. Active {battle.ActiveAction?.ActorId}:{battle.ActiveAction?.Ability}/{battle.ActiveAction?.ActionId}; queued {queued}; events {string.Join(';', battle.Events.TakeLast(5).Select(item => $"{item.Kind}:{item.ActorId}:{item.Message}"))}.");
    }

    [Fact]
    public void Tower_removes_Wedges_queued_turn_and_continues_with_Elvoret()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        using GameWorld world = new(LoadDolletParty(), directory);
        BattleSession battle = StartBattle(world, assets, new NativeMusicCatalog(directory).ReadBattleEntryResources(), world.CreateEncounterBattle(29), BattleAtbMode.TurnBased);
        BattleCombatant biggs = battle.Combatants.Single(actor => actor.ModelId == 74 && !actor.IsPlayer);
        BattleCombatant wedge = battle.Combatants.Single(actor => actor.ModelId == 73 && !actor.IsPlayer);
        BattleCombatant attacker = battle.Combatants.First(actor => actor.IsPlayer);

        AdvanceUntil(() => battle.NativeEntryReady && battle.ActiveAction is null && battle.QueuedActions.Count == 0, "native entry");
        StrikeBiggs();
        AdvanceUntil(() => !wedge.Suspended && battle.ActiveAction is null && battle.QueuedActions.Count == 0, "Wedge's arrival");
        Assert.True(biggs.IsAlive);
        byte turn = wedge.AiTurnCount;

        StrikeBiggs();
        AdvanceUntil(() => battle.ActiveAction?.ExpandedAiCallback is { Stage: 3 } request && request.Actor.ActorId == biggs.Id, "Biggs's death callback");
        // Arrange the already-registered turn while the death callback still owns the removal descriptors.
        MethodInfo queueCallback = typeof(BattleSession).GetMethod("QueueExpandedAiCallback", BindingFlags.Instance | BindingFlags.NonPublic)!;
        queueCallback.Invoke(battle, [wedge, 1, null]);
        Assert.Contains(battle.QueuedActions, command => command.ExpandedAiCallback is { Stage: 1 } request && request.Actor.ActorId == wedge.Id);
        attacker.Atb = BattleSession.AtbMaximum;
        battle.QueueAttack(attacker.Id, wedge.Id);
        Assert.Contains(battle.QueuedActions, command => command.ActorId == attacker.Id && command.TargetId == wedge.Id);
        AdvanceUntil(() => !wedge.IsActive && battle.ActiveAction is null && battle.QueuedActions.Count == 0, "retirement of the brothers' actions");
        Assert.False(biggs.IsActive);
        Assert.Equal(turn, wedge.AiTurnCount);
        Assert.Contains(battle.Events, item => item.Kind == "Cancelled" && item.ActorId == attacker.Id && item.TargetId == wedge.Id);
        BattleCombatant elvoret = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.ModelId == 91 && actor.IsActive);
        Assert.True(elvoret.IsAlive);
        Assert.False(elvoret.Suspended);

        BattleSession fork = battle.ForkForContinuation();
        battle.Tick();
        fork.Tick();
        Assert.Equal(battle.Outcome, fork.Outcome);
        Assert.Equal(battle.NativeHostCallbacks, fork.NativeHostCallbacks);
        Assert.Equal(battle.Capture().NativeCrtRandom, fork.Capture().NativeCrtRandom);
        Assert.Equal(battle.QueuedActions, fork.QueuedActions);

        void StrikeBiggs()
        {
            biggs.CurrentHp = 1;
            attacker.Atb = BattleSession.AtbMaximum;
            battle.QueueAttack(attacker.Id, biggs.Id);
        }

        void AdvanceUntil(Func<bool> reached, string boundary)
        {
            for (int frame = 0; frame < 1600 && !reached(); frame++)
            {
                battle.Tick();
            }
            Assert.True(reached(), $"The original tower battle did not reach {boundary}.");
        }
    }

    private static void AssertRegionalContinuation(string directory, GameAssets assets, ushort[] formations, GameSession session)
    {
        using GameWorld world = new(session, directory);
        NativeBattleMusicEntryResources musicResources = new NativeMusicCatalog(directory).ReadBattleEntryResources();
        foreach (ushort formation in formations)
        {
            BattleDefinition definition = world.CreateEncounterBattle(formation);
            if (definition.Tuning.UseCrtBattleRandom)
            {
                Assert.Equal(session.State.CrtRandom, definition.NativeCrtRandom);
                Assert.NotEqual(definition.NativeCrtRandom, definition.NativeCrtRandomAfterInitialization);
                Assert.Equal(NativeBattleRandomState.Initialize(0).Indexes.ToArray(), definition.InitialRandom!.Indexes.ToArray());
            }
            Assert.Equal(session.State.CharacterVitals!.CombatParty.Where(row => row != 255).Select(row => (int)row), definition.Combatants.Where(actor => actor.IsPlayer).Select(actor => actor.MagicRecordId!.Value));
            BattleSession battle = StartBattle(world, assets, musicResources, definition, BattleAtbMode.Normal);
            BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
            for (int callback = 0; callback < 1200 && !process.EntryReady; callback++)
            {
                battle.Tick();
            }
            Assert.True(process.EntryReady, $"Original formation{formation} did not complete native entry.");
            BattleCombatant enemy = battle.Combatants.First(actor => !actor.IsPlayer && actor.IsActive && actor.NativeAi is not null);
            enemy.Atb = BattleSession.AtbMaximum;
            for (int callback = 0; callback < 600 && !HasEnemyTurn(battle); callback++)
            {
                battle.Tick();
            }
            Assert.True(HasEnemyTurn(battle), $"Original formation{formation} did not publish a bounded enemy turn for {enemy.Id} ({enemy.Atb} ATB at callback {process.Graphics.Callback}).");
            BattleSession restored = battle.ForkForContinuation();
            Assert.NotSame(battle.Presentation, restored.Presentation);
            battle.Tick();
            restored.Tick();
            Assert.Equal(battle.Outcome, restored.Outcome);
            Assert.Equal(battle.Presentation!.Graphics.Callback, restored.Presentation!.Graphics.Callback);
            BattleSnapshot after = battle.Capture();
            BattleSnapshot continuedSnapshot = restored.Capture();
            Assert.Equal(after.NativeCrtRandom, continuedSnapshot.NativeCrtRandom);
            if (definition.Tuning.UseCrtBattleRandom)
            {
                Assert.Equal(definition.InitialRandom!.Indexes.ToArray(), after.Random!.Indexes.ToArray());
            }
            Assert.Equal(battle.Combatants.Select(actor => (actor.Id, actor.CurrentHp, actor.Atb, actor.PersistentStatus)), restored.Combatants.Select(actor => (actor.Id, actor.CurrentHp, actor.Atb, actor.PersistentStatus)));
            Assert.Equal(battle.QueuedActions.Select(action => (action.ActorId, action.TargetId, action.Ability, action.ActionId)), restored.QueuedActions.Select(action => (action.ActorId, action.TargetId, action.Ability, action.ActionId)));
            Assert.Equal(battle.ActiveAction is { } activeAction ? (activeAction.ActorId, activeAction.TargetId, activeAction.Ability, activeAction.ActionId, activeAction.Phase) : default, restored.ActiveAction is { } continued ? (continued.ActorId, continued.TargetId, continued.Ability, continued.ActionId, continued.Phase) : default);
        }
    }

    private static BattleSession StartBattle(GameWorld world, GameAssets assets, NativeBattleMusicEntryResources musicResources, BattleDefinition definition, BattleAtbMode mode)
    {
        NativeBattleMusicEntryPreparation entry = NativeBattleMusicEntry.Prepare52CE30(checked((ushort)definition.EncounterId!.Value), definition.NativeFlags, new(1, null, null, null, 0, null), 5, -1, NativeGlobalSoundProcess.FromBufferlessColdProcess(), musicResources);
        return GameWorld.CreateLiveBattleSession(definition with { NativeMusicProcess = entry.MusicProcess, NativeGlobalSoundProcess = entry.SoundProcess }, new GameplayPreferences { AtbMode = mode, Tuning = definition.Tuning }, assets, world.BattleResources);
    }

    private static GameSession LoadDolletParty()
    {
        // Use the saved exam party as component input, without replaying the surrounding field scripts.
        return new(GameSession.Load(TestResources.FixturePath("App.Tests.TowerEntry.1")));
    }

    private static bool HasEnemyTurn(BattleSession battle)
    {
        return battle.QueuedActions.Any(action => action.ExpandedAiCallback is { Stage: 1 }) ||
            battle.ActiveAction is { ExpandedAiCallback.Stage: 1 };
    }

    private static GameSession CreateSession(GameAssets assets)
    {
        return new(GameSession.CreateColdProcess().State with
        {
            Scene = SceneKind.Field,
            FieldId = 999,
            FieldName = "battle-ai-component",
            CharacterVitals = assets.ReadNewGameCharacterVitals().Rest(),
            CharacterAppearance = assets.ReadNewGameCharacterAppearance(),
            InputConfiguration = assets.ReadNewGameInputConfiguration(),
            Economy = assets.ReadNewGameEconomy(),
            BattleVariables = NativeBattleVariableState.CreateNewGame(),
            SavedBattleFlags = assets.ReadNewGameSavedBattleFlags(),
            LimitProgress = assets.ReadNewGameLimitProgress(),
            PocketStation = assets.ReadNewGamePocketStation(),
            ShotAvailability = assets.ReadNewGameShotAvailability(),
            KnownMagic = assets.ReadNewGameKnownMagic(),
            ScannedModels = assets.ReadNewGameScannedModels(),
            CardInventory = NativeCardInventory.CreateNewGame(),
            GlobalRandom = assets.ReadNewGameGlobalRandom(),
            NativeBattleMemory = assets.ReadColdProcessNativeBattleMemory()
        });
    }
}
