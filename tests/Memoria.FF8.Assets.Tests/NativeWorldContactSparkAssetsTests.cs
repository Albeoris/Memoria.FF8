using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeWorldContactSparkAssetsTests
{
    [Fact]
    public void OriginalContactSparkRecordUsesItsAnimatedSpriteAndFixedLifetime()
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        NativeWorldForestEffect effect = assets.ForestTables.GetEffect(21);
        Assert.Equal((21, 5120, 12, 4, 3, 64), ((int)effect.Type, (int)effect.Shrink, (int)effect.Lifetime, (int)effect.Frames, (int)effect.FrameDuration, (int)effect.HalfSize));
        Assert.Equal((864, 160, 912, 225, 32, 32, 4, 1), ((int)effect.TextureX, (int)effect.TextureY, (int)effect.PaletteX, (int)effect.PaletteY, (int)effect.Width, (int)effect.Height, (int)effect.DrawMode, (int)effect.BlendMode));
        for (int frame = 0; frame < 4; frame++)
        {
            var image = assets.GetForestTexture(21, frame);
            Assert.Equal((32, 32), (image.Width, image.Height));
            Assert.Contains(image.Pixels, pixel => pixel.A != 0);
        }
    }

    [Fact]
    public void NativeVerticalSparkPlaneReachesTheAdditiveTriangleConsumer()
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        var firstTexture = assets.GetForestTexture(21, 0);
        var secondTexture = assets.GetForestTexture(21, 1);
        CaptureTriangles capture = new(firstTexture, secondTexture);
        WorldTerrainRenderer renderer = new(assets, 320, 224) { TriangleRenderer = capture };
        Vector3 position = new(18381, 4000, -68272);
        NativeWorldFootCameraState words = new(18381, -68272, -4000, 18381, -68272, -4256, 0, -112, -341, -7168);
        WorldCamera camera = WorldCamera.Foot(0, 4096) with { ParticleProjection = NativeWorldPathProjectionCertificate.CreateFoot(words) };
        NativeWorldForestParticle spark = new(0, 21, 18381, -4300, 68272, 0, 0, 4096, 0, 12, true) { Motion = new(0, 0, 0, 0) };
        NativeWorldForestState forest = NativeWorldForestState.Create(0, 0) with { Particles = [spark, spark with { Slot = 63, Age = 3 }] };

        renderer.Render(position, 0, 0, 0, camera, avatarVisible: false, forest: forest);

        Assert.Equal(8, capture.Materials.Count);
        Assert.Equal(new[] { secondTexture, secondTexture, firstTexture, firstTexture, secondTexture, secondTexture, firstTexture, firstTexture }, capture.Materials.Select(material => material.Texture));
        Assert.All(capture.Materials.Take(4), material => Assert.Equal(TriangleBlend.Replace, material.Blend));
        Assert.All(capture.Materials.Skip(4), material => Assert.Equal(TriangleBlend.Add, material.Blend));
        Assert.All(capture.Materials, material => Assert.Equal((32, 32), (material.Texture!.Width, material.Texture.Height)));
        Assert.True(capture.Vertices.Max(vertex => vertex.Position.Y) > capture.Vertices.Min(vertex => vertex.Position.Y));
        Assert.Throws<InvalidDataException>(() => (forest with { Particles = [spark, spark] }).Validate());
    }

    [Fact]
    public void OriginalProjectionProducesTheSameDetachedAndAllocationFreeQuads()
    {
        NativeWorldPathProjectionCertificate projection = NativeWorldPathProjectionCertificate.CreateFoot(new NativeWorldFootCameraState(18381, -68272, -4000, 18381, -68272, -4256, 0, -112, -341, -7168));
        Span<short> view = stackalloc short[9];
        Span<short> rotation = stackalloc short[9];
        Assert.True(projection.TryWriteViewRotation(view));
        Assert.Equal(projection.ViewRotation, view.ToArray());
        NativeWorldParticleMath.WriteRotation(-112, 256, 600, rotation);
        Assert.Equal(NativeWorldParticleMath.Rotation(-112, 256, 600), rotation.ToArray());
        Vector3 anchor = new(128, 256, 400);
        Vector3 translation = new(0, 0, 4000);
        for (byte mode = 0; mode < 5; mode++)
        {
            var retained = NativeWorldParticleMath.ProjectQuad(view.ToArray(), translation, anchor, rotation.ToArray(), 32, mode, 1024);
            NativeWorldParticleQuad inline = NativeWorldParticleMath.ProjectQuad(view, translation, anchor, rotation, 32, mode, 1024);
            ReadOnlySpan<(int X, int Y, int Depth)> quad = inline;
            Assert.Equal(retained, quad.ToArray());
        }
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 256; index++)
        {
            projection.TryWriteViewRotation(view);
            NativeWorldParticleMath.WriteRotation((short)index, 256, 600, rotation);
            NativeWorldParticleMath.ProjectQuad(view, translation, anchor, rotation, 32, (byte)(index % 5), 1024);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(0, allocated);
    }

    private sealed class CaptureTriangles(PixelImage first, PixelImage second) : ITriangleRenderer
    {
        public List<TriangleMaterial> Materials { get; } = [];
        public List<TriangleVertex> Vertices { get; } = [];
        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }
        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            if (ReferenceEquals(material.Texture, first) || ReferenceEquals(material.Texture, second))
            {
                Materials.Add(material);
                Vertices.AddRange([a, b, c]);
            }
        }
        public void End()
        {
        }
    }
}
