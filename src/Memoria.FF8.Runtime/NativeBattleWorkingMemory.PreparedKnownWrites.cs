using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Memoria.FF8.Runtime;

internal sealed partial class NativeBattleWorkingMemory
{
    private byte[] preparedUndo = [];
    private int preparedUndoOffset;
    private int preparedUndoLength;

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
        return new(this, offset, offset + length, writeRuns, saveRange);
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
        private int nextOffset;
        private int remainingRuns;
        private long expectedVersion;

        internal NativeBattlePreparedKnownWrites(NativeBattleWorkingMemory owner, int offset, int end, int writeRuns, bool hasRangeUndo)
        {
            this.owner = owner;
            checkpoint = owner.checkpointGeneration;
            this.end = end;
            this.hasRangeUndo = hasRangeUndo;
            nextOffset = offset;
            remainingRuns = writeRuns;
            expectedVersion = owner.version;
        }

        internal bool IsPrepared => owner is not null;

        internal void Write(int offset, scoped ReadOnlySpan<byte> source)
        {
            NativeBattleWorkingMemory memory = owner ?? throw new InvalidOperationException("Native working memory known writes require their prepared interval.");
            memory.RequireActive();
            if (checkpoint != memory.checkpointGeneration || !memory.CanPrepareKnownWrites || expectedVersion != memory.version)
            {
                throw new InvalidOperationException("Native working memory known writes require their original checkpoint without other mutations.");
            }
            if (remainingRuns == 0 || source.IsEmpty || offset < nextOffset || source.Length > end - offset)
            {
                throw new InvalidOperationException("Native working memory known writes must be disjoint and remain within their prepared interval.");
            }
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
    }
}
