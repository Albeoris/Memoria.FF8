using System.Buffers.Binary;
using System.Collections.Immutable;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class NativeFieldRegisteredTextureReaderTests
{
    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)1)]
    [InlineData((byte)2)]
    public void Reuses_only_unchanged_texel_and_sampled_palette_words(byte mode)
    {
        NativeFieldRegisteredTextureReader reader = new();
        NativeFieldRegisteredTexture texture = new(mode, 0, 0, 1, 1, 0, 1, 0, 64);
        NativeBattleEffectTextureState first = State(mode);
        PixelImage image = reader.Read(texture, first);
        Assert.Same(image, reader.Read(texture, first));
        NativeBattleEffectTextureState unrelated = State(mode, unrelated: true);
        Assert.Same(image, reader.Read(texture, unrelated));
        PixelImage changed = reader.Read(texture, State(mode, changeTexels: true));
        Assert.NotSame(image, changed);
        Assert.NotEqual(image[0, 0], changed[0, 0]);
        Assert.Equal(Rgba32.FromPsxBgr555(31), image[0, 0]);
        Assert.Equal(image.Pixels, reader.Read(texture, first).Pixels);
    }

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)1)]
    public void A_sampled_palette_write_invalidates_the_decoded_image(byte mode)
    {
        NativeFieldRegisteredTextureReader reader = new();
        NativeFieldRegisteredTexture texture = new(mode, 0, 0, 1, 1, 0, 1, 0, 64);
        PixelImage before = reader.Read(texture, State(mode));
        PixelImage after = reader.Read(texture, State(mode, changePalette: true));
        Assert.NotSame(before, after);
        Assert.NotEqual(before[0, 0], after[0, 0]);
        Assert.Equal(Rgba32.FromPsxBgr555(31), before[0, 0]);
    }

    [Fact]
    public void Unused_direct_color_palette_coordinates_are_not_read()
    {
        NativeFieldRegisteredTextureReader reader = new();
        NativeFieldRegisteredTexture texture = new(2, 0, 0, 1, 1, -1, -1, 0, 0);
        PixelImage before = reader.Read(texture, State(2));
        Assert.Same(before, reader.Read(texture, State(2, changePalette: true)));
    }

    [Fact]
    public void An_indexed_palette_can_end_at_the_right_edge_when_only_valid_indices_are_sampled()
    {
        NativeFieldRegisteredTextureReader reader = new();
        NativeFieldRegisteredTexture texture = new(0, 0, 0, 1, 1, 1023, 10, 0, 0);
        NativeBattleEffectTextureState first = NativeBattleEffectTextureState.FromColdProcess() with { VramRegions = [new(0, [0, 0]), new(2 * (10 * 1024 + 1023), [31, 0])] };
        PixelImage image = reader.Read(texture, first);
        Assert.Equal(Rgba32.FromPsxBgr555(31), image[0, 0]);
        NativeBattleEffectTextureState nextRowWrite = first with { VramRegions = [new(0, [0, 0]), new(2 * (10 * 1024 + 1023), [31, 0, 7, 0])] };
        Assert.Same(image, reader.Read(texture, nextRowWrite));
    }

    [Fact]
    public void Dependencies_follow_each_texture_row_and_re_registration_descriptor()
    {
        NativeFieldRegisteredTextureReader reader = new();
        NativeFieldRegisteredTexture texture = new(2, 1023, 0, 1, 2, 0, 0, 0, 0);
        NativeBattleEffectTextureState first = NativeBattleEffectTextureState.FromColdProcess() with { VramRegions = [new(2046, [31, 0]), new(4094, [0xE0, 3])] };
        PixelImage image = reader.Read(texture, first);
        Assert.Equal(Rgba32.FromPsxBgr555(31), image[0, 0]);
        Assert.Equal(Rgba32.FromPsxBgr555(0x3E0), image[0, 1]);
        NativeBattleEffectTextureState nextRowWrite = first with { VramRegions = [new(2046, [31, 0, 7, 0]), new(4094, [0xE0, 3])] };
        Assert.Same(image, reader.Read(texture, nextRowWrite));
        PixelImage registeredElsewhere = reader.Read(texture with { X = 0, Y = 1, Height = 1 }, nextRowWrite);
        Assert.NotSame(image, registeredElsewhere);
        Assert.Equal(Rgba32.FromPsxBgr555(7), registeredElsewhere[0, 0]);
        Assert.Throws<InvalidDataException>(() => reader.Read(texture with { WidthWords = 2 }, first));
    }

    [Fact]
    public void Live_publications_keep_the_allocation_but_invalidate_changed_words_without_mutating_history()
    {
        NativeFieldRegisteredTextureReader reader = new();
        NativeFieldRegisteredTexture texture = new(0, 0, 0, 1, 1, 0, 1, 0, 64);
        NativeBattleEffectTextureState original = State(0);
        PixelImage held = reader.Read(texture, original);
        NativeBattleEffectTextureState unusedPaletteWrite = original.PublishVramSpan(2052, [0, 0x7C]);
        Assert.Same(original.VramCaptureIdentity, unusedPaletteWrite.VramCaptureIdentity);
        Assert.Same(held, reader.Read(texture, unusedPaletteWrite));
        NativeBattleEffectTextureState texelWrite = unusedPaletteWrite.PublishVramSpan(0, [0x22, 0x22]);
        PixelImage changed = reader.Read(texture, texelWrite);
        Assert.NotSame(held, changed);
        Assert.Equal(Rgba32.FromPsxBgr555(0x7C00), changed[0, 0]);
        NativeBattleEffectTextureState sampledPaletteWrite = texelWrite.PublishVramSpan(2052, [0xE0, 3]);
        PixelImage recolored = reader.Read(texture, sampledPaletteWrite);
        Assert.NotSame(changed, recolored);
        Assert.Equal(Rgba32.FromPsxBgr555(0x3E0), recolored[0, 0]);
        Assert.Equal(Rgba32.FromPsxBgr555(31), held[0, 0]);
        Assert.Equal(Rgba32.FromPsxBgr555(0x7C00), changed[0, 0]);
        Assert.Equal(held.Pixels, reader.Read(texture, original).Pixels);
    }

    private static NativeBattleEffectTextureState State(byte mode, bool changeTexels = false, bool changePalette = false, bool unrelated = false)
    {
        ushort word = mode switch { 0 => changeTexels ? (ushort)0x2222 : (ushort)0x1111, 1 => changeTexels ? (ushort)0x0202 : (ushort)0x0101, _ => changeTexels ? (ushort)0x3E0 : (ushort)31 };
        byte[] palette = new byte[512];
        BinaryPrimitives.WriteUInt16LittleEndian(palette.AsSpan(2), changePalette ? (ushort)0x7C00 : (ushort)31);
        BinaryPrimitives.WriteUInt16LittleEndian(palette.AsSpan(4), 0x3E0);
        ImmutableArray<NativeBattleEffectMemoryRegion> regions = [new(0, [(byte)word, (byte)(word >> 8)]), new(2048, palette.ToImmutableArray())];
        if (unrelated)
        {
            regions = regions.Insert(1, new(40, [9, 0]));
        }
        return NativeBattleEffectTextureState.FromColdProcess() with { VramRegions = regions };
    }
}
