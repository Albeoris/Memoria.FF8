using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleCommonPacketMemory([property: JsonRequired] NativeBattleEffectArena? Bank070Buffer0, [property: JsonRequired] NativeBattleEffectArena? Bank070Buffer1, [property: JsonRequired] NativeBattleEffectArena? Bank094Buffer0, [property: JsonRequired] NativeBattleEffectArena? Bank094Buffer1)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleEffectArena? RemasteredBank070Extension { get; init; }
}

/// <summary>Shared packet memory for the two native COMMON bank pairs.</summary>
public sealed partial record NativeBattlePrimitiveProcess : IJsonOnSerializing
{
    private const int Bank070Stride = 0x1C000;
    private const int Bank094Stride = 0x24000;
    internal const int RemasteredExtensionIndex = 4;
    internal const int CommonSliceCount = 5;
    // Remastered startup moves the enemy model heap away from the addresses beyond bank 070.
    private const int RemasteredBank070ExtensionLength = (int)(NativeBattleFileStaging.Address - NativeBattleModelCpuResources.EnemyAddress);

    void IJsonOnSerializing.OnSerializing()
    {
        if (CommonTransaction is not null)
        {
            throw new InvalidOperationException("Native common packet transactions must publish immutable bytes before serialization.");
        }
    }
    private static readonly ConditionalWeakTable<NativeBattlePrimitiveReference, NativeBattlePrimitiveReference> NormalizedCommonReferences = new();

    [JsonIgnore]
    internal NativeBattleCommonPacketTransaction? CommonTransaction { get; init; }

    public NativeBattleCommonPacketMemory? CommonPacketMemory { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UsesRemasteredCommonLayout { get; init; }

    [JsonIgnore]
    public int CommonPacketNominalCapacity
    {
        get
        {
            _ = CommonBank(out int capacity);
            return capacity;
        }
    }

    [JsonIgnore]
    public int CommonPacketWriteCapacity => (2 - PacketBuffer) * CommonPacketNominalCapacity + CommonPacketExtensionLength;

    private int CommonPacketExtensionLength => UsesRemasteredCommonLayout && PacketBank == "off_B6D070" ? RemasteredBank070ExtensionLength : 0;

    public uint NativeRemaining500820()
    {
        int cursor = ByteCursor ?? throw new NotSupportedException("Native remaining packet bytes require the actual current cursor.");
        return unchecked((uint)(CommonPacketNominalCapacity - cursor));
    }

    public static NativeBattlePrimitiveReference NormalizeCommonReference(NativeBattlePrimitiveReference reference)
    {
        (byte buffer, _) = CommonPhysicalPacketPosition(reference.Bank, reference.Buffer, reference.ByteOffset);
        return reference.Buffer == buffer ? reference : NormalizedCommonReferences.GetValue(reference, static original =>
        {
            (byte normalizedBuffer, int offset) = CommonPhysicalPacketPosition(original.Bank, original.Buffer, original.ByteOffset);
            return original with { Buffer = normalizedBuffer, ByteOffset = offset };
        });
    }

    internal static (byte Buffer, int ByteOffset) CommonPhysicalPacketPosition(string bank, byte buffer, int byteOffset)
    {
        int stride = bank switch { "off_B6D070" => Bank070Stride, "off_B6D094" => Bank094Stride, _ => 0 };
        if (stride == 0)
        {
            return (buffer, byteOffset);
        }
        if (buffer > 1 || byteOffset < 0)
        {
            throw new InvalidDataException("Native common packet identity requires its actual selected buffer and offset.");
        }
        return (0, checked(byteOffset + buffer * stride));
    }

    public NativeBattlePrimitiveProcess ApplyCommonWrite(int offset, ImmutableArray<byte> data, ImmutableArray<NativeBattleGfPacketByteState> mask)
    {
        return ApplyCommonWrites([new(offset, data, mask)]);
    }

    public NativeBattlePrimitiveProcess MarkCommonUnknown(int offset, int length)
    {
        if (CommonTransaction is { } transaction)
        {
            transaction.MarkUnknown(this, offset, length);
            return this;
        }
        ValidateCommonPacketMemory();
        CommonSliceRange slices = CommonSlices(offset, length);
        NativeBattlePrimitiveProcess result = this;
        foreach (CommonSlice slice in slices)
        {
            NativeBattleEffectArena memory = result.CommonArena(slice.Bank) ?? UnknownCommonArena(CommonSliceCapacity(slice.Bank));
            result = result.StoreCommonArena(slice.Bank, memory.MarkUnknown(slice.Offset, slice.Count));
        }
        return result;
    }

    public byte[] ReadCommonPacket(int offset, int count)
    {
        if (CommonTransaction is { } transaction)
        {
            return transaction.Read(this, offset, count);
        }
        ValidateCommonPacketMemory();
        CommonSliceRange slices = CommonSlices(offset, count);
        byte[] result = new byte[count];
        foreach (CommonSlice slice in slices)
        {
            NativeBattleEffectArena memory = CommonArena(slice.Bank) ?? throw new NotSupportedException("Native common packet read requires the retained owner of every consumed physical slice.");
            memory.Read(slice.Offset, slice.Count).CopyTo(result, slice.SourceOffset);
        }
        return result;
    }

    public (byte[] Bytes, bool[] Known) ReadCommonPacketSnapshot(int offset, int count)
    {
        if (CommonTransaction is { } transaction)
        {
            return transaction.ReadSnapshot(this, offset, count);
        }
        ValidateCommonPacketMemory();
        CommonSliceRange slices = CommonSlices(offset, count);
        byte[] bytes = new byte[count];
        bool[] known = new bool[count];
        foreach (CommonSlice slice in slices)
        {
            NativeBattleEffectArena memory = CommonArena(slice.Bank) ?? UnknownCommonArena(CommonSliceCapacity(slice.Bank));
            (byte[] currentBytes, bool[] currentKnown) = memory.ReadSnapshot(slice.Offset, slice.Count);
            currentBytes.CopyTo(bytes, slice.SourceOffset);
            currentKnown.CopyTo(known, slice.SourceOffset);
        }
        return (bytes, known);
    }

    internal readonly record struct CommonSlice(int Bank, int Offset, int Count, int SourceOffset);

    internal readonly record struct CommonSliceRange(int Bank, int Stride, int PairRemaining, int Offset, int Count)
    {
        public Enumerator GetEnumerator() => new(this);

        public struct Enumerator(CommonSliceRange range)
        {
            private int cursor;
            public CommonSlice Current { get; private set; }

            public bool MoveNext()
            {
                if (cursor >= range.Count)
                {
                    return false;
                }
                int relative = checked(range.Offset + cursor);
                if (relative >= range.PairRemaining)
                {
                    int remaining = range.Count - cursor;
                    Current = new(RemasteredExtensionIndex, relative - range.PairRemaining, remaining, cursor);
                    cursor += remaining;
                    return true;
                }
                int local = relative % range.Stride;
                int length = Math.Min(range.Count - cursor, range.Stride - local);
                Current = new(range.Bank + relative / range.Stride, local, length, cursor);
                cursor += length;
                return true;
            }
        }
    }

    internal CommonSliceRange CommonSlices(int offset, int count)
    {
        int bank = CommonBank(out int stride);
        int pairRemaining = (2 - PacketBuffer) * stride;
        RequireCommonRange(offset, count, pairRemaining + CommonPacketExtensionLength);
        return new(bank, stride, pairRemaining, offset, count);
    }

    public void ValidateCommonPacketMemory()
    {
        if (CommonPacketMemory is not { } memory)
        {
            return;
        }
        ValidateCommonArena(memory.Bank070Buffer0, Bank070Stride);
        ValidateCommonArena(memory.Bank070Buffer1, Bank070Stride);
        ValidateCommonArena(memory.Bank094Buffer0, Bank094Stride);
        ValidateCommonArena(memory.Bank094Buffer1, Bank094Stride);
        if (memory.RemasteredBank070Extension is { } extension)
        {
            if (!UsesRemasteredCommonLayout)
            {
                throw new InvalidDataException("Native COMMON extension requires its Remastered startup layout.");
            }
            ValidateCommonArena(extension, RemasteredBank070ExtensionLength);
        }
    }

    private static void ValidateCommonArena(NativeBattleEffectArena? arena, int capacity)
    {
        if (arena is not null)
        {
            arena.ValidateExplicitCoverage(capacity);
        }
    }

    internal int CommonBank(out int capacity)
    {
        if (PacketBuffer > 1 || PacketBank is not ("off_B6D070" or "off_B6D094"))
        {
            throw new NotSupportedException("Native common packet access requires its published physical bank and buffer.");
        }
        capacity = PacketBank == "off_B6D070" ? Bank070Stride : Bank094Stride;
        return (PacketBank == "off_B6D070" ? 0 : 2) + PacketBuffer;
    }

    internal NativeBattleEffectArena? CommonArena(int bank)
    {
        return bank switch
        {
            0 => CommonPacketMemory?.Bank070Buffer0,
            1 => CommonPacketMemory?.Bank070Buffer1,
            2 => CommonPacketMemory?.Bank094Buffer0,
            3 => CommonPacketMemory?.Bank094Buffer1,
            RemasteredExtensionIndex => CommonPacketMemory?.RemasteredBank070Extension,
            _ => throw new InvalidDataException("Native common packet heap index leaves its physical layout.")
        };
    }

    internal NativeBattlePrimitiveProcess StoreCommonArena(int bank, NativeBattleEffectArena arena)
    {
        NativeBattleCommonPacketMemory memory = CommonPacketMemory ?? new(null, null, null, null);
        memory = bank switch
        {
            0 => memory with { Bank070Buffer0 = arena },
            1 => memory with { Bank070Buffer1 = arena },
            2 => memory with { Bank094Buffer0 = arena },
            3 => memory with { Bank094Buffer1 = arena },
            RemasteredExtensionIndex => memory with { RemasteredBank070Extension = arena },
            _ => throw new InvalidDataException("Native common packet heap index leaves its physical layout.")
        };
        return this with { CommonPacketMemory = memory };
    }

    internal static int CommonSliceCapacity(int bank) => bank switch
    {
        0 or 1 => Bank070Stride,
        2 or 3 => Bank094Stride,
        RemasteredExtensionIndex => RemasteredBank070ExtensionLength,
        _ => throw new InvalidDataException("Native common packet heap index leaves its physical layout.")
    };

    internal static NativeBattleEffectArena UnknownCommonArena(int capacity)
    {
        return NativeBattleTaskOperation.AdmitCurrentRetainedArena(NativeBattleEffectArena.CreateUnknown(capacity));
    }

    private static void RequireCommonRange(int offset, int count, int capacity)
    {
        if (offset < 0 || count < 0 || offset > capacity - count)
        {
            throw new InvalidDataException("Native common packet access exceeds its physical bank capacity.");
        }
    }
}
