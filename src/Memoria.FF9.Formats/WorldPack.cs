using System.Buffers.Binary;

namespace Memoria.FF9.Formats;

/// <summary>Offset directory shared by NTP files and the texture tails of world model blocks.</summary>
public readonly ref struct WorldPack
{
    private readonly ReadOnlySpan<byte> bytes;

    public int Count { get; }

    public WorldPack(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4)
        {
            throw new InvalidDataException("Missing world pack header.");
        }
        bytes = data;
        Count = BinaryPrimitives.ReadInt32LittleEndian(data);
        if ((uint)Count > data.Length / 4 - 1)
        {
            throw new InvalidDataException("Invalid world pack entry count.");
        }
        int previous = 4 * (Count + 1);
        for (int i = 0; i < Count; i++)
        {
            int offset = Offset(i);
            if (offset < previous || offset > data.Length || (offset & 3) != 0)
            {
                throw new InvalidDataException($"Invalid world pack offset at index {i}.");
            }
            previous = offset;
        }
    }

    public ReadOnlySpan<byte> this[int index]
    {
        get
        {
            if ((uint)index >= Count)
            {
                throw new InvalidDataException($"Missing world pack entry {index}.");
            }
            // There is no sentinel offset. The final item may include sector padding.
            int end = index + 1 < Count ? Offset(index + 1) : bytes.Length;
            return bytes[Offset(index)..end];
        }
    }

    private int Offset(int index) => BinaryPrimitives.ReadInt32LittleEndian(bytes[((index + 1) * 4)..]);
}
