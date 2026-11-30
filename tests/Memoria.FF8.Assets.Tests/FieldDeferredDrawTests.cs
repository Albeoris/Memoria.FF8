using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Albeoris.Games.FF8.Imaging.Map;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class FieldDeferredDrawTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MixedDepthCommandsKeepStableTiesAndFailedFieldCannotLeakIntoMovie(bool allSameDepth)
    {
        FieldAssets field = CreateField();
        if (!allSameDepth)
        {
            field = field with { Background = [field.Background[0], field.Background[1] with { Z = 32 }] };
        }
        ActorVisual actor = CreateActor();
        PixelImage texture = CreateParticleTexture();
        NativeFieldParticleSprite[] particles = [CreateParticle()];
        Dictionary<int, int> states = [];
        Recorder recorder = new();
        FieldRenderer renderer = new(field, 320, 224, ModelTextureSampling.Nearest, nativeMovieViewport: true) { TriangleRenderer = recorder };

        renderer.Render(states, [actor], TimeSpan.Zero, fieldParticles: particles, fieldParticleTexture: texture);
        TriangleBlend[] expectedField = allSameDepth
            ? [TriangleBlend.HalfAdd, TriangleBlend.HalfAdd, TriangleBlend.Add, TriangleBlend.Add, TriangleBlend.Subtract, TriangleBlend.Subtract]
            : [TriangleBlend.Add, TriangleBlend.Add, TriangleBlend.Subtract, TriangleBlend.Subtract, TriangleBlend.HalfAdd, TriangleBlend.HalfAdd];
        Assert.Equal(expectedField, recorder.Materials.Where(material => !material.DepthWrite).Select(material => material.Blend));

        byte[] movie = new byte[320 * 224 * 4];
        renderer.RenderMovieFrame(movie, 320, 224, field.Camera, [actor], null);
        TriangleMaterial[] expectedMovie = recorder.Materials.ToArray();
        Assert.Equal(4, expectedMovie.Length);
        Assert.Equal(new[] { TriangleBlend.Replace, TriangleBlend.Replace, TriangleBlend.Add, TriangleBlend.Add }, expectedMovie.Select(material => material.Blend));

        // This rejects particle preparation after the background and actor commands were queued.
        Assert.Throws<NotSupportedException>(() => renderer.Render(states, [actor], TimeSpan.Zero, fieldParticles: particles));
        renderer.RenderMovieFrame(movie, 320, 224, field.Camera, [actor], null);
        Assert.Equal(expectedMovie, recorder.Materials);
    }

    private static FieldAssets CreateField()
    {
        ModelFace face = new([0, 1, 2, 3], [Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero], 0, true);
        FieldModel model = new("translucent-square", [new(-1, 0)], [new(new Vector3(0, -16, -16), 0), new(new Vector3(0, -16, 16), 0), new(new Vector3(0, 16, -16), 0), new(new Vector3(0, 16, 16), 0)], [face], [Solid(16, 16, new Rgba32(20, 40, 60))], [new([new(Vector3.Zero, [Vector3.Zero])])]);
        PixelImage ground = Solid(16, 16, new Rgba32(10, 20, 30));
        PixelImage blend = Solid(16, 16, new Rgba32(100, 120, 140, 128));
        BackgroundTile[] tiles =
        [
            new(0, 0, 1000, 255, 0, 0, MapBlendMode.None, false, true, ground),
            new(0, 0, 64, 255, 0, 0, MapBlendMode.Average, true, true, blend)
        ];
        FieldCamera camera = new(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(0, 0, 256), Vector2.Zero, 256);
        return new(0, "mixed-deferred-draws", [], [], tiles, camera, new FieldWalkmesh([]), [model]);
    }

    private static ActorVisual CreateActor()
    {
        return new(0, 0, 0, 0, 0, 192, 0, 0, true, PolygonColor: new Vector3(128), PrimitiveTransparencyEnabled: true);
    }

    private static NativeFieldParticleSprite CreateParticle()
    {
        return new(0, 0, 0, 0, 0, 0, 0, 4, 2, 0, 0, 16, 16, 2, 128, 128, 128, 0, false);
    }

    private static PixelImage CreateParticleTexture()
    {
        return Solid(256, 256, new Rgba32(8, 8, 8, 128));
    }

    private static PixelImage Solid(int width, int height, Rgba32 color)
    {
        return new PixelImage(width, height, Enumerable.Repeat(color, width * height).ToArray());
    }

    private sealed class Recorder : ITriangleRenderer
    {
        public List<TriangleMaterial> Materials { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            Materials.Clear();
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Materials.Add(material);
        }

        public void End()
        {
        }
    }
}
