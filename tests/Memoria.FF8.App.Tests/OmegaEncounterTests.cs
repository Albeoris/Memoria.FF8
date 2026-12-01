using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class OmegaEncounterTests
{
    [Theory]
    [InlineData(BattleDifficulty.Normal, 1u)]
    [InlineData(BattleDifficulty.Hard, 1u)]
    [InlineData(BattleDifficulty.Hardcore, 0u)]
    public void Installed_Omega_only_skips_its_next_turn_after_Potion_below_Hardcore(BattleDifficulty difficulty, uint skipNextTurn)
    {
        const int potionId = 1;
        const int skipTurnVariable = 3;
        string directory = TestResources.GameDirectory;
        using BattleAssets assets = new(directory);
        BattleActionDefinition potion = Assert.Single(assets.ActionDefinitions, action => action.Ability == BattleAbility.Item && action.Id == potionId);
        using GameWorld world = ExpandedBattleEffectMatrixTests.StartBattle(directory, ExpandedBattleEffectMatrixTests.PrepareField(directory), 462, potion);
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        BattleCombatant caster = Assert.Single(battle.Combatants, actor => actor.Id == "party-10");
        BattleCombatant omega = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.SceneSlot == 0);
        Assert.Equal(114, omega.ModelId);
        battle.SetDifficulty(difficulty);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: caster.Id);
        ExpandedBattleInstalledEntry.WaitForEntry(world, battle);

        omega.CurrentHp -= 500;
        int hpBeforePotion = omega.CurrentHp;
        caster.Atb = BattleSession.AtbMaximum;
        battle.QueueAction(caster.Id, omega.Id, BattleAbility.Item, potionId);
        for (int callback = 0; callback < 1200 && (battle.ActiveAction is not null || battle.QueuedActions.Count > 0); callback++)
        {
            battle.Tick();
        }
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);
        Assert.Equal(hpBeforePotion + 200, omega.CurrentHp);
        NativeBattleParticipantSnapshot reaction = ReadOmega(battle);
        Assert.True(reaction.LastAction is { Command: 4, ActionId: potionId });
        Assert.Equal(skipNextTurn, reaction.Variables[skipTurnVariable]);
        Assert.Null(reaction.PreviousTarget);

        QueueOriginalTurn(battle, assets, omega);
        BattleSession restored = battle.ForkForContinuation();
        for (int callback = 0; callback < 300 && battle.QueuedActions.Any(command => command.ExpandedAiCallback?.Stage == 1); callback++)
        {
            battle.Tick();
            restored.Tick();
        }
        NativeBattleParticipantSnapshot nextTurn = ReadOmega(battle);
        Assert.Equal(reaction.TurnCount + 1, nextTurn.TurnCount);
        Assert.Equal(0u, nextTurn.Variables[skipTurnVariable]);
        Assert.Equal(skipNextTurn == 0, nextTurn.PreviousTarget is not null);
        Assert.Equal(JsonSerializer.Serialize(nextTurn), JsonSerializer.Serialize(ReadOmega(restored)));

        NativeBattleParticipantSnapshot ReadOmega(BattleSession session)
        {
            return Assert.IsType<NativeBattleParticipantSnapshot>(session.Capture().Combatants.Single(actor => actor.Id == omega.Id).NativeParticipant);
        }
    }

    [Fact]
    public void Installed_level_100_Omega_keeps_native_HP_and_AI_in_an_expanded_encounter()
    {
        string directory = TestResources.GameDirectory;
        GameState field = ExpandedBattleEffectMatrixTests.PrepareField(directory);
        using GameWorld world = ExpandedBattleEffectMatrixTests.StartBattle(directory, field, 462, prepareVitals: vitals => SetPartyLevel(vitals, 100), additionalEnemies: 2);
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        BattleCombatant[] enemies = battle.Combatants.Where(actor => !actor.IsPlayer && actor.IsActive).ToArray();
        Assert.Equal(11, enemies.Length);
        BattleCombatant omega = Assert.Single(enemies, actor => actor.SceneSlot == 0);
        Assert.Equal(114, omega.ModelId);
        Assert.Equal(100, omega.Level);
        Assert.Equal(1_161_000, omega.MaximumHp);
        Assert.Equal(omega.MaximumHp, omega.CurrentHp);
        Assert.NotNull(omega.NativeAi);
        Assert.All(battle.Combatants.Where(actor => actor.IsPlayer), actor => Assert.Equal(100, actor.Level));

        world.ApplyBattleInput(new(BattleInputKind.SetMode, Mode: BattleAtbMode.Normal));
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: omega.Id);
        ExpandedBattleInstalledEntry.WaitForEntry(world, battle);
        for (int tick = 0; tick < 1200 && (battle.ActiveAction is not null || battle.QueuedActions.Count > 0); tick++)
        {
            battle.Tick();
        }
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);
        int firstTurnEvent = battle.Events.Count;
        List<BattleDiagnosticEffectDispatch> dispatches = [];
        battle.DiagnosticEffectDispatched += dispatch => dispatches.Add(dispatch);
        BattleNativeAction levelDeath = Assert.Single(world.BattleResources.NativeActions, action => action.Command == 8 && action.AttackType == 26 && action.Hit == 5);
        BattleSession restored = battle.ForkForContinuation();
        BattleCombatant restoredOmega = Assert.Single(restored.Combatants, actor => actor.Id == omega.Id);
        for (int turn = 0; turn < 8 && battle.Outcome == BattleOutcome.Active && !UsedLevelDeath(); turn++)
        {
            QueueOriginalTurn(battle, world.BattleResources, omega);
            QueueOriginalTurn(restored, world.BattleResources, restoredOmega);
            for (int tick = 0; tick < 1200 && battle.Outcome == BattleOutcome.Active &&
                (battle.ActiveAction is not null || battle.QueuedActions.Count > 0 || !battle.Combatants.Any(actor => actor.IsPlayer && actor.IsAlive)); tick++)
            {
                battle.Tick();
                restored.Tick();
            }
        }
        Assert.True(UsedLevelDeath(),
            $"Dispatches: {string.Join(", ", dispatches.Select(dispatch => $"{dispatch.ActorId}/{dispatch.ActionId}"))}. Events: {string.Join(", ", battle.Events.Skip(firstTurnEvent).Where(entry => entry.ActorId == omega.Id).Select(entry => $"{entry.Kind}/{entry.Message}").Distinct().Take(12))}.");
        Assert.Contains(battle.Events, entry => entry.Kind == "ActionComplete" && entry.ActorId == omega.Id);
        Assert.True(battle.Outcome == BattleOutcome.Defeat, $"Outcome: {battle.Outcome}. Remaining party: {string.Join(", ", battle.Combatants.Where(actor => actor.IsPlayer && actor.IsAlive).Select(actor => $"{actor.Id} at level {actor.Level} with {actor.CurrentHp} HP"))}.");
        Assert.Equal(BattleOutcome.Defeat, restored.Outcome);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));

        bool UsedLevelDeath() => dispatches.Any(dispatch => dispatch.ActorId == omega.Id && dispatch.NativeCommand == levelDeath.Command && dispatch.ActionId == levelDeath.ActionId);
    }

    [Fact]
    public void Installed_Omega_death_action_finishes_before_its_allocation_is_released()
    {
        string directory = TestResources.GameDirectory;
        using GameWorld world = ExpandedBattleEffectMatrixTests.StartBattle(directory, ExpandedBattleEffectMatrixTests.PrepareField(directory), 462);
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        BattleCombatant attacker = battle.Combatants.First(actor => actor.IsPlayer);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: attacker.Id);
        ExpandedBattleInstalledEntry.WaitForEntry(world, battle);
        BattleSnapshot baseline = battle.Capture();
        BattleCombatant omega = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.IsActive && actor.SceneSlot == 0);
        // Prepare an isolated before-hit boundary, preserving the installed death bytecode and reward owner.
        omega.CurrentHp = 1;
        attacker.Atb = BattleSession.AtbMaximum;
        battle.QueueAttack(attacker.Id, omega.Id);
        for (int tick = 0; tick < 1200 && !battle.QueuedActions.Any(IsDeathCallback); tick++)
        {
            battle.Tick();
        }
        Assert.Single(battle.QueuedActions, IsDeathCallback);
        Assert.Equal(114, omega.ModelId);
        Assert.True(omega.IsActive, "Omega retains its allocation while the death callback waits.");
        Assert.Equal(0, omega.CurrentHp);
        BattleSession restored = battle.ForkForContinuation();
        int start = battle.Events.Count;
        for (int tick = 0; tick < 1200 && omega.IsActive; tick++)
        {
            battle.Tick();
            restored.Tick();
        }
        Assert.False(omega.IsActive);
        // The current host acknowledges release through a model receipt. Contact must be visible by that first callback.
        Assert.Contains(battle.Events.Skip(start), entry => entry.ActorId == omega.Id && entry.Kind == "EffectContact");
        Assert.Equal(new[] { 127 }, battle.NativeScriptState.UnlockedTutorials);
        Assert.Single(battle.EnemyDefeats, defeat => !baseline.EnemyDefeats.Contains(defeat));
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));

        bool IsDeathCallback(BattleAttackCommand action) => action.ActorId == omega.Id && action.ExpandedAiCallback?.Stage == 3;
    }

    [Fact]
    public void Installed_Omega_enters_completes_an_original_action_and_restores_at_the_boundary()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        // Explicit cold-process diagnostic party records; this does not represent a route to the encounter.
        NativeCharacterVitals vitals = SetPartyLevel(assets.ReadNewGameCharacterVitals(), 98).Rest();
        GameSession session = new(GameSession.CreateColdProcess().State with
        {
            Scene = SceneKind.Field,
            FieldId = 593,
            FieldName = "diagnostic-omega-entry-component",
            CharacterVitals = vitals,
            CharacterAppearance = assets.ReadNewGameCharacterAppearance(),
            InputConfiguration = assets.ReadNewGameInputConfiguration(),
            Economy = assets.ReadNewGameEconomy(),
            SavedBattleFlags = assets.ReadNewGameSavedBattleFlags(),
            BattleVariables = NativeBattleVariableState.CreateNewGame(),
            GlobalRandom = assets.ReadNewGameGlobalRandom(),
            NativeBattleMemory = assets.ReadColdProcessNativeBattleMemory()
        });
        using GameWorld world = new(session, directory);
        BattleDefinition definition = world.CreateEncounterBattle(462);
        BattleCombatantDefinition omega = Assert.Single(definition.Combatants, actor => !actor.IsPlayer && actor.InitialActive);
        Assert.Equal(114, omega.ModelId);
        Assert.NotNull(omega.NativeAi);
        NativeBattleMusicEntryResources musicResources = new NativeMusicCatalog(directory).ReadBattleEntryResources();
        NativeBattleMusicEntryPreparation music = NativeBattleMusicEntry.Prepare52CE30(462, definition.NativeFlags, new(1, null, null, null, 0, null), 5, -1, NativeGlobalSoundProcess.FromBufferlessColdProcess(), musicResources);
        definition = definition with { NativeMusicProcess = music.MusicProcess, NativeGlobalSoundProcess = music.SoundProcess };
        BattleSession battle = GameWorld.CreateLiveBattleSession(definition, new GameplayPreferences { AtbMode = BattleAtbMode.Normal }, assets, world.BattleResources);
        Assert.Equal(462, battle.EncounterId);
        Assert.Equal(BattleOutcome.Active, battle.Outcome);
        Assert.NotNull(battle.Presentation?.Graphics);
        Assert.False(battle.NativeEntryReady);
        BattleSession restored = battle.ForkForContinuation();
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
        Assert.False(restored.NativeEntryReady);
        BattleAudioPresentation audio = BattleAudioTestOutput.Create();
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        for (int callback = 0; callback < 1200 && (!battle.NativeEntryReady || battle.ActiveAction is not null || battle.QueuedActions.Count > 0); callback++)
        {
            battle.Tick();
            audio.Update(battle);
        }
        Assert.True(battle.NativeEntryReady);
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);

        BattleCombatant enemy = Assert.Single(battle.Combatants, actor => actor.Id == omega.Id);
        int firstTurnEvent = battle.Events.Count;
        QueueOriginalTurn(battle, world.BattleResources, enemy);
        for (int callback = 0; callback < 1200 && (battle.ActiveAction is not null || battle.QueuedActions.Count > 0); callback++)
        {
            battle.Tick();
            audio.Update(battle);
        }
        Assert.Contains(battle.Events.Skip(firstTurnEvent), entry => entry is { Kind: "EffectContact", Ability: BattleAbility.EnemyAbility } && entry.ActorId == omega.Id);
        Assert.Contains(battle.Events.Skip(firstTurnEvent), entry => entry.Kind == "ActionComplete" && entry.ActorId == omega.Id);
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);
        restored = battle.ForkForContinuation();
        BattleAudioPresentation restoredAudio = BattleAudioTestOutput.Create();
        battle.Tick();
        restored.Tick();
        audio.Update(battle);
        restoredAudio.Update(restored);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
        // Original host action/continuation coverage; this diagnostic party does not establish a field route or a completed fight.
    }

    private static void QueueOriginalTurn(BattleSession battle, BattleAssets assets, BattleCombatant omega)
    {
        NativeBattleAiDefinition ai = Assert.IsType<NativeBattleAiDefinition>(omega.NativeAi);
        NativeBattleAiAbility ordinaryAttack = ai.Abilities[16 * ai.LevelBand];
        BattleNativeAction action = Assert.Single(assets.NativeActions, action => action.Command == ordinaryAttack.Command && action.ActionId == ordinaryAttack.Id);
        BattleDiagnosticEnemyAbility turn = new(omega.ModelId, 0, ai.LevelBand, 0, ordinaryAttack.Command, ordinaryAttack.Id, ordinaryAttack.Sequence, null) { UseTurnScript = true };
        omega.Atb = BattleSession.AtbMaximum;
        battle.SubmitDiagnosticEnemyAbility(omega.Id, turn, action.MagicId);
    }

    private static NativeCharacterVitals SetPartyLevel(NativeCharacterVitals vitals, int level)
    {
        return vitals with { Records = vitals.Records.Select(actor => actor with { Experience = NativeStatDefinitions.ExperienceForLevel(level, vitals.Definitions.Characters[actor.CharacterId]) }).ToArray() };
    }
}
