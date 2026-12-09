using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeAutomaticGuardianTests
{
    [Fact]
    public void OdinReservesSummonBeforeGilgameshCanRoll()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleDefinition definition = ExpandedDefinition(game, assets, 0x0A, 128);
        BattleSession battle = new(definition, BattleAtbMode.TurnBased);
        NativeBattleRandomState afterOdin = definition.InitialRandom!.Draw(out _);
        Assert.Equal(afterOdin.Indexes, battle.Capture().Random!.Indexes);
        Assert.Equal(0, Assert.Single(battle.QueuedActions).ActionId);
        Assert.Equal(0, battle.Capture().NativeSupport!.GilgameshUsed);
        Assert.True(BattleSession.Restore(battle.Capture()).IsGuardianSummonOccupied);
    }

    [Theory]
    [InlineData(2, 1, 0, 187, 1)]
    [InlineData(8, 41, 7, 329, 2)]
    [InlineData(8, 129, 8, 330, 2)]
    [InlineData(8, 227, 9, 328, 2)]
    [InlineData(8, 1, 10, 327, 2)]
    public void ExpandedEntryDispatchesOriginalGuardianRecordToEveryLogicalEnemy(byte flags, byte phase, ushort actionId, ushort effect, int draws)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = CreateInstalledSupportBattle(game, assets, flags, phase, BattleAtbMode.TurnBased, effects: [effect]);
        FinishEntry(battle);
        BattleDefinition definition = battle.ReadDefinition();
        BattleAttackCommand queued = Assert.Single(battle.QueuedActions);
        Assert.Equal("party-0", queued.ActorId);
        Assert.Equal("enemy-0", queued.TargetId);
        Assert.Equal((byte)245, queued.NativeQueuedCommand);
        Assert.Equal(actionId, queued.NativeAction!.ActionId);
        Assert.Equal(effect, queued.NativeAction.MagicId);
        Assert.Equal(BattleTargetSide.Enemies, Assert.IsType<BattleTargetSelection.SideGroup>(queued.TargetRequest.Selection).Side);
        NativeBattleRandomState expected = definition.InitialRandom!;
        for (int draw = 0; draw < draws; draw++)
        {
            expected = expected.Draw(out _);
        }
        Assert.Equal(expected.Indexes, battle.Capture().Random!.Indexes);
        BattleSession restored = RestoreGuardianBattle(battle);
        for (int tick = 0; tick < 1200 && !(battle.ActiveAction is null && battle.QueuedActions.Count == 0); tick++)
        {
            battle.Tick();
            restored.Tick();
        }
        Assert.Equal(definition.Combatants.Where(actor => !actor.IsPlayer).Select(actor => actor.Id), battle.Events.Where(entry => entry.Kind == "EffectContact").Select(entry => entry.TargetId));
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void ExpandedPeriodicGilgameshUsesRestoredCooldownAndDoesNotRollAgainAfterUse()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = CreateInstalledSupportBattle(game, assets, 8, 0, BattleAtbMode.Normal);
        FinishEntry(battle);
        BattleDefinition definition = battle.ReadDefinition();
        BattleSnapshot initial = battle.CaptureForContinuation();
        Assert.Empty(battle.QueuedActions);
        Assert.Equal(0, initial.NativeSupport!.GilgameshUsed);
        NativeBattleRandomState expected = definition.InitialRandom!.Draw(out _);
        Assert.Equal(expected.Indexes, initial.Random!.Indexes);
        battle = NativeBattleTypedFixture.RestoreBattle(initial with { NativeSupport = initial.NativeSupport with { Cooldown = 0 } });
        BattleSession restored = RestoreGuardianBattle(battle);
        battle.Tick();
        restored.Tick();
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
        Assert.Equal(10, Assert.Single(battle.QueuedActions).ActionId);
        Assert.Equal(1, battle.Capture().NativeSupport!.GilgameshUsed);
        expected = expected.Draw(out _).Draw(out _);
        Assert.Equal(expected.Indexes, battle.Capture().Random!.Indexes);

        BattleSession alreadyUsed = NativeBattleTypedFixture.RestoreBattle(initial with { NativeSupport = initial.NativeSupport with { Cooldown = 0, GilgameshUsed = 1 } });
        alreadyUsed.Tick();
        Assert.Empty(alreadyUsed.QueuedActions);
        Assert.Equal(initial.Random.Indexes, alreadyUsed.Capture().Random!.Indexes);
    }

    [Fact]
    public void ExpandedOdinSkipsItsRollForAnyLiveEnemyWithEjectResistanceAtLeast200()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleDefinition definition = ExpandedDefinition(game, assets, 2, 1);
        byte[] resistances = definition.Combatants[^1].NativeStatusResistances!.ToArray();
        resistances[24] = 200;
        definition.Combatants[^1] = definition.Combatants[^1] with { NativeStatusResistances = resistances };
        BattleSession battle = new(definition, BattleAtbMode.TurnBased);
        Assert.Empty(battle.QueuedActions);
        Assert.Equal(definition.InitialRandom!.Indexes, battle.Capture().Random!.Indexes);
    }

    [Fact]
    public void OlderExpandedSaveWithoutSupportOwnershipKeepsItsCurrentRandomState()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = CreateInstalledSupportBattle(game, assets, 2, 1, BattleAtbMode.TurnBased, retainSupport: false);
        FinishEntry(battle);
        battle.Tick();
        BattleSession restored = RestoreGuardianBattle(battle);
        Assert.Null(restored.Capture().NativeSupport);
        Assert.DoesNotContain(restored.QueuedActions, command => command.NativePlayerReaction == BattleNativePlayerReaction.AutomaticGuardian);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
        Assert.Equal(battle.Capture().Random!.Indexes, restored.Capture().Random!.Indexes);
    }

    [Fact]
    public void ExpandedAutomaticGuardianWithNoAcquiredGuardianForceSkipsEntryAndPeriodicRolls()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = CreateInstalledSupportBattle(game, assets, 0x0A, 1, BattleAtbMode.Normal, acquiredGuardian: false);
        FinishEntry(battle);
        BattleDefinition definition = battle.ReadDefinition();
        BattleSnapshot initial = battle.CaptureForContinuation();
        Assert.True(initial.NativeSupport!.EntryInitialized);
        Assert.Empty(battle.QueuedActions);
        Assert.Equal(definition.InitialRandom!.Indexes, initial.Random!.Indexes);
        battle = NativeBattleTypedFixture.RestoreBattle(initial with { NativeSupport = initial.NativeSupport with { Cooldown = 0 } });
        battle.Tick();
        Assert.DoesNotContain(battle.QueuedActions, command => command.NativePlayerReaction is not null);
        Assert.Equal(0, battle.Capture().NativeSupport!.GilgameshUsed);
        Assert.Equal(initial.Random.Indexes, battle.Capture().Random!.Indexes);
    }

    [Theory]
    [InlineData(2, 100, 255, 0, 0)]
    [InlineData(2, 200, 0, -1, 0)]
    [InlineData(8, 100, 0, 10, 1)]
    public void EntryBarrierOwnsOdinResistanceAdmissionAndGilgameshQuartileSelection(byte savedFlags, byte ejectResistance, byte deathResistance, int expectedId, byte gilgameshUsed)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleEncounter formation = assets.LoadEncounter(94);
        BattleStage stage = assets.LoadStage(formation.StageId);
        byte[] resistances = Enumerable.Repeat((byte)100, 40).ToArray();
        resistances[0] = deathResistance;
        resistances[24] = ejectResistance;
        BattleCombatantDefinition[] actors =
        [
            new() { Id = "party-0", Name = "Squall", IsPlayer = true, ModelId = 0, WeaponId = 0, InitialAtb = BattleSession.AtbMaximum },
            new() { Id = "enemy", Name = "Ifrit", Information246 = assets.ReadEnemyNativeInformation246(61), ModelId = 61, SceneSlot = formation.Enemies.Single(enemy => enemy.ModelId == 61).Slot, MaximumHp = 10000, CurrentHp = 10000, Speed = 1, NativeStatusResistances = resistances }
        ];
        NativeBattleMusicEntryPreparation musicEntry = NativeBattleMusicFixture.Prepare(game, formation.Id);
        NativeBattleGraphicsDefinition graphicsResources = assets.ReadNativeGraphicsDefinition(actors, game.ReadNativeBattleGraphicsRules(), formation);
        BattleDefinition definition = Definition(game, assets, savedFlags, actors) with { EncounterId = 94, NativeMusicProcess = musicEntry.MusicProcess, NativeGlobalSoundProcess = musicEntry.SoundProcess, StageId = formation.StageId, NativeClockRules = assets.ReadNativeClockRules(), NativeBattleSpeed = 0, NativeFlags = 0x80, NativeEntry = new(0, 0), NativeGlobalRandom = new(0), NativeCrtRandom = new(1), NativeCommandSequences = game.ReadNativeBattleCommandSequences(), NativeStageSource = stage.NativeSource, NativeStageCameraBank = stage.NativeCameraBank, NativeStageCameraSelectors = [formation.PrimaryCamera, formation.AlternativeCamera], NativeStageCameraControl = stage.NativeCameraControl, NativeEntryWaveFile = assets.ReadNativeBattleFile(0xA5) };
        BattleSession battle = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.TurnBased, graphicsResources);
        Assert.False(battle.Capture().NativeSupport!.EntryInitialized);
        Assert.Empty(battle.QueuedActions);
        FinishEntry(battle);
        NativeBattleSupportState state = battle.Capture().NativeSupport!;
        Assert.True(state.EntryInitialized);
        Assert.Equal((ushort)assets.ReadNativeSupportRules().Cooldown, state.Cooldown);
        Assert.Equal(gilgameshUsed, state.GilgameshUsed);
        if (expectedId < 0)
        {
            Assert.Empty(battle.QueuedActions);
            Assert.Equal(definition.InitialRandom, battle.Capture().Random);
        }
        else
        {
            BattleAttackCommand queued = Assert.Single(battle.QueuedActions);
            Assert.Equal((byte)245, queued.NativeQueuedCommand);
            Assert.Equal((ushort)expectedId, queued.NativeAction?.ActionId);
            Assert.Equal((byte)expectedId, state.SelectedAction);
        }
        Assert.Equal(0, battle.Frame);
        string snapshot = JsonSerializer.Serialize(battle.CaptureForContinuation());
        Assert.Equal(snapshot, JsonSerializer.Serialize(RestoreGuardianBattle(battle).CaptureForContinuation()));
    }

    [Theory]
    [InlineData(10000, BattleOutcome.Active)]
    [InlineData(1, BattleOutcome.Victory)]
    public void FatalPartyDamageQueuesPhoenixAndSeparateRevivalAndKeepsTheKoActorAcrossRestore(int enemyHp, BattleOutcome expectedOutcome)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = CreateFatalBattle(game, assets, 4, 0, 1, includeKoAlly: true, enemyHp: enemyHp);
        for (int frame = 0; frame < 600 && !PhoenixQueued(battle); frame++)
        {
            battle.Tick();
        }
        Assert.All(battle.Combatants.Where(actor => actor.IsPlayer), actor => Assert.False(actor.IsAlive));
        Assert.Equal(BattleOutcome.Active, battle.Outcome);
        Assert.True(PhoenixQueued(battle));
        BattleSession restored = NativeBattleTypedFixture.RestoreBattle(battle.CaptureForContinuation());
        for (int frame = 0; frame < 1200 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0 ||
            !battle.Events.Any(item => item.Kind == "EffectHealing" && item.ActorId == "party-0") || battle.Outcome != expectedOutcome); frame++)
        {
            battle.Tick();
            restored.Tick();
        }
        Assert.Equal(expectedOutcome, battle.Outcome);
        Assert.Single(battle.Events, item => item.Kind == "Queued" && item.ActorId == "party-0" && item.Amount == 1);
        Assert.All(battle.Combatants.Where(actor => actor.IsPlayer), actor => Assert.Equal(actor.MaximumHp / 8, actor.CurrentHp));
        BattleEvent[] contacts = battle.Events.Where(item => item.ActorId == "party-0" && item.Kind is "EffectDamage" or "EffectHealing").ToArray();
        Assert.Equal(new[] { "enemy", "party-0", "party-1" }, contacts.Select(item => item.TargetId));
        if (expectedOutcome == BattleOutcome.Victory)
        {
            BattleEvent[] events = battle.Events.ToArray();
            Assert.True(Array.IndexOf(events, contacts[^1]) < Array.FindIndex(events, item => item.Kind == "Outcome"));
        }
        Assert.Equal(battle.Events, restored.Events);
        Assert.Equal((ushort)1, battle.Combatants[0].NativeDeathCount);
    }

    [Theory]
    [InlineData(0, 0, 1, false)]
    [InlineData(4, 317, 1, false)]
    [InlineData(4, 0, 2, true)]
    public void PhoenixNegativeGuardsAndFailedSingleRollPublishDefeatWithoutInventingAnotherAttempt(byte flags, int encounterId, byte randomIndex, bool consumesRoll)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = CreateFatalBattle(game, assets, flags, encounterId, randomIndex);
        NativeBattleRandomState expected = battle.Capture().Random!;
        if (consumesRoll)
        {
            expected = expected.Draw(out _);
        }
        for (int frame = 0; frame < 600 && battle.Outcome == BattleOutcome.Active; frame++)
        {
            battle.Tick();
        }
        Assert.Equal(BattleOutcome.Defeat, battle.Outcome);
        Assert.Empty(battle.QueuedActions);
        Assert.Equal(expected.Indexes, battle.Capture().Random!.Indexes);
        battle.Tick();
        Assert.Equal(expected.Indexes, battle.Capture().Random!.Indexes);
    }

    [Theory]
    [InlineData(64, BattleOutcome.Active)]
    [InlineData(65, BattleOutcome.Defeat)]
    public void PhoenixChanceIncludesTheOriginalBoundaryByte(byte roll, BattleOutcome expected)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        byte index = Enumerable.Range(0, 256).Select(value => (byte)value).Single(value =>
        {
            NativeBattleRandomState state = new(Enumerable.Repeat(value, 8).ToImmutableArray(), 0);
            state.Draw(out byte sample);
            return sample == roll;
        });
        BattleSession battle = CreateFatalBattle(game, assets, 4, 0, index);
        for (int frame = 0; frame < 600 && battle.Outcome == BattleOutcome.Active && !PhoenixQueued(battle); frame++)
        {
            battle.Tick();
        }
        Assert.Equal(expected, battle.Outcome);
        Assert.Equal(expected == BattleOutcome.Active, PhoenixQueued(battle));
    }

    private static bool PhoenixQueued(BattleSession battle)
    {
        return battle.Events.Any(item => item.Kind == "Queued" && item.ActorId == "party-0" && item.Amount == 1);
    }

    [Theory]
    [InlineData(true, BattleAssistMode.Off)]
    [InlineData(false, BattleAssistMode.ImmortalPhoenix)]
    public void GuaranteedPhoenixUsesNativeRevivalWithoutUnlockAndAddsOneGrowthAcrossQueuedContinuation(bool strategicPhoenix, BattleAssistMode assist)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = CreateFatalBattle(game, assets, 0, 0, 2, includeKoAlly: true, strategicPhoenix: strategicPhoenix, assist: assist);
        for (int frame = 0; frame < 600 && !PhoenixQueued(battle); frame++)
        {
            battle.Tick();
        }
        Assert.True(PhoenixQueued(battle));
        Assert.All(battle.Combatants.Where(actor => actor.IsPlayer), actor => Assert.False(actor.IsAlive));
        if (strategicPhoenix)
        {
            Assert.NotNull(battle.StrategicPhoenixProgress);
            Assert.Equal(1, battle.StrategicPhoenixProgress.FullKnockouts);
            Assert.Equal(1, battle.StrategicPhoenixProgress.Invocations);
            Assert.Equal("Queued", battle.StrategicPhoenixProgress.Last.Decision);
            Assert.False(battle.StrategicPhoenixProgress.Last.Recovered);
        }
        BattleSession restored = NativeBattleTypedFixture.RestoreBattle(battle.CaptureForContinuation());
        for (int frame = 0; frame < 1200 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0 ||
            !battle.Events.Any(item => item.Kind == "EffectHealing" && item.ActorId == "party-0")); frame++)
        {
            battle.Tick();
            restored.Tick();
        }
        Assert.Equal(BattleOutcome.Active, battle.Outcome);
        Assert.Single(battle.Events, item => item.Kind == "Queued" && item.ActorId == "party-0" && item.Amount == 1);
        Assert.Equal(new[] { "party-0", "party-1" }, battle.Events.Where(item => item.Kind == "EffectHealing").Select(item => item.TargetId));
        Assert.Equal(1, battle.Combatants[0].NativeGrowth!.HitPointBonus);
        Assert.All(battle.Combatants[0].NativeGrowth!.StatBonuses, value => Assert.Equal((byte)1, value));
        Assert.Equal(9999, battle.Combatants[1].NativeGrowth!.HitPointBonus);
        Assert.All(battle.Combatants[1].NativeGrowth!.StatBonuses, value => Assert.Equal(byte.MaxValue, value));
        Assert.All(battle.Combatants.Where(actor => actor.IsPlayer), actor => Assert.True(actor.IsAlive));
        if (strategicPhoenix)
        {
            Assert.Equal(1, battle.StrategicPhoenixProgress!.Rebirths);
            Assert.True(battle.StrategicPhoenixProgress.Last.Recovered);
        }
        Assert.Equal(battle.Events, restored.Events);
        Assert.True(battle.Combatants[0].NativeGrowth!.SameSources(restored.Combatants[0].NativeGrowth!));
        Assert.True(battle.Combatants[1].NativeGrowth!.SameSources(restored.Combatants[1].NativeGrowth!));
    }

    [Fact]
    public void StrategicPhoenixRevivesEveryFullKnockoutAfterRestoringOlderResourceUses()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = CreateFatalBattle(game, assets, 0, 0, 2, includeKoAlly: true, strategicPhoenix: true, lethalPower: 3);
        BattleAttackCommand firstHit = Assert.Single(battle.QueuedActions);
        BattleAttackCommand secondHit = firstHit with
        {
            TargetId = "party-1",
            TargetRequest = NativeBattleTargetRequestAdapter.Decode(2, BattleTargetEligibility.SavedStatus, BattleTargetReplacement.UseCurrentBattlePolicy, samplesOriginalSlots: true)
        };
        BattleStrategicActionUse legacyPhoenix = new("party-0", BattleAbility.GuardianForce, 16);
        BattleStrategicActionUse ordinaryGuardian = new("party-0", BattleAbility.GuardianForce, 0);
        _ = battle.PlanStrategicAutoPlayInput(null);
        for (int wipe = 1; wipe <= 4; wipe++)
        {
            if (wipe > 1)
            {
                BattleSnapshot previous = battle.CaptureForContinuation();
                battle = NativeBattleTypedFixture.RestoreBattle(previous with
                {
                    QueuedActions = [firstHit, secondHit],
                    StrategicActionUses = wipe == 2 ? [legacyPhoenix, ordinaryGuardian] : previous.StrategicActionUses
                });
            }
            for (int frame = 0; frame < 1200 && battle.Outcome == BattleOutcome.Active &&
                (battle.Combatants[0].NativeGrowth!.HitPointBonus < wipe || battle.IsGuardianSummonOccupied); frame++)
            {
                battle.Tick();
            }
            Assert.Equal(BattleOutcome.Active, battle.Outcome);
            Assert.All(battle.Combatants.Where(actor => actor.IsPlayer), actor => Assert.True(actor.IsAlive));
            Assert.Equal(wipe, battle.Events.Count(item => item.Kind == "Queued" && item.ActorId == "party-0" && item.Amount == 1));
            Assert.Equal(wipe * 2, battle.Events.Count(item => item.Kind == "EffectHealing" && item.ActorId == "party-0"));
            Assert.Equal(wipe, battle.Combatants[0].NativeGrowth!.HitPointBonus);
            Assert.All(battle.Combatants[0].NativeGrowth!.StatBonuses, value => Assert.Equal((byte)wipe, value));
            Assert.Equal(9999, battle.Combatants[1].NativeGrowth!.HitPointBonus);
            Assert.False(battle.IsGuardianSummonOccupied);
            Assert.Equal(wipe == 1, battle.CanUseStrategicResource("party-0", BattleAbility.GuardianForce, 0));
            Assert.True(battle.CanUseStrategicResource("party-1", BattleAbility.GuardianForce, 0));
            if (wipe == 1)
            {
                Assert.DoesNotContain(legacyPhoenix, battle.Capture().StrategicActionUses!);
            }
        }
    }

    [Fact]
    public void StrategicPhoenixRetainsItsNativeAllyRevivalWithoutAnOffensiveRecipient()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = CreateFatalBattle(game, assets, 0, 0, 2, includeKoAlly: true, strategicPhoenix: true);
        BattleCombatant enemy = Assert.Single(battle.Combatants, actor => !actor.IsPlayer);
        enemy.Untargetable = true;
        int enemyHp = enemy.CurrentHp;
        for (int frame = 0; frame < 600 && battle.StrategicPhoenixProgress?.Invocations != 1 && battle.Outcome == BattleOutcome.Active; frame++)
        {
            battle.Tick();
        }

        Assert.True(battle.StrategicPhoenixProgress?.Invocations == 1, $"{battle.Outcome}: {string.Join(", ", battle.Combatants.Select(actor => $"{actor.Id}/{actor.CurrentHp}/{actor.NativeStatus0}"))}.");
        if (battle.ActiveAction is { NativePlayerReaction: BattleNativePlayerReaction.PhoenixRevival } active)
        {
            Assert.Equal((byte)0, active.NativeQueuedCommand);
            Assert.Equal(8, active.ActionId);
        }
        else
        {
            BattleAttackCommand revival = Assert.Single(battle.QueuedActions, action => action.NativePlayerReaction == BattleNativePlayerReaction.PhoenixRevival);
            Assert.Equal((byte)0, revival.NativeQueuedCommand);
            Assert.Equal(8, revival.ActionId);
        }
        Assert.Equal("QueuedRevivalOnly", battle.StrategicPhoenixProgress!.Last.Decision);
        Assert.Equal(0, battle.StrategicPhoenixProgress.Last.LegalDamageTargets);
        Assert.All(battle.Combatants.Where(actor => actor.IsPlayer), actor => Assert.Equal(0, actor.CurrentHp));

        BattleSession restored = NativeBattleTypedFixture.RestoreBattle(battle.CaptureForContinuation());
        for (int frame = 0; frame < 1200 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0 || battle.StrategicPhoenixProgress.Rebirths == 0); frame++)
        {
            battle.Tick();
            restored.Tick();
        }

        Assert.Equal(BattleOutcome.Active, battle.Outcome);
        Assert.Equal(enemyHp, enemy.CurrentHp);
        Assert.Equal(1, battle.StrategicPhoenixProgress.Rebirths);
        Assert.All(battle.Combatants.Where(actor => actor.IsPlayer), actor => Assert.True(actor.IsAlive && actor.CurrentHp > 0));
        Assert.Equal(1, battle.Combatants.First(actor => actor.IsPlayer).NativeGrowth!.HitPointBonus);
        Assert.Equal(new[] { "party-0", "party-1" }, battle.Events.Where(item => item.Kind == "EffectHealing").Select(item => item.TargetId));
        Assert.Equal(battle.Events, restored.Events);
    }

    [Fact]
    public void StrategicPhoenixDoesNotAwardRevivalGrowthWhenTheNativeSealKeepsKo()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = CreateFatalBattle(game, assets, 0, 0, 2, includeKoAlly: true, strategicPhoenix: true, fieldRules: 0x40);
        for (int frame = 0; frame < 1200 && battle.Outcome == BattleOutcome.Active; frame++)
        {
            battle.Tick();
        }

        Assert.Equal(BattleOutcome.Defeat, battle.Outcome);
        Assert.Equal(1, battle.StrategicPhoenixProgress!.Invocations);
        Assert.Equal(0, battle.StrategicPhoenixProgress.Rebirths);
        Assert.True(battle.StrategicPhoenixProgress.Last.ResurrectionSealed);
        Assert.All(battle.Combatants.Where(actor => actor.IsPlayer), actor =>
        {
            Assert.True(actor.CurrentHp > 0);
            Assert.Equal(1, actor.NativeStatus0 & 1);
        });
        Assert.Equal(0, battle.Combatants.First(actor => actor.IsPlayer).NativeGrowth!.HitPointBonus);
    }

    [Fact]
    public void StrategicPhoenixDoesNotReviveAPetrifiedPartyWithPositiveHitPoints()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = CreateFatalBattle(game, assets, 0, 0, 2, strategicPhoenix: true, petrify: true);
        BattleCombatant member = Assert.Single(battle.Combatants, actor => actor.IsPlayer);
        int hitPoints = member.CurrentHp;
        for (int frame = 0; frame < 600 && battle.Outcome == BattleOutcome.Active; frame++)
        {
            battle.Tick();
        }
        Assert.Equal(BattleOutcome.Defeat, battle.Outcome);
        Assert.False(PhoenixQueued(battle));
        Assert.Null(battle.StrategicPhoenixProgress);
        Assert.Equal(hitPoints, member.CurrentHp);
        Assert.Equal(4, member.NativeStatus0 & 5);
        Assert.Equal(0, member.NativeGrowth!.HitPointBonus);
    }

    private static BattleSession CreateFatalBattle(GameAssets game, BattleAssets assets, byte flags, int encounterId, byte randomIndex, bool includeKoAlly = false, int enemyHp = 10000, bool strategicPhoenix = false, byte lethalPower = 1, bool petrify = false, byte fieldRules = 0, BattleAssistMode assist = BattleAssistMode.Off)
    {
        BattleNativeAction attack = assets.NativeActions.First(action => action.Command == 8) with { ActionId = 1000, AttackType = 27, Power = lethalPower, Hit = 0, HitCount = 1, AttackFlags = 0, Statuses0 = 0, Statuses1 = 0, Element = 0 };
        if (petrify)
        {
            attack = attack with { AttackType = 8, Power = 0, StatusAttack = 255, Statuses0 = 4 };
        }
        BattleEncounter formation = assets.LoadEncounter(94);
        BattleStage stage = assets.LoadStage(formation.StageId);
        BattleCombatantDefinition squall = new() { Id = "party-0", Name = "Squall", IsPlayer = true, ModelId = 0, WeaponId = 0, MaximumHp = 100, CurrentHp = 10, NativeDeathCount = 0, Speed = 1 };
        BattleCombatantDefinition quistis = new() { Id = "party-1", Name = "Quistis", IsPlayer = true, ModelId = 3, WeaponId = assets.WeaponDefinitions.First(weapon => weapon.CharacterId == 3).Id, MaximumHp = 240, CurrentHp = 0, NativeStatus0 = 1, NativeDeathCount = 0, Speed = 1 };
        bool guaranteedPhoenix = strategicPhoenix || assist == BattleAssistMode.ImmortalPhoenix;
        if (guaranteedPhoenix)
        {
            squall = squall with { NativeGrowth = new(0, [0, 0, 0, 0, 0, 0]) };
            quistis = quistis with { NativeGrowth = new(9999, [255, 255, 255, 255, 255, 255]) };
        }
        BattleCombatantDefinition ifrit = new() { Id = "enemy", Name = "Ifrit", ModelId = 61, Information246 = assets.ReadEnemyNativeInformation246(61), SceneSlot = formation.Enemies.Single(enemy => enemy.ModelId == 61).Slot, MaximumHp = 10000, CurrentHp = enemyHp, Speed = 1, NativeStatusResistances = new byte[40] };
        BattleCombatantDefinition[] actors = includeKoAlly ? [squall, quistis, ifrit] : [squall, ifrit];
        NativeBattleMusicEntryPreparation musicEntry = NativeBattleMusicFixture.Prepare(game, formation.Id);
        NativeBattleGraphicsDefinition graphics = assets.ReadNativeGraphicsDefinition(actors, game.ReadNativeBattleGraphicsRules(), formation);
        BattleDefinition definition = Definition(game, assets, flags, actors) with { EncounterId = encounterId, NativeSupportRules = null, NativeActions = [.. assets.NativeActions, attack], InitialRandom = new(Enumerable.Repeat(randomIndex, 8).ToImmutableArray(), 0), NativeMusicProcess = musicEntry.MusicProcess, NativeGlobalSoundProcess = musicEntry.SoundProcess, StageId = formation.StageId, NativeClockRules = assets.ReadNativeClockRules(), NativeBattleSpeed = 0, NativeFlags = 0x80, NativeEntry = new(0, 0), NativeGlobalRandom = new(0), NativeCrtRandom = new(1), NativeStageSource = stage.NativeSource, NativeStageCameraBank = stage.NativeCameraBank, NativeStageCameraSelectors = [formation.PrimaryCamera, formation.AlternativeCamera], NativeStageCameraControl = stage.NativeCameraControl, NativeEntryWaveFile = assets.ReadNativeBattleFile(0xA5) };
        ushort phoenixEffect = assets.NativeActions.Single(action => action is { Command: 245, ActionId: 1 }).MagicId;
        definition = definition with
        {
            StrategicPhoenixRecovery = strategicPhoenix,
            BattleAssist = assist,
            NativeFieldBattleRules = fieldRules,
            GuardianForces = guaranteedPhoenix ? [] : definition.GuardianForces,
            NativeGlobalMessages = assets.ReadNativeGlobalBattleMessages(),
            NativeMessageSpeed = game.ReadNewGameInputConfiguration().BattleMessageSpeed,
            NativeEffectCatalog = game.ReadNativeEffectCatalogForEffects(new[] { attack.MagicId, phoenixEffect }.Where(effect => effect != 0)),
            NativeCommonEffectTexture = game.ReadNativeCommonEffectTexture(),
            NativeModuleResources = game.ReadNativeBattleModuleResources(),
            NativeVibrationProcess = NativeVibrationProcessState.FromColdProcess(),
            NativeVictoryFile = assets.ReadNativeBattleFile(766)
        };
        BattleSession initial = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.TurnBased, graphics);
        for (int callback = 0; callback < 200 && !initial.NativeEntryReady; callback++)
        {
            initial.AdvanceNativeGraphicsPresentation(TimeSpan.FromTicks(333_334));
        }
        Assert.True(initial.NativeEntryReady);
        BattleAttackCommand hit = new("enemy", "party-0", NativeBattleTargetRequestAdapter.Decode(1, BattleTargetEligibility.SavedStatus, BattleTargetReplacement.UseCurrentBattlePolicy, samplesOriginalSlots: true), BattleAbility.EnemyAbility, attack.ActionId) { NativeQueuedCommand = 8, NativeAction = attack };
        return NativeBattleTypedFixture.RestoreBattle(initial.CaptureForContinuation() with { QueuedActions = [hit] });
    }

    private static BattleDefinition ExpandedDefinition(GameAssets game, BattleAssets assets, byte flags, byte phase)
    {
        BattleCombatantDefinition[] party = Enumerable.Range(0, 4).Select(index => new BattleCombatantDefinition { Id = $"party-{index}", Name = $"Party {index}", IsPlayer = true, ModelId = index, MaximumHp = 1000, CurrentHp = 1000, Speed = 1 }).ToArray();
        byte[] resistances = assets.ReadEnemyNativeStatusData(4).Resistances.ToArray();
        BattleCombatantDefinition[] enemies = Enumerable.Range(0, 6).Select(index => new BattleCombatantDefinition { Id = $"enemy-{index}", Name = $"Enemy {index}", ModelId = 4, MaximumHp = 10000, CurrentHp = 10000, Speed = 1, NativeStatusResistances = resistances }).ToArray();
        return Definition(game, assets, flags, [.. party, .. enemies]) with { NativeStatusRules = assets.ReadNativeStatusRules(0), InitialRandom = NativeBattleRandomState.ForecastPhase(phase) };
    }

    private static BattleSession RestoreGuardianBattle(BattleSession battle)
    {
        return NativeBattleTypedFixture.RestoreBattle(battle.CaptureForContinuation());
    }

    private static void FinishEntry(BattleSession battle)
    {
        for (int callback = 0; callback < 200 && !battle.NativeEntryReady; callback++)
        {
            battle.AdvanceNativeGraphicsPresentation(TimeSpan.FromTicks(333_334));
        }
        Assert.True(battle.NativeEntryReady);
    }

    private static BattleSession CreateInstalledSupportBattle(GameAssets game, BattleAssets assets, byte flags, byte phase, BattleAtbMode mode, bool retainSupport = true, bool acquiredGuardian = true, ushort[]? effects = null)
    {
        BattleEncounter formation = assets.LoadEncounter(548);
        BattleStage stage = assets.LoadStage(formation.StageId);
        BattleCombatantDefinition player = new() { Id = "party-0", Name = "Squall", IsPlayer = true, ModelId = 0, WeaponId = 0, InitialAtb = BattleSession.AtbMaximum };
        BattleCombatantDefinition[] enemies = formation.Enemies.Select(enemy => new BattleCombatantDefinition
        {
            Id = $"enemy-{enemy.Slot}", Name = assets.ReadEnemyName(enemy.ModelId), ModelId = enemy.ModelId, SceneSlot = enemy.Slot,
            Information246 = assets.ReadEnemyNativeInformation246(enemy.ModelId), MaximumHp = 10000, CurrentHp = 10000, Speed = 1, NativeStatusResistances = Enumerable.Repeat((byte)100, 40).ToArray()
        }).ToArray();
        BattleCombatantDefinition[] actors = [player, .. enemies];
        NativeBattleMusicEntryPreparation music = NativeBattleMusicFixture.Prepare(game, formation.Id);
        BattleDefinition initial = Definition(game, assets, flags, actors);
        BattleDefinition definition = initial with
        {
            EncounterId = formation.Id, StageId = formation.StageId, NativeEntry = new(0, 0), NativeFlags = 0x80,
            NativeClockRules = assets.ReadNativeClockRules(), NativeBattleSpeed = 0, NativeStatusRules = assets.ReadNativeStatusRules(0),
            NativeSupportRules = retainSupport ? initial.NativeSupportRules : null, GuardianForces = acquiredGuardian ? initial.GuardianForces : [new(0, 0, 100, false)],
            InitialRandom = NativeBattleRandomState.ForecastPhase(phase), NativeGlobalRandom = new(0), NativeCrtRandom = new(1),
            NativeMusicProcess = music.MusicProcess, NativeGlobalSoundProcess = music.SoundProcess, NativeEntryWaveFile = assets.ReadNativeBattleFile(0xA5),
            NativeStageSource = stage.NativeSource, NativeStageCameraBank = stage.NativeCameraBank, NativeStageCameraSelectors = [formation.PrimaryCamera, formation.AlternativeCamera], NativeStageCameraControl = stage.NativeCameraControl,
            NativeEffectCatalog = game.ReadNativeEffectCatalogForEffects(effects ?? []), NativeCommonEffectTexture = game.ReadNativeCommonEffectTexture(), NativeModuleResources = game.ReadNativeBattleModuleResources(),
            NativeGlobalMessages = assets.ReadNativeGlobalBattleMessages(), NativeMessageSpeed = game.ReadNewGameInputConfiguration().BattleMessageSpeed,
            NativeVibrationProcess = NativeVibrationProcessState.FromColdProcess(), NativeVictoryFile = assets.ReadNativeBattleFile(766)
        };
        return NativeBattleTypedFixture.CreateBattle(definition, mode, assets.ReadNativeGraphicsDefinition(actors, game.ReadNativeBattleGraphicsRules(), formation));
    }

    private static BattleDefinition Definition(GameAssets game, BattleAssets assets, byte flags, BattleCombatantDefinition[] actors)
    {
        return new() { NativeRetainedMemory = game.ReadColdProcessNativeBattleMemory(), NativeSavedOptions = game.ReadNewGameInputConfiguration().Options, NativeInputButtonMap = game.ReadNewGameInputConfiguration().ButtonMap, NativeGlobalSoundProcess = NativeGlobalSoundProcess.FromBufferlessColdProcess(), NativeCommandSequences = game.ReadNativeBattleCommandSequences(), StageId = 0, NativeFieldBattleRules = 0, NativeActions = assets.NativeActions.ToArray(), ActionDefinitions = assets.ActionDefinitions.ToArray(), NativeSupportRules = assets.ReadNativeSupportRules(), NativeSavedBattleFlags = flags, NativeSavedBattleFlagsKnownMask = 255, InitialRandom = new(Enumerable.Repeat((byte)1, 8).ToImmutableArray(), 0), GuardianForces = [new(0, 100, 100) { KillCount = 0, DeathCount = 0 }], Combatants = actors };
    }
}
