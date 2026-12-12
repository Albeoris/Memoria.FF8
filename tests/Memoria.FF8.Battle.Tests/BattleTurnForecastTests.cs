using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Battle.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class BattleTurnForecastTests
{
    [Fact]
    public void FasterParticipantTakesMoreTurns()
    {
        ImmutableArray<BattleTurnForecastEntry> turns = BattleTurnForecaster.Forecast(
        [
            new("fast", true, 0, 4000, 300, false),
            new("slow", false, 0, 4000, 100, false)
        ], 5);
        // fast fills at 14, 28, 42, 56; slow at 40.
        Assert.Equal(["fast", "fast", "slow", "fast", "fast"], turns.Select(turn => turn.ActorId));
        Assert.Equal([14L, 28, 40, 42, 56], turns.Select(turn => turn.PollsUntil));
    }

    [Fact]
    public void ReadyParticipantsComeFirstAndEnemiesWinSamePollTies()
    {
        ImmutableArray<BattleTurnForecastEntry> turns = BattleTurnForecaster.Forecast(
        [
            new("a", true, 2000, 4000, 100, false),
            new("b", false, 2000, 4000, 100, false),
            new("c", true, 2000, 4000, 100, false),
            new("ready", true, 4000, 4000, 100, true)
        ], 4);
        // The enemy's AI callback is queued on the poll it fills; party members then choose in combatant order.
        Assert.Equal(["ready", "b", "a", "c"], turns.Select(turn => turn.ActorId));
        Assert.Equal(0, turns[0].PollsUntil);
    }

    [Fact]
    public void CompletedSummonFollowsAnEnemyAndPrecedesAPartyMemberOnTheSamePoll()
    {
        ImmutableArray<BattleTurnForecastEntry> turns = BattleTurnForecaster.Forecast(
        [
            new("ally", true, 3000, 4000, 100, false),
            new("squall", true, 0, 4000, 100, false, SummonPolls: 10, GuardianForceId: 5),
            new("enemy", false, 3000, 4000, 100, false)
        ], 3);
        Assert.Equal(["enemy", "squall", "ally"], turns.Select(turn => turn.ActorId));
        Assert.Equal([BattleTurnForecastKind.Turn, BattleTurnForecastKind.GuardianForce, BattleTurnForecastKind.Turn], turns.Select(turn => turn.Kind));
        Assert.All(turns, turn => Assert.Equal(10, turn.PollsUntil));
    }

    [Theory]
    [InlineData(1u)]
    [InlineData(8u)]
    public void ChargeStepHoldsForSleepAndStopAndCancelsWithoutTheSummoner(uint holdStatus)
    {
        Assert.Equal(2, NativeBattleGuardianForceRules.ChargeStep(true, true, 0, 0, 0, false));
        Assert.Equal(0, NativeBattleGuardianForceRules.ChargeStep(true, true, 0, holdStatus, 0, false));
        Assert.Equal(0, NativeBattleGuardianForceRules.ChargeStep(true, true, 0, 0, 0x400, false));
        Assert.Equal(0, NativeBattleGuardianForceRules.ChargeStep(true, true, 0, 0, 0, true));
        Assert.Null(NativeBattleGuardianForceRules.ChargeStep(false, true, 0, holdStatus, 0, false));
        Assert.Null(NativeBattleGuardianForceRules.ChargeStep(true, false, 0, 0, 0, false));
    }

    [Fact]
    public void PartialGaugeUsesRemainingDistance()
    {
        ImmutableArray<BattleTurnForecastEntry> turns = BattleTurnForecaster.Forecast(
        [
            new("almost", true, 3900, 4000, 50, false),
            new("haste", false, 0, 4000, 1000, false)
        ], 2);
        Assert.Equal(["almost", "haste"], turns.Select(turn => turn.ActorId));
        Assert.Equal([2L, 4], turns.Select(turn => turn.PollsUntil));
    }

    [Fact]
    public void ChargingGuardianForceResolvesBeforeSummonerActsAgain()
    {
        ImmutableArray<BattleTurnForecastEntry> turns = BattleTurnForecaster.Forecast(
        [
            new("squall", true, 0, 4000, 400, false, SummonPolls: 15, GuardianForceId: 3),
            new("enemy", false, 0, 4000, 200, false)
        ], 3);
        Assert.Equal(BattleTurnForecastKind.GuardianForce, turns[0].Kind);
        Assert.Equal(15, turns[0].PollsUntil);
        Assert.Equal(3, turns[0].GuardianForceId);
        // Enemy fills at 20; Squall restarts from empty after the summon and fills at 25.
        Assert.Equal(["enemy", "squall"], turns.Skip(1).Select(turn => turn.ActorId));
        Assert.Equal(BattleTurnForecastKind.Turn, turns[2].Kind);
        Assert.Equal(25, turns[2].PollsUntil);
    }

    [Fact]
    public void StoppedParticipantNeverAppearsAndListEndsWhenNobodyCanFill()
    {
        ImmutableArray<BattleTurnForecastEntry> stopped = BattleTurnForecaster.Forecast(
        [
            new("stopped", false, 1000, 4000, 0, false),
            new("moving", true, 0, 4000, 1000, false)
        ], 3);
        Assert.All(stopped, turn => Assert.Equal("moving", turn.ActorId));
        ImmutableArray<BattleTurnForecastEntry> frozen = BattleTurnForecaster.Forecast([new("ready-but-stopped", true, 4000, 4000, 0, true)], 4);
        Assert.Single(frozen);
    }

    [Fact]
    public void HeldGainDelaysOnlyTheNextTurn()
    {
        ImmutableArray<BattleTurnForecastEntry> turns = BattleTurnForecaster.Forecast(
        [
            new("frozen", false, 0, 4000, 400, false, HeldGain: 2000),
            new("other", true, 0, 4000, 300, false)
        ], 3);
        // frozen needs 6000 gain (2000 held + 4000 gauge) = 15 polls, then 10 per turn; other fills at 14 and 28.
        Assert.Equal(["other", "frozen", "frozen"], turns.Select(turn => turn.ActorId));
        Assert.Equal([14L, 15, 25], turns.Select(turn => turn.PollsUntil));
    }

    [Fact]
    public void EnemySlotOrderOverridesParticipantEnumerationOrder()
    {
        ImmutableArray<BattleTurnForecastEntry> turns = BattleTurnForecaster.Forecast(
        [
            new("slot2", false, 3000, 4000, 100, false) { TurnOrder = 2 },
            new("slot0", false, 3000, 4000, 100, false) { TurnOrder = 0 }
        ], 2);
        Assert.Equal(["slot0", "slot2"], turns.Select(turn => turn.ActorId));
    }

    [Fact]
    public void QueuedSummonPrecedesNewSamePollCommands()
    {
        ImmutableArray<BattleTurnForecastEntry> turns = BattleTurnForecaster.Forecast(
        [
            new("enemy", false, 4000, 4000, 100, true),
            new("caster", true, 4000, 4000, 100, false, SummonPolls: 0) { SummonQueued = true }
        ], 3);
        Assert.Equal(["caster", "enemy", "enemy"], turns.Select(turn => turn.ActorId));
        Assert.Equal([0L, 0L, 40L], turns.Select(turn => turn.PollsUntil));
    }

    [Fact]
    public void PollsToFillRoundsUp()
    {
        Assert.Equal(0, BattleTurnForecaster.PollsToFill(0, 7));
        Assert.Equal(1, BattleTurnForecaster.PollsToFill(7, 7));
        Assert.Equal(2, BattleTurnForecaster.PollsToFill(8, 7));
        Assert.Throws<ArgumentOutOfRangeException>(() => BattleTurnForecaster.PollsToFill(10, 0));
    }

    [Fact]
    public void GainMatchesNativeGaugeAdvance()
    {
        NativeBattleAtbState gauge = new(40_000, 0);
        foreach (uint statuses in new uint[] { 0, 2, 4 })
        {
            int expected = gauge.Advance(45, 8, 1, 0, statuses).Current;
            Assert.Equal(expected, NativeBattleAtbState.FrameGain(45, 8, statuses, 30));
        }
    }
}
