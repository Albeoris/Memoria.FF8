using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class BattleConcurrentEffectRenderingTests
{
    [Fact]
    public void ConcurrentEffectsUseIndependentTexturesAndShareOneDepthSubmission()
    {
        NativeBattlePreparedPrimitiveFrame primary = TexturedFrame(50);
        NativeBattlePreparedPrimitiveFrame first = TexturedFrame(40);
        NativeBattlePreparedPrimitiveFrame second = TexturedFrame(30);
        NativeBattleEffectTextureState red = Texture(0x001F);
        NativeBattleEffectTextureState green = Texture(0x03E0);
        NativeBattleEffectTextureState blue = Texture(0x7C00);
        NativeBattlePrimitiveCapabilities capabilities = NativeBattlePrimitiveCapabilities.PrimaryRgba8() with { DirectTextureFormat = NativeBattlePcDirectTextureFormat.Rgb555 };
        Capture capture = new();
        BattleRenderer renderer = new(320, 216) { TriangleRenderer = capture };

        renderer.RenderNativePrimitiveFrame(primary, red, capabilities: capabilities, concurrentEffects: [new(11, first, green), new(12, second, blue)]);

        Assert.Equal(1, capture.Begins);
        Assert.Equal(1, capture.Ends);
        Assert.Equal(3, capture.Triangles.Count);
        Assert.Equal(3, capture.Triangles.Select(triangle => triangle.Depth).Distinct().Count());
        Assert.Collection(capture.Triangles,
            triangle => Assert.True(triangle.Pixel.R > triangle.Pixel.G && triangle.Pixel.R > triangle.Pixel.B),
            triangle => Assert.True(triangle.Pixel.G > triangle.Pixel.R && triangle.Pixel.G > triangle.Pixel.B),
            triangle => Assert.True(triangle.Pixel.B > triangle.Pixel.R && triangle.Pixel.B > triangle.Pixel.G));

        renderer.RenderNativePrimitiveFrame(primary, red, capabilities: capabilities);

        Assert.Equal(2, capture.Begins);
        Assert.Equal(2, capture.Ends);
        Rgba32 primaryPixel = Assert.Single(capture.Triangles).Pixel;
        Assert.True(primaryPixel.R > primaryPixel.G && primaryPixel.R > primaryPixel.B);
    }

    private static NativeBattlePreparedPrimitiveFrame TexturedFrame(int bucket)
    {
        const ushort page = 0x100;
        NativeBattleLogicalCommand triangle = new(new("triangle", 0, 0), 1, 0x24, [0x24808080, Point(10, 10), 0, Point(30, 10), (uint)page << 16, Point(10, 30), 0], 1, [], null)
        {
            OrderingBucket = bucket
        };
        NativeBattlePrimitiveDrawMode mode = new(page)
        {
            TextureWindowBits = 0,
            TextureSelection = new(64, 0, 0, 0, 256, 256, 1f / 256, 1f / 256, false, false) { UsesRetainedPixelWords = false }
        };
        return new([new(triangle, mode, 1)], [])
        {
            LastDescriptorPerspective = false,
            LastDepthState = NativeBattlePrimitiveDepthState.FromColdProcess(),
            LastColorState = NativeBattlePrimitiveColorState.FromColdProcess()
        };
    }

    private static uint Point(int x, int y)
    {
        return (uint)x | (uint)y << 16;
    }

    private static NativeBattleEffectTextureState Texture(ushort color)
    {
        return NativeBattleEffectTextureState.FromColdProcess().Upload45BD30(0, 0, 1, 1, [(byte)color, (byte)(color >> 8)]);
    }

    private sealed class Capture : ITriangleRenderer
    {
        public int Begins { get; private set; }
        public int Ends { get; private set; }
        public List<(float Depth, Rgba32 Pixel)> Triangles { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            Begins++;
            Triangles.Clear();
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Triangles.Add((a.Depth, material.Texture![0, 0]));
        }

        public void End()
        {
            Ends++;
        }
    }
}
