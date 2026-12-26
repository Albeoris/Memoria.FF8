using System.Buffers.Binary;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    private ushort[]? angleTable;

    /// <summary>First octant in 4096 units per turn, indexed by a ten-bit minor-to-major axis ratio.</summary>
    public int AngleFromRatio(int ratio)
    {
        if ((uint)ratio > 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(ratio));
        }
        angleTable ??= ReadAngleTable();
        return angleTable[ratio];
    }

    private ushort[] ReadAngleTable()
    {
        byte[] source = ReadBytes(Archive(Path.Combine(data, "resources.assets")), "embeddedasset/ratan_tbl.bin");
        ushort[] table = new ushort[1025];
        if (source.Length < table.Length * 2)
        {
            throw new InvalidDataException("Truncated event bearing table.");
        }
        for (int i = 0; i < table.Length; i++)
        {
            table[i] = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(i * 2));
            if (i > 0 && table[i] < table[i - 1])
            {
                throw new InvalidDataException($"Invalid event bearing at ratio {i}.");
            }
        }
        if (table[0] != 0 || table[^1] != 512)
        {
            throw new InvalidDataException("Invalid event bearing endpoints.");
        }
        return table;
    }
}
