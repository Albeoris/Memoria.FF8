namespace Memoria.FF9.Formats;

/// <summary>Rows of a 1024 by 512 word PSX framebuffer, live or serialized.</summary>
public interface IPsxTextureSource
{
    ReadOnlySpan<ushort> Row(int y);
}

public static class PsxTexturePage
{
    public const int Width = 1024;
    public const int Height = 512;
    public const int Size = 256;

    public static void DecodeRgba32(IPsxTextureSource source, int page, int palette, Span<byte> image)
    {
        if (image.Length != Size * Size * 4)
        {
            throw new ArgumentException("Expected a complete RGBA texture page.", nameof(image));
        }
        int depth = page >> 7 & 3;
        if (depth == 3)
        {
            throw new InvalidDataException("Reserved PSX texture page format.");
        }

        // Palettes are addressed linearly and may straddle a VRAM row.
        Span<ushort> colors = stackalloc ushort[256];
        if (depth < 2)
        {
            int length = depth == 0 ? 16 : 256;
            int x = (palette & 63) * 16;
            int y = palette >> 6 & (Height - 1);
            int first = Math.Min(Width - x, length);
            source.Row(y).Slice(x, first).CopyTo(colors);
            if (first < length)
            {
                source.Row((y + 1) & (Height - 1))[..(length - first)].CopyTo(colors[first..]);
            }
        }

        int startX = (page & 15) * 64;
        int startY = (page & 16) * 16;
        int bits = 4 << depth;
        for (int y = 0; y < Size; y++)
        {
            ReadOnlySpan<ushort> row = source.Row(startY + y);
            for (int x = 0; x < Size; x++)
            {
                int word = row[(startX + (x >> (2 - depth))) & (Width - 1)];
                if (depth < 2)
                {
                    int index = (word >> (x * bits & 15)) & ((1 << bits) - 1);
                    word = colors[index];
                }
                WriteColor(image, (y * Size + x) * 4, word);
            }
        }
    }

    internal static void WriteColor(Span<byte> image, int offset, int word)
    {
        image[offset] = (byte)((word & 31) << 3);
        image[offset + 1] = (byte)((word >> 5 & 31) << 3);
        image[offset + 2] = (byte)((word >> 10 & 31) << 3);
        image[offset + 3] = word == 0 ? (byte)0 : byte.MaxValue;
    }
}
