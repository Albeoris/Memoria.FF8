namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleMagicRepetitionTests
{
    [Theory]
    [InlineData(0u, new[] { 1 })]
    [InlineData(0x20000u, new[] { 1, 2 })]
    [InlineData(0x40000u, new[] { 1, 3 })]
    [InlineData(0x60000u, new[] { 1, 2, 3 })]
    public void NativeSelectionPreservesTheDistinctDoubleAndTripleModes(uint statuses, int[] expected)
    {
        Assert.Equal(expected, NativeBattleMagicRepetition.NativeCounts(statuses, 1));
        Assert.Equal(expected, NativeBattleMagicRepetition.NativeCounts(statuses, 100));
        Assert.Empty(NativeBattleMagicRepetition.NativeCounts(statuses, 0));
    }

    [Theory]
    [InlineData(0x40000u, 2, 0u, new[] { 1, 2 })]
    [InlineData(0x60000u, 1, 0u, new[] { 1 })]
    [InlineData(0x60000u, 0, 0x60u, new int[0])]
    [InlineData(0u, 1, 0x40u, new[] { 1 })]
    [InlineData(0x20000u, 1, 0x40u, new[] { 1, 2 })]
    [InlineData(0x40000u, 1, 0x20u, new[] { 1, 2 })]
    [InlineData(0x40000u, 2, 0x20u, new[] { 1, 3 })]
    [InlineData(0x40000u, 1, 0x40u, new[] { 1, 3 })]
    [InlineData(0x60000u, 1, 0x60u, new[] { 1, 2, 3 })]
    public void PlayerSelectionOffersTheAffordableGroupForEachActiveStatus(uint statuses, int available, uint passives, int[] expected)
    {
        Assert.Equal(expected, NativeBattleMagicRepetition.PlayerCounts(statuses, available, passives));
    }

    [Theory]
    [InlineData(0u, 2, 3)]
    [InlineData(0x20u, 1, 2)]
    [InlineData(0x40u, 1, 1)]
    [InlineData(0x60u, 1, 1)]
    public void EquippedPassivesPriceTheNumberOfCastsPerformed(uint passives, int doubleCost, int tripleCost)
    {
        Assert.Equal(0, NativeBattleMagicRepetition.Cost(0, passives));
        Assert.Equal(1, NativeBattleMagicRepetition.Cost(1, passives));
        Assert.Equal(doubleCost, NativeBattleMagicRepetition.Cost(2, passives));
        Assert.Equal(tripleCost, NativeBattleMagicRepetition.Cost(3, passives));
        Assert.Equal(4, NativeBattleMagicRepetition.Cost(4, passives));
    }

    [Theory]
    [InlineData(0u, true, false, false)]
    [InlineData(0x20000u, true, true, false)]
    [InlineData(0x40000u, true, true, true)]
    [InlineData(0x60000u, true, true, true)]
    public void EachRepeatChecksTheCastersCurrentStatusInsteadOfTheOriginalSelection(uint statuses, bool first, bool second, bool third)
    {
        Assert.Equal(first, NativeBattleMagicRepetition.AdmitsRepeat(statuses, 1));
        Assert.Equal(second, NativeBattleMagicRepetition.AdmitsRepeat(statuses, 2));
        Assert.Equal(third, NativeBattleMagicRepetition.AdmitsRepeat(statuses, 3));
        Assert.False(NativeBattleMagicRepetition.AdmitsRepeat(statuses, 0));
        Assert.False(NativeBattleMagicRepetition.AdmitsRepeat(statuses, 4));
    }

    [Fact]
    public void AStatusRemovedBetweenCastsStopsTheNextRepeatedAction()
    {
        Assert.True(NativeBattleMagicRepetition.AdmitsRepeat(0x40000, 2));
        Assert.False(NativeBattleMagicRepetition.AdmitsRepeat(0, 2));
        Assert.False(NativeBattleMagicRepetition.AdmitsRepeat(0x20000, 3));
    }
}
