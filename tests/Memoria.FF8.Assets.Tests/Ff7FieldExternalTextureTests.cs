using System.Buffers.Binary;
using System.IO.Hashing;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.Assets.Tests;

public sealed class Ff7FieldExternalTextureTests
{
    [Theory]
    [InlineData(@"field\test_2\TEST_2_00_00.DDS", true, false, false)]
    [InlineData("field/test_2/test_2_28_15_7ad.PNG", true, true, false)]
    [InlineData("field/test_2/test_3_19_00.dds", false, false, true)]
    [InlineData("field/test/test_29_01.dds", false, false, false)]
    [InlineData("field/test/test_00_01_11223344556677889.dds", false, false, false)]
    [InlineData("field/test/test_00_01_bad-frame.dds", false, false, false)]
    [InlineData("field/test/test_00_01.dds.bak", false, false, false)]
    [InlineData("field/test/../test_00_00.dds", false, false, false)]
    public void FieldTextureNamesUseTheOriginalPageAndOptionalFrame(string path, bool supported, bool animated, bool misplaced)
    {
        Assert.Equal(supported, Ff7Installation.SupportsReplacement(path));
        Assert.Equal(supported, Ff7Installation.IsFieldTexture(path));
        Assert.Equal(animated, Ff7Installation.IsAnimatedFieldTexture(path));
        Assert.Equal(misplaced, Ff7Installation.IsMisplacedFieldTexture(path));
    }

    [Fact]
    public void FieldArchiveTexturesKeepTheirIndependentAddresses()
    {
        Assert.True(Ff7Installation.SupportsReplacement("field/flevel.lgp/hand_1_01.dds"));
        Assert.False(Ff7Installation.IsFieldTexture("field/flevel.lgp/hand_1_01.dds"));
        Assert.True(Ff7Installation.SupportsReplacement("flevel/sibuki4_00.dds"));
        Assert.False(Ff7Installation.SupportsReplacement("flevel/sibuki4_01.dds"));
        Assert.False(Ff7Installation.SupportsReplacement("flevel/sibuki5_00.dds"));
    }

    [Fact]
    public void LivePaletteSelectsWholePageBeforeFallbackWithoutMovingTile()
    {
        byte[] source = Enumerable.Repeat((byte)1, 256 * 256).ToArray();
        source[^1] = 0;
        source[^2] = 2;
        byte[] bgra = new byte[source.Length * 4];
        for (int i = 0; i < source.Length - 2; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bgra.AsSpan(i * 4), 0xFF3900FF);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(bgra.AsSpan(bgra.Length - 8), 0xFF000000);
        ulong hash = XxHash3.HashToUInt64(bgra);
        int loads = 0;
        PcTextureImage Animated()
        {
            loads++;
            return new(1024, 1024, new uint[1024 * 1024]);
        }
        PcFieldTextureSet textures = new(new Dictionary<PcFieldTextureKey, Func<PcTextureImage>>
        {
            [new(15, 1, hash)] = Animated,
            [new(15, 1)] = () => new(512, 512, new uint[512 * 512]),
            [new(15, 0)] = () => throw new InvalidOperationException("The selected palette has its own static fallback.")
        });
        PcFieldTile tile = new(1, 0, 0, 0, 0, 0, 32, 48, 16, 16, 1, 0, 0, 0, 1, 1, 0, 15, 0, 0, 0, 0, ReadOnlyMemory<byte>.Empty);
        PcFieldCamera camera = new(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 0, new(0, 0, 1000), 0, 100);
        PcFieldBackground background = new(320, 240, [0, 0], [[], [tile]], [new(15, 0, 1, source)]);
        PcFieldPalettes palettes = new(0, 0, 3, [[0, 0, 0], [0, 0x7C07, 0]]);
        Ff7FieldResources field = new("test", null!, null!, null!, [camera], [], new("test", 0, 0, -160, -120, 160, 120, [], [], [], []), palettes, background) { ExternalTextures = textures };
        Ff7FieldRenderer renderer = new(field, new Dictionary<int, Ff7FieldModelResources>(), new(50, 32000));
        ushort[][] rows = palettes.CreateCachedBackgroundRows(background);
        Ff7FieldRenderFrame frame = new(0, Vector2.Zero, [], new ushort[256], PaletteRows: rows);
        Capture capture = new();
        renderer.Render(capture, 640, 480, frame);
        Assert.Equal(1, loads);
        Assert.Equal(TriangleBlend.Add, capture.Material.Blend);
        Assert.Equal(new Vector4(320, 240, 32, 32), capture.Vertex.TextureScreenRectangle);
        Assert.Equal(new Vector4(128, 192, 64, 64), capture.Vertex.TextureTexelRectangle);
        var image = capture.Material.Texture;
        rows[1][1] = 31;
        renderer.Render(capture, 640, 480, frame with { PaletteVersion = 1 });
        Assert.Equal(new Vector4(320, 240, 32, 32), capture.Vertex.TextureScreenRectangle);
        Assert.Equal(new Vector4(64, 96, 32, 32), capture.Vertex.TextureTexelRectangle);
        rows[1][1] = 0x7C07;
        renderer.Render(capture, 640, 480, frame with { PaletteVersion = 2 });
        Assert.Same(image, capture.Material.Texture);
        Assert.Equal(1, loads);
    }

    [Fact]
    public void InstalledArchiveSelectsPageZeroOnlyWhenRenderedAndPreservesOriginalForComparison()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources.");
        Ff7Installation original = Ff7Installation.Discover(root!);
        int loads = 0;
        const string path = "field/md1stin/md1stin_00_00.dds";
        Ff7Installation installed = original.WithReplacementSources(new Dictionary<string, Func<string>>
        {
            [path] = () => original.GetRequired(Ff7ResourceRole.Kernel).Path,
            ["field/test/test_01_00.dds"] = () => throw new InvalidOperationException("Unrelated field page was loaded.")
        }, decodeTexture: _ =>
        {
            loads++;
            return new(512, 512, new uint[512 * 512]);
        });
        Ff7FieldResources field = Ff7FieldResources.Load(installed, "md1stin");
        PcFieldTile tile = field.Background.Layers[0].First(tile => tile.EffectiveTextureId == 0 && tile.PaletteId != 0);
        Ff7FieldRenderer renderer = new(field with { Background = field.Background with { Layers = [[tile]] } }, new Dictionary<int, Ff7FieldModelResources>(), new(50, 32000));
        Assert.Equal(0, loads);
        Capture capture = new();
        renderer.Render(capture, 320, 240, new(0, Vector2.Zero, [], new ushort[256]));
        Assert.Equal(1, loads);
        Assert.Equal(new Vector4(tile.EffectiveSourceX * 2, tile.EffectiveSourceY * 2, 32, 32), capture.Vertex.TextureTexelRectangle);
        using Stream source = installed.OpenOriginal(path)!;
        byte[] bytes = new byte[source.Length];
        source.ReadExactly(bytes);
        PcTextureImage? baseline = Ff7Installation.ReadOriginalFieldTexture(path, bytes);
        Assert.NotNull(baseline);
        Assert.Equal(256, baseline.Width);
        Assert.Equal(256, baseline.Height);
        Assert.Equal(1, loads);
    }

    private sealed class Capture : ITriangleRenderer
    {
        public TriangleVertex Vertex { get; private set; }
        public TriangleMaterial Material { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Vertex = a;
            Material = material;
        }

        public void End()
        {
        }
    }
}
