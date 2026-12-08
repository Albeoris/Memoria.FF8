namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeRearFacingRuleTests
{
    [Theory]
    [InlineData(0, 100, true, 0, false, 0)]
    [InlineData(100, 100, true, 0, false, 0)]
    [InlineData(200, 0, true, 255, true, 0)]
    [InlineData(200, 0, false, 0, false, 0)]
    [InlineData(250, 100, false, 255, true, 0)]
    [InlineData(125, 100, true, 63, true, 1)]
    [InlineData(125, 100, true, 64, false, 1)]
    [InlineData(151, 50, true, 63, true, 1)]
    [InlineData(151, 50, true, 64, false, 1)]
    public void ResistanceUsesNativeByteThresholdAndOnlyConsumesPartialRolls(int resistance, int percent, bool immune, int roll, bool resisted, int expectedDraws)
    {
        NativeRearFacingRule rule = new(percent, immune, 100, true);
        int draws = 0;
        Assert.Equal(resisted, rule.Resists(resistance, () =>
        {
            draws++;
            return roll;
        }));
        Assert.Equal(expectedDraws, draws);
    }
}
