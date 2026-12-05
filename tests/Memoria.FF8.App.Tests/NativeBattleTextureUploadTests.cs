using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;
using Color = Microsoft.Xna.Framework.Color;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class NativeBattleTextureUploadTests
{
    [Fact]
    public void DirtyBoxCopiesAllChangedPixelsAndSkipsUnchangedVersions()
    {
        PixelImage canvas = new(256, 256);
        PixelImage source = new(256, 256);
        TextureRegionUpdates updates = TextureRegionUpdates.Create(canvas);
        source[31, 6] = new(2, 45, 93, 2);
        source[44, 9] = new(3, 92, 26, 128);
        source[16, 8] = new(255, 0, 0, 255);
        GpuTriangleRenderer.UpdateNativePage(canvas, source, updates);
        Assert.Equal(new TexturePixelRegion(16, 6, 29, 4), Assert.Single(updates.Regions.ToArray()));
        Assert.Equal(1, updates.Revision);
        Assert.Equal(source.Pixels, canvas.Pixels);
        GpuTriangleRenderer.UpdateNativePage(canvas, source, updates);
        Assert.Equal(1, updates.Revision);
    }

    [Fact]
    public void NativePagesUploadOneDirtyBoxAndKeepDifferentVersionsInTheSameScene()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = GpuTriangleRenderer.CreateBattleRenderer(device.Device);
        NativeBattleTextureUploadSlot slot = new(new object());
        PixelImage first = Page(slot, new(0, 0, 255));
        PixelImage second = Page(slot, new(0, 255, 0));
        PixelImage third = Page(slot, new(255, 0, 0));
        third[3, 2] = new(255, 0, 0);
        PixelImage fourth = Page(slot, new(0, 0, 255));

        Render(renderer, first);
        Assert.Equal(256 * 256 * 4, renderer.FrameTextureUploadBytes);
        Render(renderer, second);
        Assert.Equal(256 * 256 * 4, renderer.FrameTextureUploadBytes);
        Render(renderer, third);
        Assert.Equal(4 * 3 * 4, renderer.FrameTextureUploadBytes);
        Assert.Equal(Color.Red, GpuTestDevice.Read(renderer.Target)[2 * 16 + 2]);

        renderer.Begin(16, 16, new Vector4(0, 0, 0, 1));
        Half(renderer, third, 0);
        Half(renderer, fourth, 8);
        renderer.End();
        Color[] pixels = GpuTestDevice.Read(renderer.Target);
        Assert.Equal(Color.Red, pixels[2 * 16 + 2]);
        Assert.Equal(Color.Blue, pixels[2 * 16 + 10]);
        Assert.Equal(256 * 256 * 4, renderer.FrameTextureUploadBytes);
    }

    private static PixelImage Page(NativeBattleTextureUploadSlot slot, Rgba32 first)
    {
        PixelImage image = new(256, 256);
        image[0, 0] = first;
        slot.Register(image);
        return image;
    }

    private static void Render(GpuTriangleRenderer renderer, PixelImage image)
    {
        renderer.Begin(16, 16, new Vector4(0, 0, 0, 1));
        Half(renderer, image, 0);
        renderer.End();
    }

    private static void Half(GpuTriangleRenderer renderer, PixelImage image, int left)
    {
        TriangleVertex a = new(new(left, 0), 0.5f, 1, Vector2.Zero, Vector4.One);
        TriangleVertex b = a with { Position = new(left + 8, 0) };
        TriangleVertex c = a with { Position = new(left, 16) };
        TriangleVertex d = a with { Position = new(left + 8, 16) };
        TriangleMaterial material = new(image);
        renderer.Draw(a, b, c, material);
        renderer.Draw(b, d, c, material);
    }
}
