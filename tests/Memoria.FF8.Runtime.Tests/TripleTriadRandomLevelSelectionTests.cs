using Memoria.FF8.Runtime;

namespace Memoria.FF8.Runtime.Tests;

public sealed class TripleTriadRandomLevelSelectionTests
{
    [Fact]
    public void UsesOnlyRolledAndLowerOpponentLevelsWhenTheyCompleteTheHand()
    {
        NativeCardInventory inventory = Cards([0, 0, 22, 22, 44, 33, 33, 33, 33, 33]);
        var (selection, state) = TripleTriadRandomLevelSelection.Roll(inventory, 0b0010101, 10, 5);
        Assert.Equal(new TripleTriadRandomLevelSelection(5, 0b0010101), selection);
        Assert.Equal(new TripleTriadRandom(10).Draw(out _).State, state);
        Assert.True(selection.Includes(44));
        Assert.True(selection.Includes(0));
        Assert.False(selection.Includes(33));
        Assert.False(selection.Includes(77));
    }

    [Fact]
    public void ExtendsBelowLowestIncludedLevelWhenOpponentLevelsAreShort()
    {
        NativeCardInventory inventory = Cards([44, 22, 11, 11, 11, 33, 33, 33, 33, 33]);
        var (selection, _) = TripleTriadRandomLevelSelection.Roll(inventory, 0b0010100, 2, 5);
        Assert.Equal(new TripleTriadRandomLevelSelection(5, 0b0010110), selection);
        Assert.False(selection.Includes(33));
        Assert.True(selection.Includes(11));
    }

    [Fact]
    public void InsufficientLowerLevelsKeepUnrestrictedManualSelection()
    {
        NativeCardInventory inventory = Cards([0, 11, 11, 33, 34, 35, 36, 37]);
        var (selection, state) = TripleTriadRandomLevelSelection.Roll(inventory, 2, 7, 5);
        Assert.Equal(new TripleTriadRandomLevelSelection(2, 0), selection);
        Assert.True(selection.Includes(37));
        Assert.True(selection.Includes(77));
        Assert.Equal(new TripleTriadRandom(7).Draw(out _).State, state);
    }

    [Fact]
    public void EmptyCommonMaskStillRollsLevelOneAndAdvancesExactlyOnce()
    {
        NativeCardInventory inventory = Cards([0, 0, 0, 0, 0]);
        var (selection, state) = TripleTriadRandomLevelSelection.Roll(inventory, 0x80, 11, 5);
        Assert.Equal(new TripleTriadRandomLevelSelection(1, 1), selection);
        Assert.Equal(new TripleTriadRandom(11).Draw(out _).State, state);
    }

    private static NativeCardInventory Cards(int[] ids)
    {
        NativeCardInventory inventory = NativeCardInventory.CreateNewGame();
        foreach (int id in ids)
        {
            inventory = inventory.Acquire(id, out _);
        }
        return inventory;
    }
}
