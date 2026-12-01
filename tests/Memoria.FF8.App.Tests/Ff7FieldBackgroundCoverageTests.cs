using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;
using Color = Microsoft.Xna.Framework.Color;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7FieldBackgroundCoverageTests
{
    [Fact]
    public void PaletteWritesUpdateTheResidentGpuRectangleAndMissedRevisionsReload()
    {
        PcFieldTile first = new(0, 0, -16, 0, 0, 0, 0, 0, 16, 16, 0, 4095, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, ReadOnlyMemory<byte>.Empty);
        PcFieldTile second = first with { Index = 1, DestinationX = 0, PaletteId = 1 };
        PcFieldBackground background = new(320, 240, [0, 0], [[first, second]], [new(0, 0, 1, new byte[65536])]);
        PcFieldPalettes palettes = new(0, 0, 1, [[31], [31 << 10]]);
        PcFieldCamera camera = new(Vector3.Zero, Vector3.Zero, Vector3.Zero, 0, Vector3.Zero, 0, 0);
        PcFieldTriggers triggers = new("atlas", 0, 0, -160, -120, 160, 120, [], [], [], []);
        Ff7FieldResources field = new("atlas-fixture", null!, null!, null!, [camera], [], triggers, palettes, background);
        Ff7FieldRenderer renderer = new(field, new Dictionary<int, Ff7FieldModelResources>(), new(50, 32000));
        ushort[][] rows = palettes.CreateCachedBackgroundRows(background);
        Ff7FieldRenderFrame frame = new(0, Vector2.Zero, [], new ushort[256], PaletteRows: rows);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using GpuTriangleRenderer skipped = new(device.Device);
        renderer.Render(gpu, 320, 240, frame);
        renderer.Render(skipped, 320, 240, frame);
        Color[] original = GpuTestDevice.Read(gpu.Target);
        Assert.Equal(Color.Red, original[125 * 320 + 150]);
        Assert.Equal(Color.Blue, original[125 * 320 + 170]);
        long fullBytes = gpu.FrameTextureUploadBytes;
        var image = Assert.Single(gpu.PresentedTextureImages);

        rows[0][0] = 31 << 5;
        renderer.Render(gpu, 320, 240, frame with { PaletteVersion = 1 });
        Assert.Equal(16 * 16 * 4, gpu.FrameTextureUploadBytes);
        Assert.Same(image, Assert.Single(gpu.PresentedTextureImages));
        Color[] updated = GpuTestDevice.Read(gpu.Target);
        Assert.Equal(new Color(0, 255, 0), updated[125 * 320 + 150]);
        Assert.Equal(Color.Blue, updated[125 * 320 + 170]);
        renderer.Render(gpu, 320, 240, frame with { PaletteVersion = 1 });
        Assert.Equal(0, gpu.FrameTextureUploads);

        rows[0][0] = 0;
        renderer.Render(gpu, 320, 240, frame with { PaletteVersion = 2 });
        Color[] transparent = GpuTestDevice.Read(gpu.Target);
        Assert.Equal(Color.Black, transparent[125 * 320 + 150]);
        renderer.Render(skipped, 320, 240, frame with { PaletteVersion = 2 });
        Assert.Equal(fullBytes, skipped.FrameTextureUploadBytes);
        Assert.Equal(transparent, GpuTestDevice.Read(skipped.Target));
    }

    [Theory]
    [InlineData("junonr2", 1292, 969)]
    [InlineData("junonr2", 1780, 1335)]
    [InlineData("junonr2", 1920, 1080)]
    [InlineData("junonr1", 1915, 969)]
    [InlineData("junonl2", 1915, 969)]
    [InlineData("md1stin", 1915, 969)]
    public void InstalledBackgroundPixelsDoNotChangeWithMultisampling(string name, int width, int height)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Set MEMORIA_FF7_GAME_DIR for original field background coverage.");
        Ff7FieldResources field = Ff7FieldResources.Load(Ff7Installation.Discover(root!), name);
        Ff7FieldRenderer renderer = new(field, new Dictionary<int, Ff7FieldModelResources>(), new(50, 32000));
        Vector2[] offsets = [Vector2.Zero, new(-240.25f, 40.5f), new(-160.5f, -16.125f)];
        List<Color[]> expected = [];
        foreach (int samples in new[] { 0, 8 })
        {
            using GpuTestDevice device = new(samples);
            using GpuTriangleRenderer gpu = new(device.Device);
            for (int index = 0; index < offsets.Length; index++)
            {
                renderer.Render(gpu, width, height, new(0, offsets[index], [], new ushort[256]));
                Color[] pixels = GpuTestDevice.Read(gpu.Target);
                if (samples == 0)
                {
                    expected.Add(pixels);
                    Assert.Contains(pixels, pixel => pixel.R != 0 || pixel.G != 0 || pixel.B != 0);
                }
                else
                {
                    Assert.True(gpu.Target.MultiSampleCount > 0);
                    int differences = expected[index].Zip(pixels).Count(pair => pair.First != pair.Second);
                    Assert.True(differences == 0, $"{name} {width}x{height} camera {offsets[index]}: {differences} pixels changed at tile boundaries.");
                }
            }
        }
    }
}
