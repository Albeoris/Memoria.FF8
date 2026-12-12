using System.Collections;
using System.Numerics;
using System.Reflection;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.Assets.Tests;

public sealed class WorldTerrainStripeTests
{
    [Fact]
    public void UnevenStripesPreserveEqualDepthOrderAndTransparentOverlaps()
    {
        byte[] single = Render(1);
        byte[] striped = Render(4);

        Assert.Equal(single, striped);
        Assert.Equal(new byte[] { 50, 100, 50, 255 }, striped.AsSpan((3 * 11 + 1) * 4, 4).ToArray());
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, striped.AsSpan((10 * 11 + 10) * 4, 4).ToArray());
    }

    private static byte[] Render(int workers)
    {
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        WorldTerrainRenderer renderer = new(null!, 11, 11);
        Type rendererType = typeof(WorldTerrainRenderer);
        rendererType.GetMethod("EnsureSoftwareTarget", privateInstance)!.Invoke(renderer, null);
        Type vertexType = rendererType.GetNestedType("ScreenVertex", BindingFlags.NonPublic)!;
        Type triangleType = rendererType.GetNestedType("RasterTriangle", BindingFlags.NonPublic)!;
        IList triangles = (IList)rendererType.GetField("rasterTriangles", privateInstance)!.GetValue(renderer)!;
        Array.Fill((float[])rendererType.GetField("depth", privateInstance)!.GetValue(renderer)!, float.NegativeInfinity);
        rendererType.GetField("far", privateInstance)!.SetValue(renderer, 100f);
        byte[] pixels = (byte[])rendererType.GetField("pixels", privateInstance)!.GetValue(renderer)!;
        for (int alpha = 3; alpha < pixels.Length; alpha += 4)
        {
            pixels[alpha] = 255;
        }

        void Submit(float top, float bottom, float depth, Rgba32 color, bool transparent)
        {
            object Vertex(float x, float y) => Activator.CreateInstance(vertexType, x, y, depth, Vector2.Zero, null, null)!;
            PixelImage texture = new(1, 1, [color]);
            triangles.Add(Activator.CreateInstance(triangleType, Vertex(0, top), Vertex(0, bottom), Vertex(11, top), texture, transparent, null, null, null, Vector3.Zero)!);
        }

        Submit(-1, 12, 1, new Rgba32(200, 0, 0, 255), false);
        Submit(-1, 12, 1, new Rgba32(255, 255, 255, 255), false);
        Submit(2, 9, 2, new Rgba32(0, 0, 200, 255), true);
        Submit(2, 9, 2, new Rgba32(0, 200, 0, 255), true);
        Submit(4, 4, 3, new Rgba32(255, 255, 255, 255), false);
        Submit(-7, -1, 3, new Rgba32(255, 255, 255, 255), false);
        Submit(12, 16, 3, new Rgba32(255, 255, 255, 255), false);

        rendererType.GetMethod("RasterizeStripes", privateInstance)!.Invoke(renderer, [workers]);
        return pixels;
    }
}
