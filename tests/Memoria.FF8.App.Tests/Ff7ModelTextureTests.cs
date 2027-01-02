using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7ModelTextureTests
{
    [Fact]
    public void One_texture_bound_to_two_actor_slots_keeps_both_palette_windows()
    {
        PcTexture texture = Indexed();
        Ff7ModelTextureCache cache = new();
        ImmutableDictionary<int, uint> palette = ImmutableDictionary<int, uint>.Empty.Add(0, 0x80FF0000).Add(16, 0xFF00FF00);
        PixelImage red = cache.Get(texture, 0, palette);
        PixelImage green = cache.Get(texture, 1, palette);

        Assert.Equal(new Rgba32(255, 0, 0, 128), red.Pixels[0]);
        Assert.Equal(new Rgba32(0, 255, 0, 255), green.Pixels[0]);
        Assert.NotSame(red, green);
        Assert.Same(red, cache.Get(texture, 0, palette.Add(200, 1)));
        Assert.Same(green, cache.Get(texture, 1, palette.SetItem(0, 0xFFFFFFFF)));
    }

    [Fact]
    public void Alternating_actors_reuse_warmed_variants_and_old_variants_are_evicted()
    {
        PcTexture texture = Indexed();
        Ff7ModelTextureCache cache = new();
        ImmutableDictionary<int, uint> first = ImmutableDictionary<int, uint>.Empty.Add(0, 0xFF111111);
        ImmutableDictionary<int, uint> second = first.SetItem(0, 0xFF222222);
        PixelImage firstImage = cache.Get(texture, 0, first);
        PixelImage secondImage = cache.Get(texture, 0, second);
        for (int i = 0; i < 120; i++)
        {
            bool isFirst = i % 2 == 0;
            Assert.Same(isFirst ? firstImage : secondImage, cache.Get(texture, 0, isFirst ? first : second));
        }

        for (uint i = 0; i < Ff7ModelTextureCache.MaximumAnimatedVariantsPerTexture; i++)
        {
            cache.Get(texture, 0, first.SetItem(0, 0xFF000000 + i));
            Assert.Same(secondImage, cache.Get(texture, 0, second));
        }
        Assert.NotSame(firstImage, cache.Get(texture, 0, first));
        Assert.Same(secondImage, cache.Get(texture, 0, second));
    }

    [Fact]
    public void Color_key_and_selected_palette_keep_independent_images_and_native_errors()
    {
        PcTexture indexed = Indexed();
        Ff7ModelTextureCache cache = new();
        ImmutableDictionary<int, uint> palette = ImmutableDictionary<int, uint>.Empty.Add(0, 0x80FF0000);
        PixelImage keyed = cache.Get(indexed, 0, palette, useColorKey: true);
        PixelImage plain = cache.Get(indexed, 0, palette);
        Assert.Equal(default, keyed.Pixels[0]);
        Assert.Equal(new Rgba32(255, 0, 0, 128), plain.Pixels[0]);
        Assert.Equal(new Rgba32(17, 34, 51, 127), keyed.Pixels[1]);
        Assert.Same(keyed, cache.Get(indexed, 0, palette, useColorKey: true));

        PcTexture direct = new(1, 1, 4, [], new byte[] { 17, 34, 51, 68 }, indexed.Header);
        Rgba32 directPixel = new(51, 34, 17, 68);
        Assert.Equal(directPixel, Ff7TextureDecoder.Decode(direct, useColorKey: true).Pixels[0]);
        Assert.Equal(directPixel, Ff7FieldRenderer.DecodeTexture(direct, useColorKey: true).Pixels[0]);
        Assert.Equal("FFVII battle palette animation requires the original indexed texture profile.", Assert.Throws<NotSupportedException>(() => cache.Get(direct, 0, palette)).Message);
        Assert.Equal("FF7 indexed texture has an unsupported selected-palette or index-width contract.", Assert.Throws<NotSupportedException>(() => Ff7TextureDecoder.Decode(indexed, paletteOverride: 1)).Message);
        Assert.Equal("FF7 TEX per-palette color keys require their original selected-palette contract.", Assert.Throws<NotSupportedException>(() => Ff7TextureDecoder.Decode(indexed with { Header = Header(paletteColorKey: 1) })).Message);
    }

    [Fact]
    public void Billboard_clut_selection_keeps_colors_alpha_and_image_identity()
    {
        uint[] first = [0x80FF0000, .. new uint[15]];
        uint[] second = [0xFF00FF00, .. new uint[15]];
        PcTexture texture = new(1, 1, 1, [first, second], new byte[] { 0 }, Header());
        BattleBillboardQuad quad = new(0, 0, 0, 0, 0, 0, 0, 0, 1, 1);
        Ff7BattleBillboardRenderer billboard = new([[quad], [quad with { Clut = 64 }]], [texture], _ => 0);
        Capture capture = new();
        billboard.Draw(capture, 0, new(0, 0, 500), 320, 240, 256);
        billboard.Draw(capture, 1, new(0, 0, 500), 320, 240, 256);
        billboard.Draw(capture, 0, new(0, 0, 500), 320, 240, 256);
        Assert.Equal(6, capture.Images.Count);
        Assert.Equal(new Rgba32(255, 0, 0, 128), capture.Images[0].Pixels[0]);
        Assert.Equal(new Rgba32(0, 255, 0, 255), capture.Images[2].Pixels[0]);
        Assert.Same(capture.Images[0], capture.Images[4]);
    }

    [Fact]
    public void BillboardClutOutsideTheBoundPageSelectsTheFirstPalette()
    {
        byte[] header = Header();
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0xE0), 480);
        uint[] first = [0xFFFF0000, .. new uint[15]];
        uint[] second = [0xFF00FF00, .. new uint[15]];
        PcTexture texture = new(1, 1, 1, [first, second], new byte[] { 0 }, header);
        BattleBillboardQuad quad = new(0, 0, 0, 0, 0, 0, 0, 480 << 6, 1, 1);
        Ff7BattleBillboardRenderer billboard = new([[quad, quad with { Clut = 479 << 6 }, quad with { Clut = 481 << 6 }, quad with { Clut = 482 << 6 }, quad with { Clut = 0x7A07 }]], [texture], _ => 0);
        Capture capture = new();
        billboard.Draw(capture, 0, new(0, 0, 500), 320, 240, 256);
        Assert.Equal(10, capture.Images.Count);
        Assert.Same(capture.Images[0], capture.Images[2]);
        Assert.NotSame(capture.Images[0], capture.Images[4]);
        Assert.Same(capture.Images[0], capture.Images[6]);
        Assert.Same(capture.Images[0], capture.Images[8]);
        Assert.Throws<InvalidDataException>(() => new Ff7BattleBillboardRenderer([[quad]], [texture], _ => 0, paletteOverride: 2));
    }

    [Fact]
    public void BillboardEmptyFramesPreserveVisibleQuads()
    {
        BattleBillboardQuad empty = new(0, 0, 0, 0, 1, 0, 0, 0, 0, 0);
        BattleBillboardQuad visible = empty with { U = 0, Width = 2, Height = 1 };
        BattleBillboardQuad row = visible with { Height = 0 };
        BattleBillboardQuad column = empty with { Height = 1 };
        Ff7BattleBillboardRenderer billboard = new([[empty, row, column], [row, row, visible, visible, visible, empty]], [Indexed()], _ => 0);
        Capture capture = new();
        billboard.Draw(capture, 0, new(0, 0, 500), 320, 240, 256);
        Assert.Empty(capture.Images);
        billboard.Draw(capture, 1, new(0, 0, 500), 320, 240, 256);
        Assert.Equal(6, capture.Images.Count);
        Assert.Throws<InvalidDataException>(() => new Ff7BattleBillboardRenderer([[row with { U = 1 }]], [Indexed()], _ => 0));
        Assert.Throws<InvalidDataException>(() => new Ff7BattleBillboardRenderer([[column with { Height = 2 }]], [Indexed()], _ => 0));
        Assert.Throws<InvalidDataException>(() => new Ff7BattleBillboardRenderer([[visible with { U = 1 }]], [Indexed()], _ => 0));
        Assert.Throws<InvalidDataException>(() => new Ff7BattleBillboardRenderer([[empty with { U = 3 }]], [Indexed()], _ => 0));
    }

    [Fact]
    public void WarmBillboardDrawsDoNotAllocate()
    {
        BattleBillboardQuad quad = new(0, 0, 0, 0, 0, 0, 0, 0, 2, 1);
        Ff7BattleBillboardRenderer billboard = new([[quad, quad]], [Indexed()], _ => 0);
        Capture capture = new();
        billboard.Draw(capture, 0, new(0, 0, 500), 320, 240, 256);
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 4096; frame++)
        {
            capture.Vertices.Clear();
            capture.Images.Clear();
            billboard.Draw(capture, 0, new(0, 0, 500), 320, 240, 256);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(0, allocated);
        Assert.Equal(12, capture.Vertices.Count);
    }

    [Fact]
    public void LargerBillboardImageKeepsTheOriginalTextureCoordinates()
    {
        PcTexture texture = Indexed();
        PcTexture modded = texture with { ExternalImage = palette => palette == 0 ? new PcTextureImage(8, 4, new uint[32]) : null };
        BattleBillboardQuad quad = new(0, 0, 0, 0, 0, 0, 0, 0, 2, 1);
        Capture original = new();
        Capture selected = new();
        new Ff7BattleBillboardRenderer([[quad]], [texture], _ => 0).Draw(original, 0, new(0, 0, 500), 320, 240, 256);
        new Ff7BattleBillboardRenderer([[quad]], [modded], _ => 0).Draw(selected, 0, new(0, 0, 500), 320, 240, 256);
        Assert.Equal(8, selected.Images[0].Width);
        Assert.Equal(original.Vertices, selected.Vertices);
    }

    private static PcTexture Indexed()
    {
        uint[] colors = [0xFF010203, 0x7F112233, .. new uint[14]];
        return new PcTexture(2, 1, 1, [colors], new byte[] { 0, 1 }, Header());
    }

    private static byte[] Header(uint paletteColorKey = 0)
    {
        byte[] header = new byte[0xEC];
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0x4C), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0x50), 8);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0xBC), paletteColorKey);
        return header;
    }

    private sealed class Capture : ITriangleRenderer
    {
        public List<PixelImage> Images { get; } = [];
        public List<TriangleVertex> Vertices { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Images.Add(material.Texture ?? throw new InvalidOperationException("Billboard has no texture."));
            Vertices.Add(a);
            Vertices.Add(b);
            Vertices.Add(c);
        }

        public void End()
        {
        }
    }
}
