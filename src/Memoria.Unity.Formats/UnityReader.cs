using System.Buffers.Binary;
using System.Text;

namespace Memoria.Unity.Formats;

/// <summary>A bounded, seekable view. Opening a view positions the stream and replaces the previous cursor.</summary>
internal sealed class UnityReader
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly Stream stream;
    private readonly long start;
    private readonly long end;

    public UnityReader(Stream stream, long offset, long size)
    {
        if (offset < 0 || size < 0 || offset > stream.Length - size)
        {
            throw new InvalidDataException("Unity file section exceeds the archive.");
        }
        this.stream = stream;
        start = offset;
        end = offset + size;
        stream.Position = offset;
    }

    public long Position => stream.Position - start;
    public long Remaining => end - stream.Position;

    private void Require(long size)
    {
        if (size < 0 || size > Remaining)
        {
            throw new InvalidDataException($"Unity record at {stream.Position} requires {size} bytes, with {Remaining} available.");
        }
    }

    public void Skip(long size)
    {
        Require(size);
        stream.Position += size;
    }

    public void Align()
    {
        Skip((-Position) & 3);
    }

    public byte Byte()
    {
        Require(1);
        int value = stream.ReadByte();
        if (value < 0)
        {
            throw new EndOfStreamException();
        }
        return (byte)value;
    }

    private void Read(Span<byte> bytes)
    {
        Require(bytes.Length);
        stream.ReadExactly(bytes);
    }

    public byte[] Bytes(int length)
    {
        Require(length);
        if (length > Array.MaxLength)
        {
            throw new InvalidDataException("Unity byte array exceeds the supported size.");
        }
        byte[] bytes = new byte[length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    public uint BigEndian32()
    {
        Span<byte> bytes = stackalloc byte[4];
        Read(bytes);
        return BinaryPrimitives.ReadUInt32BigEndian(bytes);
    }

    public ushort UInt16()
    {
        Span<byte> bytes = stackalloc byte[2];
        Read(bytes);
        return BinaryPrimitives.ReadUInt16LittleEndian(bytes);
    }

    public int Int32()
    {
        Span<byte> bytes = stackalloc byte[4];
        Read(bytes);
        return BinaryPrimitives.ReadInt32LittleEndian(bytes);
    }

    public long Int64()
    {
        Span<byte> bytes = stackalloc byte[8];
        Read(bytes);
        return BinaryPrimitives.ReadInt64LittleEndian(bytes);
    }

    public UnityReference Pointer()
    {
        return new UnityReference(Int32(), Int64());
    }

    public UnityReference[] Pointers()
    {
        UnityReference[] references = new UnityReference[Count(12)];
        for (int i = 0; i < references.Length; i++)
        {
            references[i] = Pointer();
        }
        return references;
    }

    public void Finish()
    {
        if (Remaining != 0)
        {
            throw new InvalidDataException($"Unity object leaves {Remaining} unread bytes.");
        }
    }

    public int Count(int minimumRecordSize)
    {
        int count = Int32();
        Require((long)count * minimumRecordSize);
        return count;
    }

    public void SkipCString()
    {
        while (Byte() != 0)
        {
            // Scan to the terminator within this section without buffering an ignored string.
        }
    }

    public string CString()
    {
        long offset = stream.Position;
        SkipCString();
        long length = stream.Position - offset - 1;
        if (length > Array.MaxLength)
        {
            throw new InvalidDataException("Unity string exceeds the supported size.");
        }
        stream.Position = offset;
        string value = Utf8.GetString(Bytes((int)length));
        Skip(1);
        return value;
    }

    public string AlignedString()
    {
        string value = Utf8.GetString(Bytes(Int32()));
        Align();
        return value;
    }
}
