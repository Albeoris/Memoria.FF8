using Memoria.FF8.Runtime;

namespace Memoria.FF8.Runtime.Tests;

public sealed class TripleTriadTurnClockTests
{
    [Fact]
    public void ChargesOnlyPlayerFramesAndCreditsAfterPlacement()
    {
        TripleTriadTurnClock initial = new TripleTriadClockSetup(2, 5).Start();
        Assert.Same(initial, initial.Advance(TimeSpan.FromSeconds(1), awaitingHumanTurn: false));
        TripleTriadTurnClock selecting = initial.Advance(TimeSpan.FromSeconds(1), awaitingHumanTurn: true);
        Assert.Equal(1_900_000, selecting.RemainingMicroseconds);
        Assert.Equal(2, selecting.DisplaySeconds);
        TripleTriadTurnClock placing = selecting.BeginHumanPlacement(TimeSpan.FromMilliseconds(200));
        placing = placing.Advance(TimeSpan.FromMilliseconds(100), awaitingHumanTurn: false);
        Assert.Equal(1_800_000, placing.RemainingMicroseconds);
        Assert.Equal(100_000, placing.PlacementRemainingMicroseconds);
        TripleTriadTurnClock completed = placing.Advance(TimeSpan.FromMilliseconds(100), awaitingHumanTurn: false);
        Assert.Equal(6_700_000, completed.RemainingMicroseconds);
        Assert.Equal(0, completed.PlacementRemainingMicroseconds);
        Assert.Same(completed, completed.Advance(TimeSpan.FromSeconds(1), awaitingHumanTurn: false));
    }

    [Fact]
    public void TimeZeroAllowsAPlacementUntilTheNativeGraceEnds()
    {
        TripleTriadTurnClock clock = new TripleTriadClockSetup(1, 5).Start() with { RemainingMicroseconds = 0 };
        Assert.False(clock.Expired);
        Assert.Equal(0, clock.DisplaySeconds);
        Assert.Equal(5, clock.BeginHumanPlacement(TimeSpan.Zero).DisplaySeconds);
        TripleTriadTurnClock placing = clock.BeginHumanPlacement(TimeSpan.FromSeconds(2));
        for (int index = 0; index < 10; index++)
        {
            placing = placing.Advance(TimeSpan.FromMilliseconds(100), awaitingHumanTurn: false);
        }
        Assert.True(placing.Expired);
        Assert.Equal(-1_000_000, placing.RemainingMicroseconds);
        Assert.Equal(0, placing.PlacementRemainingMicroseconds);
    }

    [Theory]
    [InlineData(TripleTriadTradeRule.One, 1)]
    [InlineData(TripleTriadTradeRule.Diff, 0)]
    [InlineData(TripleTriadTradeRule.Direct, 1)]
    [InlineData(TripleTriadTradeRule.All, 5)]
    public void ForfeitUsesDeclaredWinnerWithoutChangingBoardOwners(TripleTriadTradeRule rule, int lostCount)
    {
        NativeCardInventory inventory = NativeCardInventory.CreateNewGame();
        for (int card = 0; card < 5; card++)
        {
            inventory = inventory.Acquire(card, out _);
        }
        int[] player = [0, 1, 2, 3, 4];
        int[] opponent = [11, 12, 13, 14, 15];
        int[] owners = [1, 0, 0, 0, 0, 0, 0, 1, 1, 1];
        int[] selected = rule == TripleTriadTradeRule.One ? [1] : [];
        TripleTriadTradeResult result = TripleTriadTrade.Settle(inventory, player, opponent, owners, rule, 51, Enumerable.Repeat(true, 10).ToArray(), selected, forfeitingPlayer: 0);
        Assert.Equal(lostCount, result.LostCardIds.Count);
        Assert.Equal(rule == TripleTriadTradeRule.Direct ? 2 : 0, result.GainedCardIds.Count);
    }
}
