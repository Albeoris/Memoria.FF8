using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Memoria.FF8.Runtime;

internal sealed partial class NativeBattleWorkingMemory
{
    private byte[] preparedUndo = [];
    private int preparedUndoOffset;
    private int preparedUndoLength;
    private bool? preparedKnownBytesHaveReceipts;

    internal NativeBattlePreparedKnownWrites PrepareKnownWrites(int offset, int length, int writeRuns, bool contiguousUndo = false)
    {
        RequireRange(offset, length);
        if (!CanPrepareKnownWrites)
        {
            return default;
        }
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(writeRuns);
        PrepareStorageReceipts(writeRuns, writeRuns);
        bool saveRange = contiguousUndo && byteUndo!.Count == 0 && preparedUndoLength == 0 && length <= RemainingJournalEntries;
        if (!saveRange)
        {
            ReserveJournal(Math.Min(length, RemainingJournalEntries), 0);
        }
        EnsureCapacity(offset + length);
        if (saveRange)
        {
            // Hosted packet stores are issued in ascending order and may leave holes.
            // Take one snapshot of both byte planes so rollback also preserves those holes.
            int bytes = checked(length * 2);
            if (preparedUndo.Length < bytes)
            {
                int capacity = (int)Math.Min(int.MaxValue, Math.Max(bytes, preparedUndo.Length * 2L));
                preparedUndo = GC.AllocateUninitializedArray<byte>(capacity);
            }
            data.AsSpan(offset, length).CopyTo(preparedUndo);
            MemoryMarshal.AsBytes(known.AsSpan(offset, length)).CopyTo(preparedUndo.AsSpan(length));
            NativeBattleTelemetry.Record(1005, NativeBattleTrafficKind.CpuCopyPayload, bytes);
            preparedUndoOffset = offset;
            preparedUndoLength = length;
        }
        bool reuseKnownReceipts = saveRange && (preparedKnownBytesHaveReceipts ??= KnownBytesHaveReceipts());
        return new(this, offset, offset + length, writeRuns, saveRange, reuseKnownReceipts);
    }

    private bool KnownBytesHaveReceipts()
    {
        int offset = 0;
        // A restored image may contain implicitly known lanes outside its explicit data footprint.
        // Once an owned byte is classified as a store the footprint retains that classification.
        foreach (var (start, end) in DataFootprint.Ranges)
        {
            if (known.AsSpan(offset, start - offset).Contains(true))
            {
                return false;
            }
            offset = end;
        }
        return !known.AsSpan(offset, storedLength - offset).Contains(true);
    }

    private int RemainingJournalEntries => maxJournalEntries - byteUndo!.Count - pointerUndo!.Count - preparedUndoLength;

    private long RestorePreparedUndo()
    {
        int length = preparedUndoLength;
        if (length == 0)
        {
            return 0;
        }
        preparedUndo.AsSpan(0, length).CopyTo(data.AsSpan(preparedUndoOffset));
        preparedUndo.AsSpan(length, length).CopyTo(MemoryMarshal.AsBytes(known.AsSpan(preparedUndoOffset, length)));
        preparedUndoLength = 0;
        return length * 2L;
    }

    private bool CanPrepareKnownWrites => checkpoint && nestedCheckpoints!.Count == 0 && RetainedAuthority is null &&
        pointers is null && executionReferences is null && readWindows is null && textureFiles is null;

    private void SavePreparedBytes(int offset, ReadOnlySpan<byte> source)
    {
        int width = Vector128<byte>.Count;
        if (!Vector128.IsHardwareAccelerated || source.Length < width)
        {
            SaveBytes(offset, source.Length, source, false);
            return;
        }

        ReadOnlySpan<byte> previous = data.AsSpan(offset, source.Length);
        ReadOnlySpan<byte> previouslyKnown = MemoryMarshal.AsBytes(known.AsSpan(offset, source.Length));
        int countBefore = byteUndo!.Count;
        int next = 0;
        while (next < source.Length)
        {
            int index = Math.Min(next, source.Length - width);
            Vector128<byte> oldBytes = Vector128.Create(previous.Slice(index, width));
            Vector128<byte> newBytes = Vector128.Create(source.Slice(index, width));
            Vector128<byte> knownBytes = Vector128.Create(previouslyKnown.Slice(index, width));
            uint equalBytes = Vector128.Equals(oldBytes, newBytes).ExtractMostSignificantBits();
            uint unknownBytes = Vector128.Equals(knownBytes, Vector128<byte>.Zero).ExtractMostSignificantBits();
            // Unknown bytes enter the journal even when their backing value is unchanged.
            uint changed = (equalBytes ^ 0xFFFFu) | unknownBytes;
            // The final vector can overlap its predecessor. Journal only its remaining lanes.
            changed &= uint.MaxValue << (next - index);
            while (changed != 0)
            {
                int lane = index + BitOperations.TrailingZeroCount(changed);
                byteUndo.Add(new(offset + lane, previous[lane], previouslyKnown[lane] != 0));
                changed &= changed - 1;
            }
            next = index + width;
        }
        NativeBattleTelemetry.Record(1005, NativeBattleTrafficKind.CpuCopyPayload, (byteUndo.Count - countBefore) * 2L);
    }

    internal ref struct NativeBattlePreparedKnownWrites
    {
        private readonly NativeBattleWorkingMemory? owner;
        private readonly long checkpoint;
        private readonly int end;
        private readonly bool hasRangeUndo;
        private readonly bool reuseKnownReceipts;
        private int nextOffset;
        private int remainingRuns;
        private long expectedVersion;
        private long packedBytes;
        private long packedKnownBytes;

        internal NativeBattlePreparedKnownWrites(NativeBattleWorkingMemory owner, int offset, int end, int writeRuns, bool hasRangeUndo, bool reuseKnownReceipts)
        {
            this.owner = owner;
            checkpoint = owner.checkpointGeneration;
            this.end = end;
            this.hasRangeUndo = hasRangeUndo;
            this.reuseKnownReceipts = reuseKnownReceipts;
            nextOffset = offset;
            remainingRuns = writeRuns;
            expectedVersion = owner.version;
            packedBytes = 0;
            packedKnownBytes = 0;
        }

        internal bool IsPrepared => owner is not null;

        internal void Write(int offset, scoped ReadOnlySpan<byte> source)
        {
            NativeBattleWorkingMemory memory = RequireRun(offset, source.Length, 1);
            if (!hasRangeUndo && source.Length > memory.RemainingJournalEntries)
            {
                // An upper bound is only a reservation. Identical bytes can still fit a tighter journal.
                memory.PrepareMutation(offset, source.Length, source, false, 0);
            }
            memory.WriteKnownCore(offset, source, prepared: true, rangeUndo: hasRangeUndo);
            expectedVersion = memory.version;
            nextOffset = offset + source.Length;
            remainingRuns--;
        }

        internal bool TryWriteHostedPacket(int offset, scoped ReadOnlySpan<uint> words, uint headerLink)
        {
            if (!hasRangeUndo || !BitConverter.IsLittleEndian)
            {
                return false;
            }
            int runs = words.Length switch
            {
                8 => 1,
                10 => 2,
                _ => throw new InvalidDataException("A packed hosted model write requires an admitted FT3 or FT4 packet.")
            };
            ReadOnlySpan<byte> source = MemoryMarshal.AsBytes(words);
            int lastByte = source.Length - sizeof(ushort);
            NativeBattleWorkingMemory memory = RequireRun(offset, lastByte, runs);
            Span<byte> destination = memory.data.AsSpan(offset, lastByte);
            BinaryPrimitives.WriteUInt32LittleEndian(destination, (words[0] & 0xFF000000u) | (headerLink & 0xFFFFFFu));
            source[4..30].CopyTo(destination[4..30]);
            MarkPackedKnown(memory, offset, 30);
            if (runs == 2)
            {
                source[32..38].CopyTo(destination[32..38]);
                MarkPackedKnown(memory, offset + 32, 6);
            }
            int written = runs == 2 ? 36 : 30;
            memory.bytesWritten += written;
            memory.storedLength = Math.Max(memory.storedLength, offset + lastByte);
            memory.version += runs;
            expectedVersion = memory.version;
            nextOffset = offset + lastByte;
            remainingRuns -= runs;
            packedBytes += written;
            return true;
        }

        private void MarkPackedKnown(NativeBattleWorkingMemory memory, int offset, int length)
        {
            Span<bool> flags = memory.known.AsSpan(offset, length);
            if (!reuseKnownReceipts || flags.Contains(false))
            {
                flags.Fill(true);
                memory.RecordStorageReceipts(offset, length, true);
                memory.RecordKnownness(offset, length, true);
                packedKnownBytes += length;
            }
        }

        internal void CompleteHostedPackets()
        {
            if (packedBytes != 0)
            {
                NativeBattleTelemetry.Record(1005, NativeBattleTrafficKind.CpuCopyPayload, packedBytes);
                NativeBattleTelemetry.Record(1005, NativeBattleTrafficKind.Fill, packedKnownBytes);
            }
        }

        private NativeBattleWorkingMemory RequireRun(int offset, int length, int runs)
        {
            NativeBattleWorkingMemory memory = owner ?? throw new InvalidOperationException("Native working memory known writes require their prepared interval.");
            memory.RequireActive();
            if (checkpoint != memory.checkpointGeneration || !memory.CanPrepareKnownWrites || expectedVersion != memory.version)
            {
                throw new InvalidOperationException("Native working memory known writes require their original checkpoint without other mutations.");
            }
            if (remainingRuns < runs || length == 0 || offset < nextOffset || length > end - offset)
            {
                throw new InvalidOperationException("Native working memory known writes must be disjoint and remain within their prepared interval.");
            }
            return memory;
        }
    }
}
