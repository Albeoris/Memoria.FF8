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

    public static WorldEncounter[] ReadImage(ReadOnlySpan<byte> image)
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
        return encounters;
    }
}
