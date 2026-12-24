namespace Memoria.FF8.Runtime.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class NativeDuelChordTests
{
    private static readonly BattleNativeDuelChoice Offered = new(7, 4, "Move", true, false, [0x1000, 0xC0, 0x10]);

    [Theory]
    [InlineData(0, 3, true, true)]
    [InlineData(2, 3, true, true)]
    [InlineData(3, 3, true, false)]
    [InlineData(0, 0, true, false)]
    [InlineData(0, 3, false, false)]
    public void SplitPressRequiresOverlappingButtonsAndAnUnexpiredPollWindow(int emptyPolls, int window, bool held, bool accepted)
    {
        BattleNativeDuelState state = Poll(Ready() with { InputCursor = 6 }, 0x1000);
        state = Poll(state, 0x80);
        for (int index = 0; index < emptyPolls; index++)
        {
            state = Poll(state, 0, 0x80);
        }
        state = NativeBattleTestSnapshots.Independent(state);
        state = Poll(state, 0x40, held ? (ushort)0xC0 : (ushort)0x40, window);
        Assert.Equal(accepted ? (byte)0 : (byte)1, state.InputCursor);
        Assert.Equal(accepted ? (ushort)0xC0 : (ushort)0x80, state.InputRing[0]);
        Assert.Equal(accepted ? BattleNativeDuelPhase.AwaitingEffect : BattleNativeDuelPhase.Ready, Poll(state, 0x10).Phase);
    }

    [Fact]
    public void InvalidPrefixOrExtraBitCannotConsumeThePreviousEdge()
    {
        BattleNativeDuelState state = Poll(Ready(), 0x80);
        Assert.Equal((byte)2, Poll(state, 0x40, 0xC0).InputCursor);
        state = Poll(Poll(Ready(), 0x1000), 0x40);
        Assert.Equal((byte)3, Poll(state, 0x90, 0xD0).InputCursor);
        Assert.Equal((byte)3, Poll(state, 0xC0, 0xC0).InputCursor);
        BattleNativeDuelState merged = Poll(state, 0x880, 0x8C0);
        Assert.Equal((ushort)0xC0, merged.InputRing[2]);
        Assert.Equal((byte)7, Poll(merged, 0x10).Selection1D28DEF);
    }

    [Fact]
    public void SimultaneousButtonsKeepTheStockPathAndManualLearnedGate()
    {
        BattleNativeDuelState state = Poll(Poll(Ready(), 0x1000, window: 0), 0xC0, window: 0);
        Assert.Equal((byte)7, Poll(state, 0x10, window: 0).Selection1D28DEF);
        BattleNativeDuelState locked = NativeBattleDuelRules.AdvanceWidget(state, false, 0x10, false, [Offered with { Learned = false }], NoRandom, (ushort)(1 << Offered.ActionId), 3);
        Assert.Equal(BattleNativeDuelPhase.Ready, locked.Phase);
    }

    private static BattleNativeDuelState Ready()
    {
        BattleTargetRequest target = NativeBattleTargetRequestAdapter.Decode(8, BattleTargetEligibility.SavedStatus, BattleTargetReplacement.UseCurrentBattlePolicy, samplesOriginalSlots: true);
        return new(0, target, 400, 400, BattleNativeDuelPhase.Ready) { WidgetPhase = 4, Selection1D28DEF = 254 };
    }

    private static BattleNativeDuelState Poll(BattleNativeDuelState state, ushort pulse, ushort held = 0, int window = 3)
    {
        return NativeBattleDuelRules.AdvanceWidget(state with { PreviousButtons = held }, false, pulse, false, [Offered], NoRandom, chordWindowPolls: window);
    }

    private static ushort NoRandom() => throw new InvalidOperationException();
}
