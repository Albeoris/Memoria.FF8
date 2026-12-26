using System.Buffers.Binary;

namespace Memoria.FF9.Formats;

public static class WorldImage
{
    public static ReadOnlySpan<byte> Section(ReadOnlySpan<byte> image, int index)
    {
        const int sectorSize = 2048;
        if (image.Length < 16)
        {
            throw new InvalidDataException("Missing world image directory.");
        }

        // Sector entry 1 contains the common data pack.
        uint sector = BinaryPrimitives.ReadUInt32LittleEndian(image[8..]);
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(image[12..]);
        if (length == 0 || (long)sector + length > image.Length / sectorSize)
        {
            throw new InvalidDataException("Invalid world data pack range.");
        }
        ReadOnlySpan<byte> pack = image.Slice((int)sector * sectorSize, (int)length * sectorSize);
        int count = BinaryPrimitives.ReadInt32LittleEndian(pack);
        if (count < 2 || count >= pack.Length / 4 || (uint)index >= count - 1)
        {
            throw new InvalidDataException("Invalid world data pack directory.");
        }
        int start = BinaryPrimitives.ReadInt32LittleEndian(pack[((index + 1) * 4)..]);
        int end = BinaryPrimitives.ReadInt32LittleEndian(pack[((index + 2) * 4)..]);
        if (start < (count + 1) * 4 || end < start || end > pack.Length)
        {
            throw new InvalidDataException("Invalid world data pack range.");
        }
        return pack[start..end];
    }

    public static int[] BeachPeriods(ReadOnlySpan<byte> image)
    {
        // Eight texture scroll records precede four pixel animation records of five words each.
        ReadOnlySpan<byte> data = Section(image, 6);
        if (data.Length < 120)
        {
            throw new InvalidDataException("Truncated world texture animation records.");
        }
        return [BinaryPrimitives.ReadUInt16LittleEndian(data[88..]), BinaryPrimitives.ReadUInt16LittleEndian(data[98..])];
    }
}
