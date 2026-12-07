namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeMenuRankVisibilityTests
{
    [Theory]
    [InlineData(149, 0, null)]
    [InlineData(149, 1, null)]
    [InlineData(145, 2, 5)]
    [InlineData(150, 0, 5)]
    [InlineData(65535, 0, 5)]
    public void SelectedRankUsesTheEventFlagOrUnsignedStoryWithoutEnablingSalary(int story, int flag, int? expected)
    {
        GameState state = GameSession.CreateColdProcess().State with
        {
            SeeD = NativeSeeDState.CreateNewGame(),
            EventMemory = NativeEventMemory.Empty.Write(256, 2, NativeScalarValue.Exact(story)).Write(433, 1, NativeScalarValue.Exact(flag))
        };
        NativeMenuRules rules = new() { SeeDRankVisibility = new(433, 2, 150) };
        Assert.Equal(expected, rules.VisibleSeeDRank(state));
        Assert.Null(NativeMenuRules.Original.VisibleSeeDRank(state));
        Assert.False(state.SeeD.SalaryUiEnabled);
    }
}
