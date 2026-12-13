namespace Memoria.FF8;

public sealed class PortableTextShapingAllocationTests
{
    [Fact]
    public void FirstMeasurementGroupsGraphemesIntoContiguousRuns()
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
        // A single run needs glyph arrays and bidi data, without a second list of graphemes.
        Assert.InRange(allocated, 1, 75_000);
        before = GC.GetAllocatedBytesForCurrentThread();
        float repeatedAdvance = shaper.Measure(text);
        long repeatedAllocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(advance, repeatedAdvance);
        Assert.Equal(0, repeatedAllocated);
    }

    [Theory]
    [InlineData("... 123 A\u0301 longer line")]
    [InlineData("   ... ")]
    public void LeadingNeutralTextStaysInTheSameShapingRun(string text)
    {
        using PortableTextShaper shaper = new(20, "Arial");
        Assert.Equal((text, false), Assert.Single(shaper.VisualRuns(text)));
    }
}
