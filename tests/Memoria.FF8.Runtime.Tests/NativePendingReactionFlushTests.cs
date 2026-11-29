using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativePendingReactionFlushTests
{
    [Theory]
    [InlineData(2, 0, true)]
    [InlineData(2, 1, false)]
    [InlineData(2, 4, true)]
    [InlineData(3, 1, true)]
    public void Completion_consumes_both_pending_bytes_even_when_KO_skips_stage2(int stage, int savedStatus, bool queuesCallback)
    {
        BattleSession session = Create();
        SetPending(session.Combatants[1], (byte)stage, 1, (ushort)savedStatus);
        ReactionOrder(session) = 2;
        Assert.True(Pending(session));
        FlushExpandedEnemyReactions(session);
        BattleSnapshot snapshot = session.Capture();
        Assert.Equal(new NativeBattlePendingReaction(0, 0), session.Combatants[1].NativePendingReaction);
        Assert.Null(snapshot.NativeReactionOrder);
        Assert.False(Pending(session));
        BattleAttackCommand[] commands = snapshot.QueuedActions.ToArray();
        Assert.Equal(queuesCallback ? 1 : 0, commands.Length);
        if (queuesCallback)
        {
            Assert.Equal(NativeBattleFixtureObservations.CreateCallback(session.Combatants[1].Id, 3, stage), commands[0].ExpandedAiCallback);
        }
        AssertStableAfterRestoreAndRepeatedFlush(snapshot);
    }

    [Fact]
    public void Completion_keeps_actual_callback_order_and_does_not_republish_consumed_death_or_live_reactions()
    {
        BattleSession session = Create();
        SetPending(session.Combatants[1], 3, 1, 1);
        SetPending(session.Combatants[2], 2, 0, 1);
        SetPending(session.Combatants[3], 2, 2, 0);
        ReactionOrder(session) = 3;
        FlushExpandedEnemyReactions(session);
        BattleSnapshot snapshot = session.Capture();
        Assert.Equal(new[] { NativeBattleFixtureObservations.CreateCallback(session.Combatants[1].Id, 3, 3), NativeBattleFixtureObservations.CreateCallback(session.Combatants[3].Id, 5, 2) }, snapshot.QueuedActions.Select(command => command.ExpandedAiCallback).ToArray());
        Assert.All(session.Combatants.Skip(1), actor => Assert.Equal(new NativeBattlePendingReaction(0, 0), actor.NativePendingReaction));
        Assert.Null(snapshot.NativeReactionOrder);
        Assert.False(Pending(session));
        AssertStableAfterRestoreAndRepeatedFlush(snapshot);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(3, false)]
    public void PetrifyDefeatHoldConsumesPendingReactionAndOnlyCapablePartyQueuesCallback(int partyCount, bool held)
    {
        BattleSession session = Create(partyCount);
        session.ConfigureDiagnosticTerminalHold(new("Declared Petrify repetition", session.Combatants.Where(actor => actor.IsPlayer).Select(actor => actor.Id).ToImmutableArray(), 100));
        BattleCombatant recipient = session.Combatants[0];
        SetPending(recipient, 0, 0, 4);
        ReactionOrder(session) = 0;
        QueueNativeReaction(session, recipient, 2);
        Assert.Equal(new NativeBattlePendingReaction(2, 0), recipient.NativePendingReaction);
        Assert.True(Pending(session));
        CompleteBattleIfNeeded(session);

        Assert.Equal(BattleOutcome.Active, session.Outcome);
        Assert.Equal(held ? BattleDiagnosticTerminalHoldPhase.Held : BattleDiagnosticTerminalHoldPhase.Armed, session.DiagnosticTerminalHold!.Phase);
        FlushExpandedEnemyReactions(session);

        Assert.False(Pending(session));
        Assert.Equal(new NativeBattlePendingReaction(0, 0), recipient.NativePendingReaction);
        BattleSnapshot snapshot = session.Capture();
        Assert.Null(snapshot.NativeReactionOrder);
        Assert.Equal((ushort)4, session.ObserveDiagnosticCombatants()[0].Statuses0);
        BattleAttackCommand[] callbacks = snapshot.QueuedActions.ToArray();
        if (held)
        {
            Assert.Empty(callbacks);
            Assert.Single(session.DiagnosticTerminalHoldReceipts);
        }
        else
        {
            Assert.Single(callbacks);
            Assert.Equal(new BattleExpandedAiCallbackRequest(new BattlePartyActorReference(recipient.Id), 2), callbacks[0].ExpandedAiCallback);
            Assert.Empty(session.DiagnosticTerminalHoldReceipts);
            Assert.All(session.Combatants.Where(actor => actor.IsPlayer).Skip(1), actor => Assert.Equal((ushort)0, session.ObserveDiagnosticCombatants().Single(state => state.Id == actor.Id).Statuses0));
        }
    }

    private static BattleSession Create(int partyCount = 1)
    {
        NativeBattleAiDefinition ai = new([[0], [0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, []);
        BattleSession session = new(new()
        {
            Combatants =
            [
                .. Enumerable.Range(0, partyCount).Select(index => new BattleCombatantDefinition { Id = index == 0 ? "party" : $"party{index}", Name = "Party", IsPlayer = true, CurrentHp = 100, MaximumHp = 100 }),
                new() { Id = "enemy0", Name = "Enemy0", CurrentHp = 100, MaximumHp = 100, NativeAi = ai },
                new() { Id = "enemy1", Name = "Enemy1", CurrentHp = 100, MaximumHp = 100, NativeAi = ai },
                new() { Id = "enemy2", Name = "Enemy2", CurrentHp = 100, MaximumHp = 100, NativeAi = ai }
            ]
        }, BattleAtbMode.Normal);
        DetachedExpandedAiFixture.InterpretLeadingInitializers(session);
        return session;
    }

    private static void SetPending(BattleCombatant actor, byte stage, byte order, ushort savedStatus)
    {
        actor.CurrentHp = (savedStatus & 1) != 0 ? 0 : 100;
        actor.NativeStatus0 = savedStatus;
        actor.NativePendingReaction = new(stage, order);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "nativeReactionOrder")]
    private static extern ref byte? ReactionOrder(BattleSession session);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_HasNativePendingReactions")]
    private static extern bool Pending(BattleSession session);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void FlushExpandedEnemyReactions(BattleSession session);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void QueueNativeReaction(BattleSession session, BattleCombatant actor, int stage);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void CompleteBattleIfNeeded(BattleSession session);

    private static void AssertStableAfterRestoreAndRepeatedFlush(BattleSnapshot snapshot)
    {
        BattleSession restored = BattleSession.Restore(NativeBattleStorageSnapshots.CapturePrivate(snapshot));
        BattleExpandedAiCallbackRequest?[] callbacks = snapshot.QueuedActions.Select(command => command.ExpandedAiCallback).ToArray();
        Assert.Equal(callbacks, restored.QueuedActions.Select(command => command.ExpandedAiCallback));
        string before = JsonSerializer.Serialize(restored.Capture());
        FlushExpandedEnemyReactions(restored);
        FlushExpandedEnemyReactions(restored);
        Assert.False(Pending(restored));
        Assert.Equal(callbacks, restored.QueuedActions.Select(command => command.ExpandedAiCallback));
        Assert.Equal(before, JsonSerializer.Serialize(restored.Capture()));
    }
}
