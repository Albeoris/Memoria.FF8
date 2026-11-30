using System.Buffers.Binary;
using System.Collections.Immutable;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class BattleActorTexturePageTests
{
    [Fact]
    public void PcAndNativePagesReuseUnchangedWordsAndInvalidatePixelAndPaletteWrites()
    {
        const ushort clut = 480 << 6;
        const ushort otherClut = clut | 1;
        NativeBattleEffectTextureState state = WriteWord(NativeBattleEffectTextureState.FromColdProcess(), 0, 480, 0x801F);
        state = WriteWord(state, 1, 480, 0x03E0);
        state = WriteWord(state, 16, 480, 0x7C00);
        PixelImage normal = BattleActorTexturePages.GetPc(state, 0, clut);
        PixelImage alternate = BattleActorTexturePages.GetPc(state, 0, clut, alternatePaletteShift: 0);
        PixelImage native = BattleActorTexturePages.GetNative(state, 0, clut);
        PixelImage another = BattleActorTexturePages.GetPc(state, 2, otherClut);
        Assert.Equal(NativeBattleEffectTextureReader.DecodePcRegion(state, 0, clut, 0, 0, 256, 256)[0, 0], normal[0, 0]);
        Assert.Equal(NativeBattleEffectTextureReader.DecodePcRegion(state, 0, clut, 0, 0, 256, 256, alternatePaletteShift: 0)[0, 0], alternate[0, 0]);
        Assert.Equal(NativeBattleEffectTextureReader.DecodeRegion(state, 0, clut, 0, 0, 256, 256)[0, 0], native[0, 0]);
        Assert.NotSame(normal, native);
        Assert.NotSame(normal, alternate);
        Assert.Same(normal, BattleActorTexturePages.GetPc(state with { }, 0, clut));

        NativeBattleEffectTextureState outOfView = WriteWord(state, 80, 0, 1);
        Assert.Same(normal, BattleActorTexturePages.GetPc(outOfView, 0, clut));
        Assert.Same(native, BattleActorTexturePages.GetNative(outOfView, 0, clut));
        Assert.Same(another, BattleActorTexturePages.GetPc(outOfView, 2, otherClut));

        NativeBattleEffectTextureState pixelsChanged = WriteWord(outOfView, 0, 0, 1);
        PixelImage changed = BattleActorTexturePages.GetPc(pixelsChanged, 0, clut);
        Assert.NotSame(normal, changed);
        Assert.NotEqual(normal[0, 0], changed[0, 0]);
        Assert.NotSame(native, BattleActorTexturePages.GetNative(pixelsChanged, 0, clut));
        Assert.Same(another, BattleActorTexturePages.GetPc(pixelsChanged, 2, otherClut));
        Assert.Equal(normal[0, 0], BattleActorTexturePages.GetPc(state, 0, clut)[0, 0]);

        NativeBattleEffectTextureState paletteChanged = WriteWord(pixelsChanged, 1, 480, 0x7FFF);
        PixelImage recolored = BattleActorTexturePages.GetPc(paletteChanged, 0, clut);
        Assert.NotEqual(changed[0, 0], recolored[0, 0]);
        Assert.Same(another, BattleActorTexturePages.GetPc(paletteChanged, 2, otherClut));
        Assert.Same(recolored, BattleActorTexturePages.GetPc(WriteWord(paletteChanged, 1, 480, 0x7FFF), 0, clut));
    }

    [Fact]
    public void PcDirectFormatsStaySeparateAndRequireAnExplicitFormat()
    {
        const ushort direct = 0x100;
        NativeBattleEffectTextureState state = WriteWord(NativeBattleEffectTextureState.FromColdProcess(), 0, 0, 0x3E0);
        Assert.Throws<NotSupportedException>(() => BattleActorTexturePages.GetPc(state, direct, 0));
        PixelImage rgb555 = BattleActorTexturePages.GetPc(state, direct, 0, directFormat: NativeBattlePcDirectTextureFormat.Rgb555);
        PixelImage rgb565 = BattleActorTexturePages.GetPc(state, direct, 0, directFormat: NativeBattlePcDirectTextureFormat.Rgb565);
        Assert.NotEqual(rgb555[0, 0], rgb565[0, 0]);
        Assert.Same(rgb555, BattleActorTexturePages.GetPc(state, direct, 0, directFormat: NativeBattlePcDirectTextureFormat.Rgb555));
        Assert.Same(rgb565, BattleActorTexturePages.GetPc(state, direct, 0, directFormat: NativeBattlePcDirectTextureFormat.Rgb565));
    }

    [Fact]
    public void PcWrappedLastPageTracksOnlyItsConsumedTail()
    {
        const ushort page = 0x9F;
        NativeBattleEffectTextureState state = WriteWord(NativeBattleEffectTextureState.FromColdProcess(), 1, 0, 0x7FFF);
        byte[] tail = new byte[NativeBattleEffectTextureState.PcPageReadTailLength];
        state = state with { VramReadTail = tail.ToImmutableArray() };
        PixelImage original = BattleActorTexturePages.GetPc(state, page, 0);
        tail[^1] = 1;
        Assert.Same(original, BattleActorTexturePages.GetPc(state with { VramReadTail = tail.ToImmutableArray() }, page, 0));
        tail[0] = 1;
        PixelImage changed = BattleActorTexturePages.GetPc(state with { VramReadTail = tail.ToImmutableArray() }, page, 0);
        Assert.NotEqual(original[128, 255], changed[128, 255]);
        Assert.Throws<NotSupportedException>(() => BattleActorTexturePages.GetPc(state with { VramReadTail = null }, page, 0));
        Assert.Throws<InvalidDataException>(() => BattleActorTexturePages.GetPc(state with { VramReadTail = ImmutableArray.Create((byte)0) }, page, 0));
    }

    private static NativeBattleEffectTextureState WriteWord(NativeBattleEffectTextureState state, int x, int y, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        return state.PublishVramSpan(2 * (y * 1024 + x), bytes);
    }
}
