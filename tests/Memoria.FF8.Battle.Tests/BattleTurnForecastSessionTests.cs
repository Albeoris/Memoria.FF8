using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Battle.Tests;

/// <summary>Checks the turn order forecast against what an actual <see cref="BattleSession"/> does next.</summary>
[Trait("Category", "GameplayRegression")]
public sealed class BattleTurnForecastSessionTests
{
    [Theory]
    [InlineData(1u)]
    [InlineData(8u)]
    public void HeldSummonerChargeIsNotForecastAndDoesNotAdvance(uint holdStatus)
    {
        BattleSession session = Create(BattleAtbMode.Normal, enemyAtb: 0, enemyScript: false);
        session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0);
        for (int poll = 0; poll < 19; poll++)
        {
            NativeBattleLogicalTestFixture.DispatchGuardianForceCasts(session);
        }
        Assert.Equal((ushort)2, Assert.Single(session.GuardianForceCasts).RemainingTicks);
        BattleCombatant caster = session.Combatants.Single(actor => actor.Id == "player");

        caster.NativeStatus1 |= holdStatus;
        ImmutableArray<BattleTurnForecastEntry> held = session.ForecastTurnOrder(4);
        NativeBattleLogicalTestFixture.DispatchGuardianForceCasts(session);

        Assert.DoesNotContain(held, turn => turn.ActorId == "player");
        Assert.Equal((ushort)2, Assert.Single(session.GuardianForceCasts).RemainingTicks);

        caster.NativeStatus1 &= ~holdStatus;
        BattleTurnForecastEntry summon = Assert.Single(session.ForecastTurnOrder(4), turn => turn.Kind == BattleTurnForecastKind.GuardianForce);
        Assert.Equal(1, summon.PollsUntil);
        NativeBattleLogicalTestFixture.DispatchGuardianForceCasts(session);
        Assert.Equal((ushort)0, Assert.Single(session.GuardianForceCasts).RemainingTicks);
    }

    [Fact]
    public void EnemyFillingOnTheSummonPollActsBeforeTheSummon()
    {
        // The 40-tick charge completes after 20 polls; the enemy gauge (3700 of 4000, +15 a poll) fills on the same poll.
        BattleSession session = Create(BattleAtbMode.TurnBased, enemyAtb: 9250, enemyScript: true);
        session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0);
        ImmutableArray<BattleTurnForecastEntry> forecast = session.ForecastTurnOrder(2);
        Assert.Equal(2, forecast.Length);
        Assert.Equal(forecast[0].PollsUntil, forecast[1].PollsUntil);
        Assert.Equal(("enemy", BattleTurnForecastKind.Turn), (forecast[0].ActorId, forecast[0].Kind));
        Assert.Equal(("player", BattleTurnForecastKind.GuardianForce), (forecast[1].ActorId, forecast[1].Kind));

        // Tick to the frame that publishes the completed charge. The summon itself is not played: this fixture has no
        // Boost profile, so the check stops while the summon waits in the queue.
        int eventStart = session.Events.Count;
        for (int callback = 0; callback < 60 && !session.Events.Skip(eventStart).Any(item => item.Kind == "GuardianForceReady"); callback++)
        {
            session.Tick();
        }

        string[] events = session.Events.Skip(eventStart).Select(item => $"{item.Kind}:{item.ActorId}").ToArray();
        BattleCombatant enemy = session.Combatants.Single(actor => actor.Id == "enemy");
        string report = $"Events: {string.Join(" | ", events)}; enemy native ATB {enemy.NativeAtb?.Current}";
        int enemyReady = Array.IndexOf(events, "Ready:enemy");
        int summonReady = Array.IndexOf(events, "GuardianForceReady:player");
        Assert.True(enemyReady >= 0 && summonReady > enemyReady, report);
        // The enemy's AI callback was dispatched and its turn completed on that frame, before the summon started.
        Assert.True(Array.IndexOf(events, "ActionComplete:enemy", enemyReady) > enemyReady, report);
        Assert.Equal(0, enemy.NativeAtb!.Current);
        Assert.DoesNotContain("Windup:player", events);
        Assert.Contains(session.QueuedActions, command => command.Ability == BattleAbility.GuardianForce);
    }

    [Fact]
    public void CompelledPartyCommandPrecedesRegisteredEnemyCallback()
    {
        BattleSession session = Create(BattleAtbMode.TurnBased, enemyAtb: 0, enemyScript: true);
        session.Tick(); // Complete the encounter initialization callback before both ordinary turns become ready.
        BattleCombatant enemy = session.Combatants.Single(actor => actor.Id == "enemy");
        enemy.NativeAtb = enemy.NativeAtb! with { Current = enemy.NativeAtb.Maximum };
        PublishNativeFullGaugeRegistration(session, enemy);
        BattleCombatant caster = session.Combatants.Single(actor => actor.Id == "player");
        caster.NativeStatus0 |= 0x20;
        ImmutableArray<BattleTurnForecastEntry> forecast = session.ForecastTurnOrder(2);

        DispatchNativeCompelledActors(session);
        PublishNativeRegisteredCallbacks4847B0(session);

        Assert.Equal(["player", "enemy"], forecast.Select(turn => turn.ActorId));
        Assert.Equal(forecast.Select(turn => turn.ActorId), session.QueuedActions.Select(command => command.ActorId));
        Assert.True(TryTakeQueuedCommand(session, out BattleAttackCommand command));
        Assert.Equal("player", command.ActorId);
    }

    [Fact]
    public void EqualChargeSummonsPublishInSubmissionOrder()
    {
        BattleSession session = Create(BattleAtbMode.TurnBased, enemyAtb: 0, enemyScript: false, secondCaster: true);
        session.QueueAction("ally", "enemy", BattleAbility.GuardianForce, 1);
        session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0);
        BattleTurnForecastEntry[] forecast = session.ForecastTurnOrder(2).ToArray();

        for (int poll = 0; poll < 20; poll++)
        {
            NativeBattleLogicalTestFixture.DispatchGuardianForceCasts(session);
        }
        DispatchExpandedGuardianForceCharges(session);

        Assert.Equal(["ally", "player"], forecast.Select(turn => turn.ActorId));
        Assert.Equal(forecast.Select(turn => turn.ActorId), session.QueuedActions.Select(command => command.ActorId));
        Assert.All(forecast, turn => Assert.Equal(BattleTurnForecastKind.GuardianForce, turn.Kind));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SubmittedSummonRestartsItsFullGaugeAfterOrdinaryCompletion(bool started)
    {
        BattleSession session = Create(BattleAtbMode.TurnBased, enemyAtb: 0, enemyScript: false, secondCaster: true);
        session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0);
        BattleCombatant caster = session.Combatants.Single(actor => actor.Id == "player");
        BattleCombatant ally = session.Combatants.Single(actor => actor.Id == "ally");
        caster.NativeAtb = caster.NativeAtb! with { Current = caster.NativeAtb.Maximum };
        ally.NativeAtb = ally.NativeAtb! with { Current = ally.NativeAtb.Maximum / 2 };
        for (int poll = 0; poll < 20; poll++)
        {
            NativeBattleLogicalTestFixture.DispatchGuardianForceCasts(session);
        }
        DispatchExpandedGuardianForceCharges(session);
        BattleAttackCommand command = Assert.Single(session.QueuedActions);
        BattleActionPresentation action = new(command.ActorId, command.TargetId, BattleActionPhase.Recovery, command.TargetRequest, command.Ability, command.ActionId) { NativeQueuedCommand = command.NativeQueuedCommand };
        if (started)
        {
            Assert.True(TryTakeQueuedCommand(session, out _));
            SetActiveAction(session, action);
        }
        ImmutableArray<BattleTurnForecastEntry> forecast = session.ForecastTurnOrder(started ? 2 : 3);

        if (started)
        {
            // The currently executing action is omitted; both entries are future ordinary turns.
            Assert.Equal(["ally", "player"], forecast.Select(turn => turn.ActorId));
            Assert.All(forecast, turn => Assert.Equal(BattleTurnForecastKind.Turn, turn.Kind));
            Assert.Equal([20L, 40L], forecast.Select(turn => turn.PollsUntil));
        }
        else
        {
            Assert.Equal(["player", "ally", "player"], forecast.Select(turn => turn.ActorId));
            Assert.Equal([BattleTurnForecastKind.GuardianForce, BattleTurnForecastKind.Turn, BattleTurnForecastKind.Turn], forecast.Select(turn => turn.Kind));
            Assert.Equal([0L, 20L, 40L], forecast.Select(turn => turn.PollsUntil));
        }
        CompleteExpandedHostedEventGauge(session, action);
        Assert.Equal(0, caster.NativeAtb.Current);
        for (int poll = 0; poll < 20; poll++)
        {
            AdvanceNativeAtbParticipant(session, caster, null);
            AdvanceNativeAtbParticipant(session, ally, null);
        }
        Assert.Equal(ally.NativeAtb.Maximum, ally.NativeAtb.Current);
        Assert.Equal(caster.NativeAtb.Maximum / 2, caster.NativeAtb.Current);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_ActiveAction")]
    private static extern void SetActiveAction(BattleSession session, BattleActionPresentation action);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void AdvanceNativeAtbParticipant(BattleSession session, BattleCombatant actor, HashSet<string>? becameReady);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void DispatchNativeCompelledActors(BattleSession session);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void PublishNativeRegisteredCallbacks4847B0(BattleSession session);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern bool TryTakeQueuedCommand(BattleSession session, out BattleAttackCommand command);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void PublishNativeFullGaugeRegistration(BattleSession session, BattleCombatant actor);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void DispatchExpandedGuardianForceCharges(BattleSession session);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void CompleteExpandedHostedEventGauge(BattleSession session, BattleActionPresentation action);

    private static BattleSession Create(BattleAtbMode mode, int enemyAtb, bool enemyScript, bool secondCaster = false)
    {
        BattleNativeAction native = new(254, 64, 2, 0) { TargetFlags = 0x48, ElementPercent = null, Hit = 255, Critical = null, PowerModifier = null, LevelModifier = null, MagicId = 0, AttackType = 11, Power = 10, HitCount = 1, AttackFlags = 0, DamagePresentation = 0, Element = 0, StatusAttack = 255, Statuses0 = 0, Statuses1 = 0, RawRecord = ImmutableArray<byte>.Empty, SupplementalRecord = ImmutableArray<byte>.Empty };
        BattleCombatantDefinition enemy = new() { Id = "enemy", Name = "Opponent", ModelId = 1, MaximumHp = 10000, CurrentHp = 10000, Attack = 100, PhysicalPower = 30, NativeAttack = BattleTurnClockTestFixture.EnemyAttack with { Command = 1, ActionId = 0 }, Speed = 1, InitialAtb = enemyAtb };
        if (enemyScript)
        {
            enemy = enemy with { NativeAi = BattleTurnClockTestFixture.EnemyAttackAi, NativeCombatantFlags = 0x10 };
        }
        return BattleTurnClockTestFixture.Create(new BattleDefinition
        {
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values.SetItem(1, 0),
            NativeActions = enemyScript ? [native, BattleTurnClockTestFixture.EnemyAttack] : [native],
            NativeBattleSpeed = 0,
            NativeBattleUiRandom = new(123),
            GuardianForces = [new(0, 100, 100) { KillCount = 0, DeathCount = ushort.MaxValue }, new(1, 100, 100) { KillCount = 0, DeathCount = ushort.MaxValue }],
            ActionDefinitions = [new(BattleAbility.GuardianForce, 0, "GF", BattleActionEffect.Native, 10, false) { NativeAction = native, NativeGuardianBoostAvailable = false }, new(BattleAbility.GuardianForce, 1, "GF", BattleActionEffect.Native, 10, false) { NativeAction = native with { ActionId = 65, KernelIndex = 1 }, NativeGuardianBoostAvailable = false }],
            Combatants =
            [
                new() { Id = "player", Name = "Caster", Speed = 170, NativeAttack = BattleTurnClockTestFixture.EnemyAttack with { Command = 1, ActionId = 0 }, IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Attack, BattleAbility.GuardianForce], EquipmentIds = [0], GuardianForceCompatibility = Enumerable.Repeat((ushort)350, 16).ToArray() },
                .. secondCaster ? new BattleCombatantDefinition[] { new() { Id = "ally", Name = "Ally", Speed = 170, IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.GuardianForce], EquipmentIds = [1], GuardianForceCompatibility = Enumerable.Repeat((ushort)350, 16).ToArray() } } : [],
                enemy
            ]
        }, mode);
    }
}
