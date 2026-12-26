using System.Buffers.Binary;

namespace Memoria.FF9.Formats;

/// <summary>Encounter rows from the world image. Each row has four scene numbers and a terrain and distribution selector.</summary>
public readonly record struct WorldEncounter(ushort First, ushort Second, ushort Third, ushort Fourth, byte Pattern, byte Flags)
{
    public int Topography => Pattern >> 2;
    public bool Fog => (Flags & 1) != 0;

    public int Select(int roll, ReadOnlySpan<int> thresholds)
    {
        if ((uint)roll > byte.MaxValue || thresholds.Length != 16)
        {
            throw new ArgumentException("Expected a byte roll and four encounter distributions.");
        }
        int index = (Pattern & 3) * 4;
        if (roll < thresholds[index])
        {
            return First;
        }
        if (roll < thresholds[index + 1])
        {
            return Second;
        }
        return roll < thresholds[index + 2] ? Third : Fourth;
    }

    public static WorldEncounter[] ReadImage(ReadOnlySpan<byte> image, ushort specialFlags = 0)
    {
        const int rowSize = 10;
        const int rowCount = 355;
        ReadOnlySpan<byte> rows = WorldImage.Section(image, 3);
        if (rows.Length < rowCount * rowSize)
        {
            throw new InvalidDataException("Invalid world encounter record range.");
        }
        WorldEncounter[] encounters = new WorldEncounter[rowCount];
        for (int i = 0; i < encounters.Length; i++)
        {
            ReadOnlySpan<byte> row = rows.Slice(i * rowSize, rowSize);
            encounters[i] = new WorldEncounter(BinaryPrimitives.ReadUInt16LittleEndian(row), BinaryPrimitives.ReadUInt16LittleEndian(row[2..]), BinaryPrimitives.ReadUInt16LittleEndian(row[4..]), BinaryPrimitives.ReadUInt16LittleEndian(row[6..]), row[8], row[9]);
        }
        const int groupCount = 9;
        const int slots = 12;
        ReadOnlySpan<byte> special = WorldImage.Section(image, 4);
        if (special.Length != groupCount * slots * 2)
        {
            throw new InvalidDataException("Invalid world special encounter table.");
        }
        for (int group = 0; group < groupCount; group++)
        {
            if ((specialFlags & 1 << group) == 0)
            {
                continue;
            }
            for (int slot = 0; slot < slots; slot++)
            {
                int offset = (group * slots + slot) * 2;
                int index = BinaryPrimitives.ReadUInt16LittleEndian(special[offset..]) - 1;
                // The player excludes row zero as well as indices outside the scene table.
                if (index > 0 && index < encounters.Length)
                {
                    encounters[index] = encounters[index] with { Fourth = encounters[index].Third };
                }
            }
        }
        return encounters;
    }
}
