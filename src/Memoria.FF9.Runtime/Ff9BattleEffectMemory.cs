using System.Runtime.InteropServices;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

/// <summary>One snapshot of effect video memory. Palettes and texture pages share the same 16-bit words.</summary>
internal sealed class Ff9BattleEffectMemory : IPsxTextureSource
{
    private const int Width = PsxTexturePage.Width;
    private const int Height = PsxTexturePage.Height;
    // A tile spans one PSX page column. Cloning a full 1024-word row for
    // short palette moves would retain untouched words in every frame.
    private const int TileWidth = 64;
    private const int TileHeight = 16;
    private const int Columns = Width / TileWidth;
    private const int TileCount = Columns * (Height / TileHeight);
    private readonly short[][] tiles;
    private readonly bool[] owned = new bool[TileCount];

    public Ff9BattleEffectMemory()
    {
        tiles = new short[TileCount][];
        short[] initial = new short[TileWidth * TileHeight];
        Array.Fill(initial, (short)0x00FF);
        Array.Fill(tiles, initial);
    }

    private Ff9BattleEffectMemory(short[][] pixels)
    {
        tiles = pixels;
    }

    public Ff9BattleEffectMemory Copy()
    {
        Array.Clear(owned);
        return new Ff9BattleEffectMemory((short[][])tiles.Clone());
    }

    public bool IsResident(int effect)
    {
        // The module reads this same 64 by 16 word directory before dispatch.
        // The high bit selects an embedded script instead of an external overlay.
        if ((uint)effect >= 64 * 16)
        {
            throw new ArgumentOutOfRangeException(nameof(effect));
        }
        int x = 768 + effect % 64;
        int y = 320 + effect / 64;
        return tiles[Index(x, y)][Offset(x, y)] < 0;
    }

    private short[] Writable(int tile)
    {
        if (!owned[tile])
        {
            tiles[tile] = (short[])tiles[tile].Clone();
            owned[tile] = true;
        }
        return tiles[tile];
    }

    private static int Index(int x, int y) => y / TileHeight * Columns + x / TileWidth;
    private static int Offset(int x, int y) => y % TileHeight * TileWidth + x % TileWidth;
    private static int Chunk(int x, int length) => Math.Min(TileWidth - x % TileWidth, length);

    public void Transfer(int x, int y, int width, int height, nint address, bool store)
    {
        Validate(x, y, width, height);
        if (width == 0 || height == 0)
        {
            return;
        }
        Ff9BattleEffectBuffer.Require(address, checked(width * height * sizeof(short)), write: store);

        for (int row = y; row < y + height; row++)
        {
            int column = x;
            while (column < x + width)
            {
                int count = Chunk(column, x + width - column);
                int tile = Index(column, row);
                int offset = Offset(column, row);
                if (store)
                {
                    Marshal.Copy(tiles[tile], offset, address, count);
                }
                else
                {
                    Marshal.Copy(address, Writable(tile), offset, count);
                }
                address += count * 2;
                column += count;
            }
        }
    }

    public void Move(int x, int y, nint rectangle)
    {
        Ff9BattleEffectBuffer.Require(rectangle, 4 * sizeof(short));
        int sourceX = Marshal.ReadInt16(rectangle);
        int sourceY = Marshal.ReadInt16(rectangle, 2);
        int width = Marshal.ReadInt16(rectangle, 4);
        int height = Marshal.ReadInt16(rectangle, 6);
        Move(sourceX, sourceY, width, height, x, y);
    }

    public void Move(int sourceX, int sourceY, int width, int height, int x, int y)
    {
        Validate(sourceX, sourceY, width, height);
        Validate(x, y, width, height);
        Span<short> line = stackalloc short[width];
        // The player copies in ascending address order. Overlapping moves
        // can read words written earlier on this line or a preceding one.
        int repeat = y == sourceY && x > sourceX ? x - sourceX : width;
        for (int row = 0; row < height; row++)
        {
            CopyRow(sourceX, sourceY + row, MemoryMarshal.Cast<short, ushort>(line));
            for (int i = repeat; i < width; i++)
            {
                line[i] = line[i - repeat];
            }
            int column = 0;
            while (column < width)
            {
                int count = Chunk(x + column, width - column);
                int tile = Index(x + column, y + row);
                int offset = Offset(x + column, y + row);
                ReadOnlySpan<short> part = line.Slice(column, count);
                if (!part.SequenceEqual(tiles[tile].AsSpan(offset, count)))
                {
                    part.CopyTo(Writable(tile).AsSpan(offset));
                }
                column += count;
            }
        }
    }

    private static void Validate(int x, int y, int width, int height)
    {
        if ((uint)width > Width || (uint)height > Height || x < 0 || y < 0 || x > Width - width || y > Height - height)
        {
            throw new InvalidDataException($"Invalid battle effect transfer {x},{y} {width}x{height}.");
        }
    }

    public bool SharesTexture(Ff9BattleEffectMemory other, PsxTextureLayout layout)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        // A column beyond the right edge starts one row later. Include its
        // last row and ignore the part of its first tile above the page.
        for (int x = layout.X; x < layout.X + layout.RowWords; x += TileWidth)
        {
            int y = layout.Y + x / Width;
            int end = y + PsxTexturePage.Size;
            while (y < end)
            {
                int tile = Index(x % Width, y % Height);
                int rows = Math.Min(TileHeight - y % TileHeight, end - y);
                if (!ReferenceEquals(tiles[tile], other.tiles[tile]))
                {
                    int offset = y % TileHeight * TileWidth;
                    int count = rows * TileWidth;
                    if (rows == TileHeight || !tiles[tile].AsSpan(offset, count).SequenceEqual(other.tiles[tile].AsSpan(offset, count)))
                    {
                        return false;
                    }
                }
                y += rows;
            }
        }

        // Only the addressed palette words matter. Another effect can write
        // neighboring colors in the same tile, including on the next line.
        int address = layout.PaletteY * Width + layout.PaletteX;
        int remaining = layout.PaletteWords;
        while (remaining > 0)
        {
            int x = address % Width;
            int y = address / Width % Height;
            int count = Chunk(x, remaining);
            int tile = Index(x, y);
            int at = Offset(x, y);
            if (!ReferenceEquals(tiles[tile], other.tiles[tile]) && !tiles[tile].AsSpan(at, count).SequenceEqual(other.tiles[tile].AsSpan(at, count)))
            {
                return false;
            }
            remaining -= count;
            address += count;
        }
        return true;
    }

    public void CopyRow(int x, int y, Span<ushort> destination)
    {
        Validate(x, y, destination.Length, 1);
        while (!destination.IsEmpty)
        {
            int count = Chunk(x, destination.Length);
            Span<short> data = tiles[Index(x, y)].AsSpan(Offset(x, y), count);
            MemoryMarshal.Cast<short, ushort>(data).CopyTo(destination);
            x += count;
            destination = destination[count..];
        }
    }
}
