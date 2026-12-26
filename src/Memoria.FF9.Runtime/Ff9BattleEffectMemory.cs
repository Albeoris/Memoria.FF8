using System.Runtime.InteropServices;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

/// <summary>One snapshot of effect video memory. Palettes and texture pages share the same 16-bit words.</summary>
internal sealed class Ff9BattleEffectMemory : IPsxTextureSource
{
    private const int Width = PsxTexturePage.Width;
    private const int Height = PsxTexturePage.Height;
    private readonly short[][] rows;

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

    public ReadOnlySpan<ushort> Row(int y) => MemoryMarshal.Cast<short, ushort>(rows[y]);
}
