using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class WorldRenderTargetAllocationTests
{
    [Fact]
    public void ConstructingAnUnrenderedWorldDoesNotAllocateAViewportSizedSoftwareTarget()
    {
        _ = new WorldTerrainRenderer(null!, 1, 1);
        long before = GC.GetAllocatedBytesForCurrentThread();
        WorldTerrainRenderer renderer = new(null!, 2560, 1440);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.InRange(allocated, 0, 1024 * 1024);
        GC.KeepAlive(renderer);
    }
}
