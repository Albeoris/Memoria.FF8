namespace Memoria.FF7.Formats;

/// <summary>PC field pages are addressed before tiles are drawn, using the full 256 x 256 page and the current cached palette.</summary>
public static class PcFieldTexturePixels
{
    public const int Size = 256;

    public static void Decode(PcFieldTexturePage page, IReadOnlyList<ushort>? row, Span<uint> argb)
    {
        if (argb.Length != Size * Size)
        {
            throw new ArgumentException("Expected a complete FFVII field texture page.", nameof(argb));
        }
        if (page.Depth == 2)
        {
            for (int i = 0; i < argb.Length; i++)
            {
                int word = page.GetIndex(i % Size, i / Size);
                argb[i] = word == 0 ? 0 : 0xFF000000u | Expand(word >> 11) << 16 | ((uint)(word >> 5 & 63) * 255 / 63) << 8 | Expand(word & 31);
            }
            return;
        }
        if (row is null || row.Count is < 1 or > Size)
        {
            throw new InvalidDataException("FFVII indexed field pages require a cached palette.");
        }

        // PC color keying reserves index zero. Another index may contain opaque black.
        Span<uint> colors = stackalloc uint[row.Count];
        colors[0] = 0;
        for (int i = 1; i < row.Count; i++)
        {
            int word = row[i];
            colors[i] = 0xFF000000u | Expand(word & 31) << 16 | Expand(word >> 5 & 31) << 8 | Expand(word >> 10 & 31);
        }
        ReadOnlySpan<byte> pixels = page.Pixels.Span;
        for (int i = 0; i < argb.Length; i++)
        {
            int index = page.Depth == 1 ? pixels[i] : page.GetIndex(i % Size, i / Size);
            argb[i] = index < colors.Length ? colors[index] : throw new InvalidDataException("FFVII field page references an unavailable palette color.");
        }
    }

    private static uint Expand(int channel) => (uint)channel * 255 / 31;
}
