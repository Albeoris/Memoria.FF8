using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>The original primary indexed PC texture upload, before renderer channel conversion or replacement.</summary>
internal static partial class NativeBattlePcTextureUploadSource
{
    private static readonly ConditionalWeakTable<NativeBattleEffectInitializerAsset, IReadOnlyList<TextureSourceUpload>> commonBattlePages = new();

    public static IReadOnlyList<TextureSourceUpload> CommonBattlePages(NativeBattleEffectInitializerAsset source)
    {
        return commonBattlePages.GetValue(source, static source => ReadCommonBattlePages(source).ToArray());
    }

    private static IEnumerable<TextureSourceUpload> ReadCommonBattlePages(NativeBattleEffectInitializerAsset source)
    {
        NativeBattleTextureFileIdentity owner = NativeBattleSharedEffectTexture.File;
        if (source.Name != owner.Name || source.Data.IsDefaultOrEmpty)
        {
            yield break;
        }
        NativeBattleEffectTextureState seeded = NativeBattleEffectTextureState.FromColdProcess().EnqueueTim505E30(new(source.Name, source.Data), identity: owner).State;
        NativeBattleEffectTextureDrain receipt = seeded.Drain505D20();
        NativeBattleEffectVramUpload? image = receipt.Uploads.SingleOrDefault(upload => upload.Origin is { Role: NativeBattleTextureRole.Pixels, BitsPerPixel: 4 });
        NativeBattleEffectVramUpload? palette = receipt.Uploads.SingleOrDefault(upload => upload.Origin is { Role: NativeBattleTextureRole.Clut });
        if (image is not { Width: 192, Height: 256 } || palette is not { Width: 16, Height: > 0 and <= 32 } || (image.X & 63) != 0 || (image.Y & 255) != 0 || (palette.X & 15) != 0)
        {
            yield break;
        }
        for (int x = image.X; x < image.X + image.Width; x += 64)
        {
            ushort page = (ushort)(x / 64 + image.Y / 256 * 16);
            for (int y = palette.Y; y < palette.Y + palette.Height; y++)
            {
                ushort clut = (ushort)(palette.X / 16 + y * 64);
                yield return Create(receipt.State, page, clut, 0, 0, 256, 256, null)!;
            }
        }
    }

    public static TextureSourceUpload? Create(NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels, object? contentRetentionScope = null)
    {
        int depth = (page >> 7) & 3;
        if (depth >= 2 || u is < 0 or > 255 || v is < 0 or > 255 || width is < 1 or > 256 || height is < 1 or > 256 || u + width > 256 || v + height > 256)
        {
            return null;
        }
        return new(width, height, 4, 7, pixels => Read(state, page, clut, u, v, width, height, retainedPixels, pixels)) { ContentRetentionScope = contentRetentionScope };
    }

    private static void Read(NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels, Span<byte> pixels)
    {
        state.Validate();
        retainedPixels?.Validate();
        int depth = (page >> 7) & 3;
        int pixelsPerWord = 4 >> depth;
        int pageX = (page & 15) * 64;
        int pageY = (page & 16) * 16;
        int paletteX = (clut & 63) * 16;
        int paletteY = (clut & 0x7FFF) >> 6;
        int paletteLength = depth == 0 ? 16 : 256;
        int paletteStart = paletteY * 1024 + paletteX;
        if (paletteStart > 1024 * 512 - paletteLength)
        {
            throw new InvalidDataException("Native indexed upload requires its bounded live CLUT.");
        }
        Span<byte> paletteWords = stackalloc byte[paletteLength * 2];
        state.ReadVramInto(2 * paletteStart, paletteWords);
        Span<uint> palette = stackalloc uint[paletteLength];
        for (int index = 0; index < palette.Length; index++)
        {
            palette[index] = NativeBattlePcPalette.Decode467370(BinaryPrimitives.ReadUInt16LittleEndian(paletteWords[(2 * index)..]));
        }

        int firstWordX = pageX + u / pixelsPerWord;
        int firstWordPixel = u % pixelsPerWord;
        int wordCount = (firstWordPixel + width + pixelsPerWord - 1) / pixelsPerWord;
        int bits = 4 << depth;
        int mask = (1 << bits) - 1;
        Span<byte> rowWords = stackalloc byte[wordCount * 2];
        for (int row = 0; row < height; row++)
        {
            int wordY = pageY + v + row;
            scoped ReadOnlySpan<byte> words;
            if (retainedPixels is null)
            {
                NativeBattlePcTextureWindowPixels.ReadSourceRow(state, 2 * (1024 * wordY + firstWordX), rowWords);
                words = rowWords;
            }
            else
            {
                int x = firstWordX - retainedPixels.X;
                int y = wordY - retainedPixels.Y;
                if (x < 0 || x + wordCount > retainedPixels.Width || y < 0 || y >= retainedPixels.Height)
                {
                    throw new InvalidDataException("Native cached texture sample leaves its retained pixel-word rectangle.");
                }
                words = retainedPixels.Data.AsSpan(2 * (y * retainedPixels.Width + x), wordCount * 2);
            }
            Span<byte> output = pixels.Slice(4 * row * width, 4 * width);
            int column = 0;
            for (int wordIndex = 0; wordIndex < wordCount; wordIndex++)
            {
                int word = BinaryPrimitives.ReadUInt16LittleEndian(words[(2 * wordIndex)..]);
                int firstPixel = wordIndex == 0 ? firstWordPixel : 0;
                for (int pixel = firstPixel; pixel < pixelsPerWord && column < width; pixel++, column++)
                {
                    int index = (word >> (bits * pixel)) & mask;
                    BinaryPrimitives.WriteUInt32LittleEndian(output[(4 * column)..], palette[index]);
                }
            }
        }
    }
}
