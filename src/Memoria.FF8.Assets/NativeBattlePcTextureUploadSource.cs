using System.Buffers.Binary;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>The original primary indexed PC texture upload, before renderer channel conversion or replacement.</summary>
internal static class NativeBattlePcTextureUploadSource
{
    public static TextureSourceUpload? Create(NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels)
    {
        int depth = (page >> 7) & 3;
        if (depth >= 2 || u is < 0 or > 255 || v is < 0 or > 255 || width is < 1 or > 256 || height is < 1 or > 256 || u + width > 256 || v + height > 256)
        {
            return null;
        }
        return new(width, height, 4, 7, pixels => Read(state, page, clut, u, v, width, height, retainedPixels, pixels));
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
