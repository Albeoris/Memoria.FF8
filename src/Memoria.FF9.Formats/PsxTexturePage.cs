namespace Memoria.FF9.Formats;

/// <summary>Rows of a 1024 by 512 word PSX framebuffer, live or serialized.</summary>
public interface IPsxTextureSource
{
    void CopyRow(int x, int y, Span<ushort> destination);
}

/// <summary>Source rectangle and optional linear palette shared by the decoder and texture invalidation.</summary>
public readonly record struct PsxTextureLayout(int Page, int Palette)
{
    public int Depth => Page >> 7 & 3;
    public int X => (Page & 15) * 64;
    public int Y => (Page & 16) * 16;
    public int RowWords => PsxTexturePage.Size >> Math.Max(0, 2 - Depth);
    public int PaletteX => (Palette & 63) * 16;
    public int PaletteY => Palette >> 6 & (PsxTexturePage.Height - 1);
    public int PaletteWords => Depth == 0 ? 16 : Depth == 1 ? 256 : 0;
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
        PsxTextureLayout layout = new(page, palette);
        int depth = layout.Depth;
        // Palettes are addressed linearly and may straddle a VRAM row.
        Span<ushort> colors = stackalloc ushort[256];
        if (depth < 2)
        {
            int length = layout.PaletteWords;
            int x = layout.PaletteX;
            int y = layout.PaletteY;
            int first = Math.Min(Width - x, length);
            source.CopyRow(x, y, colors[..first]);
            if (first < length)
            {
                source.CopyRow(0, (y + 1) & (Height - 1), colors[first..length]);
            }
        }

        int startX = layout.X;
        int startY = layout.Y;
        int bits = 4 << depth;
        int words = layout.RowWords;
        int available = Math.Min(Width - startX, words);
        Span<ushort> row = stackalloc ushort[words];
        for (int y = 0; y < Size; y++)
        {
            source.CopyRow(startX, startY + y, row[..available]);
            if (available < words)
            {
                // The PC converter increments the word address through the
                // right edge. Each new scan line still starts at the page X.
                source.CopyRow(0, (startY + y + 1) & (Height - 1), row[available..]);
            }
            for (int x = 0; x < Size; x++)
            {
                int word = row[x >> Math.Max(0, 2 - depth)];
                int offset = (y * Size + x) * 4;
                if (depth == 3)
                {
                    // The PC texture converter exposes both bytes of the word as opaque R and G.
                    image[offset] = (byte)word;
                    image[offset + 1] = (byte)(word >> 8);
                    image[offset + 2] = 0;
                    image[offset + 3] = byte.MaxValue;
                    continue;
                }
                if (depth < 2)
                {
                    int index = (word >> (x * bits & 15)) & ((1 << bits) - 1);
                    word = colors[index];
                }
                WriteColor(image, offset, word);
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
