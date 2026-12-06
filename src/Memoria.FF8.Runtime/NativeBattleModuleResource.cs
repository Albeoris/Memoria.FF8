using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>One original off_C7E554 binding, including its native sprite frame directory and callback pair.</summary>
public sealed record NativeBattleModuleResource(byte Id, uint Address, uint WrapperCallback, uint Callback, ImmutableArray<byte> Bytes)
{
    public byte Kind => Bytes.Length >= 4 ? Bytes[3] : throw new InvalidDataException("Native module resource lacks its type DWORD.");

    public void Validate()
    {
        if (Bytes.IsDefault || Bytes.Length < 4 || Kind > 4 || Kind != 0 && Bytes.Length != 4)
        {
            throw new InvalidDataException("Native module resource lacks its original type and payload.");
        }
        if (Kind != 0)
        {
            return;
        }
        if (Bytes.Length < 12)
        {
            throw new InvalidDataException("Native module sprite lacks its frame directory.");
        }
        ReadOnlySpan<byte> bytes = Bytes.AsSpan();
        int count = BinaryPrimitives.ReadUInt16LittleEndian(bytes[8..]);
        if (count == 0 || 10L + 2L * (count + 1) > Bytes.Length)
        {
            throw new InvalidDataException("Native module sprite frame directory exceeds its resource.");
        }
        for (int phase = 0; phase < count; phase++)
        {
            ReadFrameQuads(bytes, phase, out _, out _, out _);
        }
    }

    public NativeBattleModuleSpriteFrame SpriteFrame(int phase)
    {
        if (Kind != 0 || Bytes.Length < 12 || (uint)phase >= BinaryPrimitives.ReadUInt16LittleEndian(Bytes.AsSpan().Slice(8)))
        {
            throw new InvalidDataException("Native sprite phase does not identify an original resource frame.");
        }
        return ProjectedFrame571C80(phase);
    }

    public NativeBattleModuleSpriteFrame ProjectedFrame571C80(int phase)
    {
        ReadOnlySpan<byte> quads = ReadProjectedFrame571C80(phase, out _, out short next, out bool extended);
        return new(next, extended, ImmutableArray.Create(quads));
    }

    internal ReadOnlySpan<byte> ReadProjectedFrame571C80(int phase, out int offset, out short next, out bool extended)
    {
        if (Bytes.Length < 12 || (uint)phase >= BinaryPrimitives.ReadUInt16LittleEndian(Bytes.AsSpan().Slice(8)))
        {
            throw new InvalidDataException("Native571C80 sprite phase leaves its original frame directory.");
        }
        return ReadFrameQuads(Bytes.AsSpan(), phase, out offset, out next, out extended);
    }

    private static ReadOnlySpan<byte> ReadFrameQuads(ReadOnlySpan<byte> bytes, int phase, out int offset, out short next, out bool extended)
    {
        offset = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(10 + phase * 2));
        next = BinaryPrimitives.ReadInt16LittleEndian(bytes.Slice(12 + phase * 2));
        if (offset + 4L > bytes.Length)
        {
            throw new InvalidDataException("Native sprite frame pointer exceeds its original resource.");
        }
        uint descriptor = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset));
        uint count = descriptor & 0x7FFFFFFF;
        if (offset + 4L + 20L * count > bytes.Length)
        {
            throw new InvalidDataException("Native sprite quad data exceeds its original resource.");
        }
        extended = (descriptor & 0x80000000) != 0;
        return bytes.Slice(offset + 4, checked((int)count * 20));
    }
}

public sealed record NativeBattleModuleSpriteFrame(short NextOffset, bool ExtendedPacket, ImmutableArray<byte> Quads);
