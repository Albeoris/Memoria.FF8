using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7SnowboardPresentationTests
{
    [Fact]
    public void NativeGouraudTrianglePreservesIndependentVertexColors()
    {
        Capture renderer = Render(128, 128, 128);
        Assert.Equal(1, renderer.Triangles);
        Assert.Equal(new Vector4(1, 1, 1, 0), renderer.ClearColor);
        Assert.Equal(new Vector4(1, 0, 0, 1), renderer.Colors[0]);
        Assert.Equal(new Vector4(0, 0, 1, 1), renderer.Colors[1]);
        Assert.Equal(new Vector4(0, 1, 0, 1), renderer.Colors[2]);
    }

    [Fact]
    public void NearPlaneClipsCrossingTriangleWithoutDiscardingVisiblePart()
    {
        Assert.Equal(2, Render(32, 128, 128).Triangles);
        Assert.Equal(0, Render(32, 32, 32).Triangles);
    }

    [Fact]
    public void InvalidPrimitiveStillEndsTheRenderer()
    {
        Capture renderer = new();
        Assert.Throws<InvalidDataException>(() => Render(128, 128, 128, 4, renderer));
        Assert.True(renderer.Ended);
    }

    [Fact]
    public void NativeUpwardGroundFacesTheCamera()
    {
        Assert.Equal(1, Render(0, 0, 0, nativeGround: true).Triangles);
    }

    [Fact]
    public void OriginalFirstDrawUsesTheActiveRuntimeResourcesAndMatchesAnIndependentLoad()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? fixture = Environment.GetEnvironmentVariable("MEMORIA_FF7_SNOWBOARD_MODULE_SAVE");
        Assert.SkipUnless(Directory.Exists(directory) && File.Exists(fixture), "Select installed FFVII resources and its original snowboard departure.");
        Ff7Installation installation = Ff7Installation.Discover(directory!);
        using FileStream source = File.OpenRead(fixture!);
        Ff7SessionSave saved = CombinedSessionCodec.Read(source).Ff7!;
        using Ff7Session session = Ff7Session.Restore(installation, saved);
        session.AdvanceTick(advanceClock: false);
        Ff7SnowboardRuntime snowboard = Assert.IsType<Ff7SnowboardRuntime>(session.Snowboard);

        Ff7SnowboardPresentation presentation = Ff7SnowboardPresentation.ForAssets(null, installation, snowboard.Resources);
        Assert.Same(snowboard.Resources, presentation.Assets);
        Assert.Same(presentation, Ff7SnowboardPresentation.ForAssets(presentation, installation, snowboard.Resources));
        Ff7SnowboardAssets separatelyLoaded = Ff7SnowboardResources.LoadStory(installation);
        Ff7SnowboardPresentation next = Ff7SnowboardPresentation.ForAssets(presentation, installation, separatelyLoaded);
        Assert.NotSame(presentation, next);
        Assert.Same(separatelyLoaded, next.Assets);

        Capture existing = new();
        Capture independent = new();
        presentation.Render(existing, snowboard.Frame, 640, 480);
        next.Render(independent, snowboard.Frame, 640, 480);
        Assert.True(existing.Ended);
        Assert.True(independent.Ended);
        Assert.NotEmpty(existing.Draws);
        Assert.Equal(independent.ClearColor, existing.ClearColor);
        Assert.Equal(independent.Draws, existing.Draws);
    }

    private static Capture Render(short firstZ, short secondZ, short thirdZ, int kind = 0, Capture? renderer = null, bool nativeGround = false)
    {
        byte[] bytes = new byte[88];
        UInt(0, 0x41);
        UInt(8, 1);
        UInt(12, 28);
        UInt(16, 3);
        UInt(28, 52);
        UInt(32, 1);
        Vertex(40, -32, -32, firstZ);
        Vertex(48, 32, -32, secondZ);
        Vertex(56, -32, 32, thirdZ);
        Matrix4x4 view = Matrix4x4.Identity;
        if (nativeGround)
        {
            Vertex(40, 2250, -364, 0);
            Vertex(48, 1781, -121, -254);
            Vertex(56, 1671, -130, 0);
            view = Ff7SnowboardCamera.CreateView(new Vector3(1900, -200, -128) * 4096, Vector3.Zero, new(0, 256, 1024), 0, 2048, 0, 0);
        }
        bytes[64] = 6;
        bytes[65] = 5;
        bytes[67] = 0x30;
        UInt(68, 0x000000FF);
        UInt(72, 0x0000FF00);
        UInt(76, 0x00FF0000);
        UInt(80, 0x00010000);
        UInt(84, 2);
        Ff7SnowboardAssets assets = new(PcSnowboardModel.Read(bytes), new Dictionary<string, PcTexture>());
        Ff7SnowboardPresentation presentation = new(assets, Array.Empty<Ff7SnowboardTextureBinding>());
        Ff7SnowboardFrame frame = new(0, Ff7SnowboardPhase.Playing, Vector3.Zero, view, Ff7SnowboardCamera.CreateProjection(640, 480), [new(0, Matrix4x4.Identity) { NativePrimitiveKind = kind }], 0, 0, 0, 0);
        renderer ??= new();
        presentation.Render(renderer, frame, 640, 480);
        return renderer;

        void UInt(int offset, uint value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
        }

        void Vertex(int offset, short x, short y, short z)
        {
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(offset), x);
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(offset + 2), y);
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(offset + 4), z);
        }
    }

    private sealed class Capture : ITriangleRenderer
    {
        internal int Triangles { get; private set; }
        internal bool Ended { get; private set; }
        internal Vector4 ClearColor { get; private set; }
        internal List<Vector4> Colors { get; } = [];
        internal List<(TriangleVertex A, TriangleVertex B, TriangleVertex C, TriangleMaterial Material, string? Texture)> Draws { get; } = [];
        private readonly Dictionary<Albeoris.Games.FF8.Imaging.PixelImage, string> textureHashes = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            ClearColor = clearColor;
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Triangles++;
            Colors.AddRange([a.Color, b.Color, c.Color]);
            string? texture = null;
            if (material.Texture is { } image && !textureHashes.TryGetValue(image, out texture))
            {
                var pixels = System.Runtime.InteropServices.MemoryMarshal.AsBytes(image.Pixels.AsSpan());
                texture = $"{image.Width}×{image.Height}:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels))}";
                textureHashes.Add(image, texture);
            }
            Draws.Add((a, b, c, material with { Texture = null }, texture));
            Assert.InRange(a.Depth, 0, 1);
            Assert.InRange(b.Depth, 0, 1);
            Assert.InRange(c.Depth, 0, 1);
        }

        public void End()
        {
            Ended = true;
        }
    }
}
