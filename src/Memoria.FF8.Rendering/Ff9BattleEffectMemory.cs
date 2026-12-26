using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.Rendering;

/// <summary>One snapshot of effect video memory. Palettes and texture pages share the same 16-bit words.</summary>
internal sealed class Ff9BattleEffectMemory
{
    private const int Width = 1024;
    private const int Height = 512;
    private readonly short[][] rows;
    private readonly Dictionary<(int Page, int Palette), PixelImage> textures = [];

    public Ff9BattleEffectMemory()
    {
        rows = new short[Height][];
        Array.Fill(rows, new short[Width]);
    }

    private Ff9BattleEffectMemory(short[][] pixels)
    {
        rows = pixels;
    }

    public Ff9BattleEffectMemory Copy()
    {
        return new Ff9BattleEffectMemory((short[][])rows.Clone());
    }

    public void Transfer(int x, int y, int width, int height, nint address, bool store)
    {
        Validate(x, y, width, height);
        if (address == 0)
        {
            throw new InvalidDataException("Null effect image buffer.");
        }

        for (int row = 0; row < height; row++)
        {
            int index = y + row;
            if (store)
            {
                Marshal.Copy(rows[index], x, address, width);
            }
            else
            {
                short[] line = (short[])rows[index].Clone();
                Marshal.Copy(address, line, x, width);
                rows[index] = line;
            }
            address += width * 2;
        }
    }

    public void Move(int x, int y, nint rectangle)
    {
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
        for (int i = 0; i < height; i++)
        {
            int row = y > sourceY ? height - 1 - i : i;
            short[] line = (short[])rows[y + row].Clone();
            Array.Copy(rows[sourceY + row], sourceX, line, x, width);
            rows[y + row] = line;
        }
    }

    private static void Validate(int x, int y, int width, int height)
    {
        if ((uint)width > Width || (uint)height > Height || x < 0 || y < 0 || x > Width - width || y > Height - height)
        {
            throw new InvalidDataException($"Invalid battle effect transfer {x},{y} {width}x{height}.");
        }
    }

    public PixelImage Texture(int page, int palette)
    {
        page &= 0x19F;
        int depth = page >> 7;
        if (depth == 3)
        {
            throw new InvalidDataException("Invalid battle effect texture depth.");
        }
        if (depth == 2)
        {
            palette = 0;
        }
        if (textures.TryGetValue((page, palette), out PixelImage? image))
        {
            return image;
        }

        int startX = (page & 15) * 64;
        int startY = (page & 16) * 16;
        int colors = (palette >> 6 & 511) * Width + (palette & 63) * 16;
        image = new PixelImage(256, 256);
        for (int y = 0; y < 256; y++)
        {
            short[] line = rows[startY + y];
            for (int x = 0; x < 256; x++)
            {
                int word = (ushort)line[(startX + (x >> (2 - depth))) & (Width - 1)];
                if (depth < 2)
                {
                    int entry = depth == 0 ? (word >> (x % 4 * 4)) & 15 : (word >> (x % 2 * 8)) & 255;
                    int index = colors + entry;
                    word = (ushort)rows[index / Width & (Height - 1)][index % Width];
                }

                image.Pixels[y * 256 + x] = word == 0 ? default : new Rgba32(Channel(word), Channel(word >> 5), Channel(word >> 10), 255);
            }
        }

        textures.Add((page, palette), image);
        return image;

        static byte Channel(int value)
        {
            int bits = value & 31;
            return (byte)(bits * 8 + bits / 4);
        }
    }
}
