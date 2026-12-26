using System.Buffers.Binary;
using System.Numerics;

namespace Memoria.FF9.Formats;

// Both formats use offsets from the start of the sized block. In BGI this excludes the signature.
internal readonly ref struct FieldData
{
    private readonly ReadOnlySpan<byte> bytes;
    private readonly bool[] used;

    public FieldData(ReadOnlySpan<byte> bytes, int headerSize)
    {
        if (bytes.Length < headerSize || bytes.U16(0) != bytes.Length)
        {
            throw new InvalidDataException("Invalid field resource length.");
        }

        this.bytes = bytes;
        used = new bool[bytes.Length];
        Header = Table(0, 1, headerSize);
    }

    public ReadOnlySpan<byte> Header { get; }

    public ReadOnlySpan<byte> Table(int offset, int count, int stride)
    {
        if ((uint)offset > bytes.Length || (uint)count > (bytes.Length - offset) / stride)
        {
            throw new InvalidDataException($"Field table at {offset} exceeds the resource bounds.");
        }

        // Overlapping records could otherwise cause repeated allocations from a tiny resource.
        int length = count * stride;
        Span<bool> range = used.AsSpan(offset, length);
        if (range.Contains(true))
        {
            throw new InvalidDataException($"Overlapping field tables at {offset}.");
        }

        range.Fill(true);
        return bytes.Slice(offset, length);
    }
}

internal static class FieldNumbers
{
    public static int U16(this ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
    }

    public static int I16(this ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadInt16LittleEndian(data[offset..]);
    }

    public static int I32(this ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
    }

    public static Vector3 Position(this ReadOnlySpan<byte> data, int offset)
    {
        return new Vector3(data.I16(offset), data.I16(offset + 2), data.I16(offset + 4));
    }

    public static int Index(int index, int count, string label, bool optional = false)
    {
        if ((uint)index >= count && !(index == -1 && optional))
        {
            throw new InvalidDataException($"Invalid field {label} index {index} for {count} records.");
        }

        return index;
    }
}
