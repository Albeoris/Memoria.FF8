namespace Memoria.FF8;

public sealed class PortableTextShapingAllocationTests
{
    [Fact]
    public void FirstMeasurementKeepsGraphemeWorkingStorageInValueRows()
    {
        using (PortableTextShaper warmup = new(20, "Arial"))
        {
            _ = warmup.Measure("a");
        }
        using PortableTextShaper shaper = new(20, "Arial");
        string text = new('a', 512);
        long before = GC.GetAllocatedBytesForCurrentThread();
        float advance = shaper.Measure(text);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(advance > 0);
        // Includes shaped glyph arrays, bidi data and the cached line, but leaves no budget
        // for one copied string, boxed rune enumerator and heap record per grapheme.
        Assert.InRange(allocated, 1, 120_000);
        before = GC.GetAllocatedBytesForCurrentThread();
        float repeatedAdvance = shaper.Measure(text);
        long repeatedAllocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(advance, repeatedAdvance);
        Assert.Equal(0, repeatedAllocated);
    }
}
