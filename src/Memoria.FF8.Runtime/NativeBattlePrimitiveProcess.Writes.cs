using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleCommonPacketStore(int Offset, ImmutableArray<byte> Data, ImmutableArray<NativeBattleGfPacketByteState> Mask);

public sealed partial record NativeBattlePrimitiveProcess
{
    /// <summary>Apply one ordered producer pass over its affected spans, retaining every byte's knowledge.</summary>
    public NativeBattlePrimitiveProcess ApplyCommonWrites(ImmutableArray<NativeBattleCommonPacketStore> writes)
    {
        int bank = CommonBank(out int capacity);
        ValidateCommonPacketMemory();
        if (writes.IsDefault)
        {
            throw new InvalidDataException("Native common packet batch requires explicit ordered stores.");
        }
        bool changed = false;
        foreach (NativeBattleCommonPacketStore write in writes)
        {
            if (write is null || write.Data.IsDefault || write.Mask.IsDefault || write.Data.Length != write.Mask.Length)
            {
                throw new InvalidDataException("Native common packet batch requires matching data and original byte masks.");
            }
            bool writesBytes = false;
            foreach (NativeBattleGfPacketByteState value in write.Mask.AsSpan())
            {
                if (value is not (NativeBattleGfPacketByteState.Untouched or NativeBattleGfPacketByteState.Known or NativeBattleGfPacketByteState.Unknown))
                {
                    throw new InvalidDataException("Native common packet batch requires matching data and original byte masks.");
                }
                writesBytes |= value != NativeBattleGfPacketByteState.Untouched;
            }
            RequireCommonRange(write.Offset, write.Data.Length, CommonPacketWriteCapacity);
            changed |= writesBytes;
        }
        if (!changed)
        {
            return this;
        }
        if (CommonTransaction is { } transaction)
        {
            transaction.Append(this, writes);
            return this;
        }
        ImmutableArray<NativeBattleCommonPacketStore>.Builder first = ImmutableArray.CreateBuilder<NativeBattleCommonPacketStore>();
        ImmutableArray<NativeBattleCommonPacketStore>.Builder second = ImmutableArray.CreateBuilder<NativeBattleCommonPacketStore>();
        ImmutableArray<NativeBattleCommonPacketStore>.Builder? extension = null;
        foreach (NativeBattleCommonPacketStore write in writes)
        {
            foreach (CommonSlice slice in CommonSlices(write.Offset, write.Data.Length))
            {
                NativeBattleCommonPacketStore part;
                if (slice.Count == write.Data.Length)
                {
                    part = slice.Offset == write.Offset ? write : write with { Offset = slice.Offset };
                }
                else
                {
                    part = new(slice.Offset, ImmutableCollectionsMarshal.AsImmutableArray(write.Data.AsSpan().Slice(slice.SourceOffset, slice.Count).ToArray()), ImmutableCollectionsMarshal.AsImmutableArray(write.Mask.AsSpan().Slice(slice.SourceOffset, slice.Count).ToArray()));
                }
                if (slice.Bank == RemasteredExtensionIndex)
                {
                    (extension ??= ImmutableArray.CreateBuilder<NativeBattleCommonPacketStore>()).Add(part);
                }
                else
                {
                    (slice.Bank == bank ? first : second).Add(part);
                }
            }
        }
        NativeBattlePrimitiveProcess result = ApplyCommonSliceWrites(bank, capacity, first.ToImmutable());
        result = result.ApplyCommonSliceWrites(bank + 1, capacity, second.ToImmutable());
        return extension is null ? result : result.ApplyCommonSliceWrites(RemasteredExtensionIndex, CommonSliceCapacity(RemasteredExtensionIndex), extension.ToImmutable());
    }

    private NativeBattlePrimitiveProcess ApplyCommonSliceWrites(int bank, int capacity, ImmutableArray<NativeBattleCommonPacketStore> writes)
    {
        NativeBattleEffectArenaWriter? writer = null;
        try
        {
            foreach (NativeBattleCommonPacketStore write in writes.AsSpan())
            {
                StageCommonSlice(ref writer, bank, capacity, 0, write.Offset, write.Data.AsSpan(), write.Mask.AsSpan());
            }
            return writer is null ? this : StoreCommonArena(bank, writer.Freeze());
        }
        finally
        {
            writer?.Dispose();
        }
    }

    internal NativeBattlePrimitiveProcess ApplyCommonPacketAttempts(int start, int writeEnd, ImmutableArray<NativeBattleGfGeometryAttempt> attempts, ReadOnlySpan<uint> headers)
    {
        if (CommonTransaction is { } transaction)
        {
            for (int index = 0; index < attempts.Length; index++)
            {
                NativeBattleGfGeometryAttempt attempt = attempts[index];
                uint? header = headers[index] == NativeBattleCommonPacketArena.UnlinkedPhysicalHeader ? null : headers[index];
                transaction.AppendPacket(this, checked(start + attempt.ByteOffsetRelative), attempt.Data.AsSpan(), attempt.WriteMask.AsSpan(), header);
            }
            return this;
        }
        int bank = CommonBank(out int stride);
        int pairEnd = (2 - PacketBuffer) * stride;
        NativeBattlePrimitiveProcess result = ApplyCommonPacketAttemptSlice(bank, stride, 0, start, attempts, headers);
        if (PacketBuffer == 0 && writeEnd > stride)
        {
            result = result.ApplyCommonPacketAttemptSlice(bank + 1, stride, stride, start, attempts, headers);
        }
        return writeEnd > pairEnd ? result.ApplyCommonPacketAttemptSlice(RemasteredExtensionIndex, CommonSliceCapacity(RemasteredExtensionIndex), pairEnd, start, attempts, headers) : result;
    }

    private NativeBattlePrimitiveProcess ApplyCommonPacketAttemptSlice(int bank, int capacity, int sliceStart, int start, ImmutableArray<NativeBattleGfGeometryAttempt> attempts, ReadOnlySpan<uint> headers)
    {
        NativeBattleEffectArenaWriter? writer = null;
        Span<byte> link = stackalloc byte[3];
        try
        {
            for (int index = 0; index < attempts.Length; index++)
            {
                NativeBattleGfGeometryAttempt attempt = attempts[index];
                int offset = checked(start + attempt.ByteOffsetRelative);
                StageCommonSlice(ref writer, bank, capacity, sliceStart, offset, attempt.Data.AsSpan(), attempt.WriteMask.AsSpan());
                uint header = headers[index];
                if (header != NativeBattleCommonPacketArena.UnlinkedPhysicalHeader)
                {
                    link[0] = (byte)header;
                    link[1] = (byte)(header >> 8);
                    link[2] = (byte)(header >> 16);
                    StageCommonSlice(ref writer, bank, capacity, sliceStart, offset, link, NativeBattleCommonPacketArena.KnownLinkMask.AsSpan());
                }
            }
            return writer is null ? this : StoreCommonArena(bank, writer.Freeze());
        }
        finally
        {
            writer?.Dispose();
        }
    }

    private void StageCommonSlice(ref NativeBattleEffectArenaWriter? writer, int bank, int capacity, int sliceStart, int offset, ReadOnlySpan<byte> data, ReadOnlySpan<NativeBattleGfPacketByteState> mask)
    {
        int first = Math.Max(0, sliceStart - offset);
        int end = Math.Min(data.Length, checked(sliceStart + capacity - offset));
        for (int cursor = first; cursor < end;)
        {
            NativeBattleGfPacketByteState state = mask[cursor];
            int runEnd = cursor + 1;
            while (runEnd < end && mask[runEnd] == state)
            {
                runEnd++;
            }
            if (state != NativeBattleGfPacketByteState.Untouched)
            {
                writer ??= new(CommonArena(bank) ?? UnknownCommonArena(capacity));
                int destination = checked(offset + cursor - sliceStart);
                if (state == NativeBattleGfPacketByteState.Known)
                {
                    writer.Write(destination, data.Slice(cursor, runEnd - cursor));
                }
                else
                {
                    writer.MarkUnknown(destination, runEnd - cursor);
                }
            }
            cursor = runEnd;
        }
    }
}
