using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Color = Microsoft.Xna.Framework.Color;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class GpuBattleVertexStreamTests
{
    [Theory]
    [InlineData(false, 60)]
    [InlineData(true, 116)]
    public void Battle_stream_preserves_pixels_and_draw_order_with_screen_and_atlas_vertices(bool atlas, int stride)
    {
#if MEMORIA_NATIVE
        Assert.Skip("The offscreen WindowsDX test device is unavailable on the Native host.");
#endif
        using GpuTestDevice device = new();
        using GpuTriangleRenderer original = new(device.Device);
        using GpuTriangleRenderer battle = GpuTriangleRenderer.CreateBattleRenderer(device.Device);
        PixelImage first = new(2, 2);
        PixelImage second = new(2, 2);
        Array.Fill(first.Pixels, new Rgba32(224, 120, 35, 255));
        Array.Fill(second.Pixels, new Rgba32(42, 168, 231, 255));
        TriangleMaterial texture = new(first, Sampler: TriangleSampler.PointClamp) { ColorGrade = new SceneColorGrade { LinearTint = new(0.85f, 0.9f, 1.1f) } };
        TriangleMaterial overlay = texture with { Texture = second, Blend = TriangleBlend.Alpha, DepthWrite = false };
        (Color[] Pixels, long Bytes, GpuTriangleBatchMetrics Batches) expected = Render(original);
        (Color[] Pixels, long Bytes, GpuTriangleBatchMetrics Batches) actual = Render(battle);
        Assert.Equal(expected.Pixels, actual.Pixels);
        Assert.Equal(expected.Batches, actual.Batches);
        Assert.Equal(8 * 116, expected.Bytes);
        Assert.Equal(8 * stride, actual.Bytes);
        Assert.NotEqual(expected.Pixels[0], expected.Pixels[20 * 48 + 20]);
        Assert.NotEqual(expected.Pixels[10 * 48 + 10], expected.Pixels[20 * 48 + 20]);
        // A later stream can go back to screen vertices even after an atlas forced an extended upload.
        if (atlas)
        {
            atlas = false;
            Assert.Equal(8 * 60, Render(battle).Bytes);
        }

        (Color[] Pixels, long Bytes, GpuTriangleBatchMetrics Batches) Render(GpuTriangleRenderer renderer)
        {
            BattleRenderTraceTiming trace = new();
            renderer.BattleTrace = trace;
            renderer.ObserveTriangleBatches = true;
            GpuTriangleBatchMetrics before = renderer.TriangleBatchMetrics;
            renderer.Begin(48, 48, new Vector4(0, 0, 0, 1));
            TriangleVertex a = new(new(2, 2), 0.7f, 0.5f, Vector2.Zero, Vector4.One);
            TriangleVertex b = new(new(46, 2), 0.7f, 1.0f, Vector2.UnitX, Vector4.One);
            TriangleVertex c = new(new(2, 46), 0.7f, 0.8f, Vector2.UnitY, Vector4.One);
            renderer.Draw(a, b, c, texture);
            TriangleVertex d = new(new(15.25f, 15.25f), 0.4f, 0.4f, Vector2.Zero, new(1, 1, 1, 0.65f));
            TriangleVertex e = d with { Position = new(42, 15.25f), Uv = Vector2.UnitX };
            TriangleVertex f = d with { Position = new(15.25f, 42), Uv = Vector2.UnitY };
            if (atlas)
            {
                Vector4 screen = new(15.25f, 15.25f, 26.75f, 26.75f);
                Vector4 source = new(0, 0, 2, 2);
                d = d with { TextureScreenRectangle = screen, TextureTexelRectangle = source };
                e = e with { TextureScreenRectangle = screen, TextureTexelRectangle = source };
                f = f with { TextureScreenRectangle = screen, TextureTexelRectangle = source };
            }
            renderer.Draw(d, e, f, overlay);
            renderer.DrawLine(a with { Position = new(0, 47) }, b with { Position = new(47, 47) }, new(null));
            renderer.End();
            return (GpuTestDevice.Read(renderer.Target), trace.Frame.VertexUploadBytes, renderer.TriangleBatchMetrics.Since(before));
        }
    }
}
