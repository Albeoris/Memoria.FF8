using System.Buffers.Binary;

namespace Memoria.FF7.Runtime;

internal static class Ff7CondorGeometry
{
    internal static (short X, short Y) Normalize(int fromX, int fromY, int toX, int toY)
    {
        int dx = toX - fromX;
        int dy = toY - fromY;
        int x = Math.Abs(dx);
        int y = Math.Abs(dy);
        (int vx, int vy) = x >= y ? (256, Math.Max(1, x == 0 ? 1 : (y << 8) / x)) : (Math.Max(1, (x << 8) / y), 256);
        return (checked((short)(dx < 0 ? -vx : vx)), checked((short)(dy < 0 ? -vy : vy)));
    }

    internal static int Direction(short vx, short vy)
    {
        int x = Math.Abs((int)vx);
        int y = Math.Abs((int)vy);
        return (vx < 0, vy < 0) switch
        {
            (false, false) => x == 256 ? 0xC00 + y * 2 : 0x1000 - x * 2,
            (true, false) => y == 256 ? x * 2 : 0x400 - y * 2,
            (false, true) => y == 256 ? 0x800 + x * 2 : 0xC00 - y * 2,
            (true, true) => x == 256 ? 0x400 + y * 2 : 0x800 - x * 2
        };
    }

    internal static (short X, short Y) Velocity(int angle)
    {
        int component = (angle & 511) >> 1;
        (int x, int y) = (angle & 3584) switch
        {
            0 => (-component, 256),
            512 => (-256, 255 - component),
            1024 => (-256, -component),
            1536 => (component - 255, -256),
            2048 => (component, -256),
            2560 => (256, component - 255),
            3072 => (256, component),
            _ => (255 - component, 256)
        };
        return ((short)x, (short)y);
    }

    internal static bool Contains(ReadOnlySpan<byte> cell, short x, short y) => ReadCell(cell).Contains(x, y);

    internal static TerrainCell ReadCell(ReadOnlySpan<byte> cell)
    {
        if (cell.Length != 0x4C)
        {
            throw new InvalidDataException("The FFVII Condor terrain cell is truncated.");
        }
        short ax = Word(cell, 0x28);
        short ay = Word(cell, 0x2A);
        short bx = Word(cell, 0x30);
        short by = Word(cell, 0x32);
        short cx = Word(cell, 0x38);
        short cy = Word(cell, 0x3A);
        return new(Word(cell, 0x40), Word(cell, 0x42), Word(cell, 0x44), Word(cell, 0x46), ax, ay, bx, by, Angle(ax, ay, bx, by), Angle(ax, ay, cx, cy) + 8, Angle(bx, by, cx, cy), Angle(bx, by, ax, ay))
        {
            FirstNeighbor = Word(cell, 0x20),
            SecondNeighbor = Word(cell, 0x22),
            ThirdNeighbor = Word(cell, 0x24),
            LastEdge = Angle(cx, cy, ax, ay)
        };
    }

    internal readonly record struct TerrainCell(short MinX, short MaxX, short MinY, short MaxY, short Ax, short Ay, short Bx, short By, int AFirstEdge, int ASecondEdge, int BFirstEdge, int BSecondEdge)
    {
        internal int FirstNeighbor { get; init; }
        internal int SecondNeighbor { get; init; }
        internal int ThirdNeighbor { get; init; }
        internal int LastEdge { get; init; }

        internal int Boundary => FirstNeighbor == -1 ? AFirstEdge : SecondNeighbor == -1 ? BFirstEdge : ThirdNeighbor == -1 ? LastEdge : -1;

        internal bool Contains(short x, short y)
        {
            int px = unchecked((short)(x + 0x4000));
            int py = unchecked((short)(y + 0x4000));
            return px >= MinX && px <= MaxX && py >= MinY && py <= MaxY
                && !Outside(Angle(Ax, Ay, x, y), AFirstEdge, ASecondEdge)
                && !Outside(Angle(Bx, By, x, y), BFirstEdge, BSecondEdge);
        }
    }

    private static short Word(ReadOnlySpan<byte> cell, int offset) => BinaryPrimitives.ReadInt16LittleEndian(cell[offset..]);

    private static int Angle(int fromX, int fromY, int toX, int toY)
    {
        (short vx, short vy) = Normalize(fromX, fromY, toX, toY);
        return Direction(vx, vy);
    }

    private static bool Outside(int angle, int first, int second)
    {
        int maximum = Math.Max(first, second);
        int minimum = Math.Min(first, second);
        return maximum - minimum < 0x800 ? angle > maximum || angle < minimum : angle < maximum && angle > minimum;
    }

    internal static (short Position, byte Fraction) Integrate(short position, byte fraction, short velocity)
    {
        ushort accumulated = unchecked((ushort)(fraction + velocity));
        return (unchecked((short)(position + unchecked((sbyte)(accumulated >> 8)))), (byte)accumulated);
    }
}
