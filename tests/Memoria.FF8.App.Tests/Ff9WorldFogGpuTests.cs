using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;
using Color = Microsoft.Xna.Framework.Color;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff9WorldFogGpuTests
{
    [Fact]
    public void DetailDepthInterpolatesPerVertexProjection()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        PixelImage white = new(1, 1, [new Rgba32(255, 255, 255)]);
        PixelImage black = new(1, 1, [new Rgba32(0, 0, 0)]);
        TriangleDetail layer = new(black, Vector2.One, Vector2.Zero, 1, 1, 1);
        TriangleVertex a = new(Vector2.Zero, 0, 1, Vector2.Zero, Vector4.One);
        TriangleVertex b = new(new Vector2(66, 0), 0.5f, 0.5f, Vector2.Zero, Vector4.One);
        TriangleVertex c = b with { Position = new Vector2(0, 66) };

        // At the center reciprocal W is 3/4. The interpolated complement of
        // projected depth is (1/2 + 1/8) / (3/4), or 5/6.
        Assert.InRange(Red(layer), 63, 65);
        Assert.InRange(Red(layer with { ProjectedDepth = true }), 41, 44);

        int Red(TriangleDetail detail)
        {
            gpu.Begin(33, 33, Vector4.One);
            gpu.Draw(a, b, c, new TriangleMaterial(white) { Detail = detail });
            gpu.End();
            return GpuTestDevice.Read(gpu.Target)[16 * 33 + 16].R;
        }
    }

    [Fact]
    public void HeightFogIntegratesOnlyBelowThePlaneAndComposesWithRadialFog()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        TriangleFogProfile below = new(16, Vector3.UnitY, -2, 0.1f);
        TriangleMaterial material = new(null) { FogProfile = below, FogStart = 10, FogEnd = 20 };
        Color[] mist = Draw(material);
        Check(mist, 16, 16, 204);
        Check(mist, 16, 8, 244);
        Check(mist, 16, 24, 127);

        Color[] banked = Draw(material with { FogProfile = below with { VerticalAxis = Vector3.UnitX } });
        Check(banked, 16, 16, 204);
        Check(banked, 24, 16, 244);
        Check(banked, 8, 16, 127);

        Color[] above = Draw(material with { FogProfile = below with { CameraHeight = 2 } });
        Check(above, 16, 16, 255);
        Check(above, 16, 8, 255);
        Check(above, 16, 24, 229);

        Color[] combined = Draw(material with { FogProfile = below with { RadialRange = new Vector2(10, 12) } });
        Check(combined, 16, 16, 204);
        Check(combined, 16, 8, 100);
        Check(combined, 16, 24, 52);

        Color[] linear = Draw(material with { FogProfile = null, FogStart = 5, FogEnd = 15 });
        Check(linear, 16, 8, 128);
        Check(linear, 16, 24, 128);
        Color[] clear = Draw(new TriangleMaterial(null));
        Check(clear, 16, 24, 255);
        Color[] subtract = Draw(new TriangleMaterial(null, TriangleBlend.AlphaSubtract), 0.25f);
        Check(subtract, 16, 16, 191);

        Color[] Draw(TriangleMaterial surface, float alpha = 1)
        {
            Vector4 color = new(1, 1, 1, alpha);
            TriangleVertex Vertex(float x, float y) => new(new Vector2(x, y), 0.9f, 0.1f, Vector2.Zero, color);
            gpu.Begin(33, 33, Vector4.One);
            gpu.Draw(Vertex(0, 0), Vertex(80, 0), Vertex(0, 80), surface);
            gpu.End();
            return GpuTestDevice.Read(gpu.Target);
        }

        static void Check(Color[] image, int x, int y, int value)
        {
            Color pixel = image[y * 33 + x];
            Assert.InRange((int)pixel.R, value - 2, value + 2);
            Assert.Equal(pixel.R, pixel.G);
            Assert.Equal(pixel.R, pixel.B);
        }
    }
}
