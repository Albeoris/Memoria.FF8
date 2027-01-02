using Memoria.FF8.Runtime;

namespace Memoria.FF8.Battle.Tests;

public sealed class BattleClockAllocationTests
{
    private const int Samples = 32;

    [Theory]
    [InlineData(BattleAtbMode.Normal)]
    [InlineData(BattleAtbMode.TurnBased)]
    public void OrdinaryUiPollPreservesPublishedGaugeWithoutAllocating(BattleAtbMode mode)
    {
        BattleSession session = Create(mode);
        NativeBattleUiServices ui = session.Presentation!.Graphics.UiServices!;
        session.AdvanceExpandedUiAtbService(ui);
        BattleCombatant player = session.Combatants[0];
        NativeBattleAtbState before = player.NativeAtb!;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < Samples; index++)
        {
            session.AdvanceExpandedUiAtbService(ui);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        int gain = mode == BattleAtbMode.Normal ? 4 : 0;
        Assert.Equal(gain, before.Current);
        Assert.Equal((Samples + 1) * gain, player.NativeAtb!.Current);
        Assert.Equal(player.NativeAtb.Display, player.Atb);
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void LogicalTurnStepsAdvanceGaugesAndTimersWithoutAllocating()
    {
        BattleSession session = Create(BattleAtbMode.TurnBased);
        BattleCombatant player = session.Combatants[0];
        player.NativeStatusTimers[1] = 1000;
        session.AdvanceTurnBasedTime();
        BattleSnapshot before = session.Capture();
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < Samples; index++)
        {
            session.AdvanceTurnBasedTime();
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        BattleSnapshot after = session.Capture();
        Assert.Equal(16, before.Combatants[0].NativeAtb!.Current);
        Assert.Equal(16 * (Samples + 1), after.Combatants[0].NativeAtb!.Current);
        Assert.Equal(1000 - 2 * (Samples + 1), player.NativeStatusTimers[1]);
        Assert.Equal(254, before.NativeSupport!.Cooldown);
        Assert.Equal(254 - Samples, after.NativeSupport!.Cooldown);
        Assert.True(before.NativeExamTimer!.AdvanceBattleClockCallbacks(Samples).HasSameSnapshot(after.NativeExamTimer!));
        Assert.Equal(Samples + 1, session.Frame);
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void RestoredClocksResumeIndependentlyOfTheirSourceAndSnapshot()
    {
        BattleSession source = Create(BattleAtbMode.TurnBased);
        source.AdvanceTurnBasedTime();
        BattleSnapshot snapshot = source.Capture();
        BattleSession restored = BattleSession.Restore(snapshot);
        restored.AdvanceTurnBasedTime();

        Assert.Equal(16, snapshot.Combatants[0].NativeAtb!.Current);
        Assert.Equal(16, source.Combatants[0].NativeAtb!.Current);
        Assert.Equal(32, restored.Combatants[0].NativeAtb!.Current);
        Assert.Equal(254, snapshot.NativeSupport!.Cooldown);
        Assert.Equal(254, source.Capture().NativeSupport!.Cooldown);
        Assert.Equal(253, restored.Capture().NativeSupport!.Cooldown);
        Assert.True(snapshot.NativeExamTimer!.HasSameSnapshot(source.NativeExamTimer!));
        Assert.True(snapshot.NativeExamTimer.AdvanceBattleClockCallbacks(1).HasSameSnapshot(restored.NativeExamTimer!));
    }

    [Theory]
    [InlineData(BattleAtbMode.Normal)]
    [InlineData(BattleAtbMode.TurnBased)]
    public void LogicalFrameDoesNotAllocateWhileChargingOrWaitingForInput(BattleAtbMode mode)
    {
        BattleSession session = Create(mode);
        BattleCombatant player = session.Combatants[0];
        if (mode == BattleAtbMode.TurnBased)
        {
            player.Atb = BattleSession.AtbMaximum;
        }
        player.NativeStatusTimers[1] = 1000;
        NativeBattleUiServices ui = session.Presentation!.Graphics.UiServices!;
        session.AdvanceExpandedUiAtbService(ui);
        BattleTurnClockTestFixture.DispatchTurnBasedFrameCore(session);
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < Samples; index++)
        {
            session.AdvanceExpandedUiAtbService(ui);
            BattleTurnClockTestFixture.DispatchTurnBasedFrameCore(session);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        int elapsed = mode == BattleAtbMode.Normal ? Samples + 1 : 0;
        Assert.Equal(elapsed, session.Frame);
        Assert.Equal(1000 - 2 * elapsed, player.NativeStatusTimers[1]);
        Assert.Equal(0, bytes);
    }

    private static BattleSession Create(BattleAtbMode mode)
    {
        return BattleTurnClockTestFixture.Create(new BattleDefinition
        {
            Combatants = [new() { Id = "player", Name = "Player", IsPlayer = true, Speed = 10, NativeDeathCount = 0 }, new() { Id = "enemy", Name = "Enemy", Speed = 10 }],
            NativeClockRules = new(1),
            NativeSupportRules = new(byte.MaxValue),
            NativeSavedBattleFlags = 0,
            NativeSavedBattleFlagsKnownMask = byte.MaxValue,
            NativeExamTimerAtEntry = NativeExamTimerState.FromColdProcess().SetRemaining(5000)
        }, mode);
    }
}
