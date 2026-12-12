using Memoria.FF8.Runtime;

namespace Memoria.FF8.Runtime.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class NativeFieldPaletteSlotsTests
{
    [Fact]
    public void FirstConsumersOwnSlotsAndRepeatedMaskedClutsKeepTheirIdentity()
    {
        NativeFieldPaletteSlots slots = new();
        Assert.Equal(0, slots.Select(16, 0x7E40, false));
        Assert.Equal(2, slots.Select(16, 0x7C00, false));
        Assert.Equal(0, slots.Select(16, 0xFE40, false));
        Assert.Equal(3, slots.Select(16, 0xFC00, true));
        Assert.Equal(4, slots.Select(16, 0x7C40, false));
        Assert.Equal(0, new NativeFieldPaletteSlots().Select(16, 0x7C40, false));
    }

    [Fact]
    public void PagesAndDepthsOwnIndependentPaletteTablesAndDirectColorDoesNotAllocate()
    {
        NativeFieldPaletteSlots slots = new();
        Assert.Equal(0, slots.Select(16, 0x7C00, false));
        Assert.Equal(0, slots.Select(17, 0x7E40, false));
        Assert.Equal(0, slots.Select(16 | 0x80, 0x7E40, false));
        Assert.Equal(0, slots.Select(16 | 0x100, 0x7E40, true));
        Assert.Equal(2, slots.Select(16, 0x7E40, false));
        Assert.Throws<NotSupportedException>(() => slots.Select(16 | 0x180, 0x7C00, false));
    }

    [Theory]
    [InlineData(0, 128)]
    [InlineData(1, 16)]
    public void CapacityRetainsTheNativeSlotZeroFallbackWithoutReassigningAnExistingClut(int depth, int capacity)
    {
        NativeFieldPaletteSlots slots = new();
        ushort page = (ushort)(16 | depth << 7);
        for (int index = 0; index < capacity; index++)
        {
            Assert.Equal(index * 2, slots.Select(page, (ushort)(0x7C00 + index), false));
        }
        Assert.Equal(0, slots.Select(page, 0x7FFF, false));
        Assert.Equal(1, slots.Select(page, 0x7FFF, true));
        Assert.Equal((capacity - 1) * 2, slots.Select(page, (ushort)(0x7C00 + capacity - 1), false));
    }

    [Fact]
    public void ZeroClutUsesTheNativeDiagnosticReplacementBeforeLookup()
    {
        NativeFieldPaletteSlots slots = new();
        Assert.Equal(0, slots.Select(16, 0, false));
        Assert.Equal(0, slots.Select(16, 1, false));
    }
}
