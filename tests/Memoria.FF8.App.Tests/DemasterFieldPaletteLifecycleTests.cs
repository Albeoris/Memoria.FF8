using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.App.Tests;

public sealed partial class DemasterFieldRenderingTests
{
    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void VisibleNativeConsumersAllocatePaletteSlotsWithoutChangingSharedAuthoredTargets()
    {
        VerifyPaletteLifecycle(useGpu: false);
    }

    [Fact]
    public void GpuRendererMatchesRestoredNativePaletteSlots()
    {
        VerifyPaletteLifecycle(useGpu: true);
    }

    private static void VerifyPaletteLifecycle(bool useGpu)
    {
        using InMemoryResourceSource source = new(Source);
        ResourceService resources = new(source);
        var first = Map(0, 0, palette: 9, z: 10);
        var animated0 = Map(16, 16, palette: 3, parameter: 7, state: 0, z: 20);
        var animated1 = Map(16, 16, palette: 5, parameter: 7, state: 1, z: 20);
        BackgroundTile[] tiles = Register(resources, [first, animated0, animated1], _ => Solid(new(20, 30, 40)), nativePaletteSlots: true);
        ModFile plain = Page(Stem + ".png", (_, _) => new(240, 240, 240));
        ModFile zero = Page(Stem + "_0.png", (_, _) => new(20, 40, 220));
        ModFile second = Page(Stem + "_2.png", (_, _) => new(220, 40, 20));
        resources.Prepare(Resolver(plain, zero, second)).Commit();
        TextureValue sourceValue = tiles[0].Texture!.Value;
        FieldAssets field = Field(tiles);
        FieldRenderer renderer = Renderer(field);
        byte[] initial = renderer.Render(new Dictionary<int, int> { [7] = 0 }, [], TimeSpan.Zero).ToArray();
        Assert.Equal(0, renderer.ReadNativePaletteSlot(tiles[1]));
        Assert.Equal(2, renderer.ReadNativePaletteSlot(tiles[0]));
        Assert.Null(renderer.ReadNativePaletteSlot(tiles[2]));
        Assert.Equal(new Rgba32(220, 40, 20), Sample(initial, 164, 116));
        Assert.Equal(new Rgba32(20, 40, 220), Sample(initial, 180, 116));
        Assert.Same(sourceValue, tiles[0].Texture!.Value);
        byte[] changed = renderer.Render(new Dictionary<int, int> { [7] = 1 }, [], TimeSpan.Zero).ToArray();
        Assert.Equal(4, renderer.ReadNativePaletteSlot(tiles[2]));
        Assert.Equal(new Rgba32(240, 240, 240), Sample(changed, 180, 116));
        Assert.Equal(initial, renderer.Render(new Dictionary<int, int> { [7] = 0 }, [], TimeSpan.Zero));
        FieldRenderer independent = Renderer(field);
        independent.Render(new Dictionary<int, int> { [7] = 1 }, [], TimeSpan.Zero);
        Assert.Equal(0, independent.ReadNativePaletteSlot(tiles[2]));
        Assert.Null(independent.ReadNativePaletteSlot(tiles[1]));
        Assert.Equal(4, renderer.ReadNativePaletteSlot(tiles[2]));
        Assert.Equal(initial, renderer.Render(new Dictionary<int, int> { [7] = 0 }, [], TimeSpan.Zero));
        resources.Prepare(Resolver(plain, zero)).Commit();
        byte[] removed = renderer.Render(new Dictionary<int, int> { [7] = 0 }, [], TimeSpan.Zero).ToArray();
        Assert.Equal(new Rgba32(240, 240, 240), Sample(removed, 164, 116));
        Assert.Equal(2, renderer.ReadNativePaletteSlot(tiles[0]));
        resources.Prepare(Resolver(plain, zero, second)).Commit();
        Assert.Equal(initial, renderer.Render(new Dictionary<int, int> { [7] = 0 }, [], TimeSpan.Zero));
        using GpuTestDevice? device = useGpu ? new() : null;
        using GpuTriangleRenderer? gpu = device is null ? null : new(device.Device);
        if (gpu is not null)
        {
            renderer.TriangleRenderer = gpu;
            renderer.Render(new Dictionary<int, int> { [7] = 0 }, [], TimeSpan.Zero);
            AssertPixels(initial, GpuTestDevice.Read(gpu.Target));
        }

        resources.Prepare(null).Commit();
        renderer.Render(new Dictionary<int, int> { [7] = 0 }, [], TimeSpan.Zero);
        Assert.Equal(new Rgba32(20, 30, 40), renderer.ReadPresentedBackgroundTexture(tiles[0])!.Image[0, 0]);
        Assert.False(renderer.ReadPresentedBackgroundTexture(tiles[0])!.IsReplacement);
    }
}
