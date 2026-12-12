using System.Collections;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleImmutableListCaptureTests
{
    [Fact]
    public void Immutable_stack_observation_history_is_shared_without_per_entry_capture_work()
    {
        ImmutableList<NativeBattleStackObservation> history = Enumerable.Range(0, 10000).Select(index => new NativeBattleStackObservation(index + 1, NativeBattleStackOperation.LiteralStore, 0, 1, 1, "store", [7], null)).ToImmutableList();
        HistoryRoot source = new(history);
        Assert.Same(source, NativeBattleStorageSnapshots.CapturePrivate(source));
        long before = GC.GetAllocatedBytesForCurrentThread();
        HistoryRoot captured = NativeBattleStorageSnapshots.CapturePrivate(source);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Same(source, captured);
        Assert.Same(history, captured.History);
        Assert.InRange(allocated, 0, 32768);
    }

    [Fact]
    public void Nested_immutable_generic_and_nullable_children_keep_their_owners()
    {
        NestedRoot source = new([[new(7), null], []], [1, null]);
        NestedRoot captured = NativeBattleStorageSnapshots.CapturePrivate(source);
        NestedRoot restored = NativeBattleStorageSnapshots.Restore(captured);
        Assert.Same(source, captured);
        Assert.Same(source, restored);
        Assert.Equal(7, restored.Rows[0][0]!.Value);
        Assert.Null(restored.Rows[0][1]);
    }

    [Fact]
    public void Immutable_list_does_not_make_mutable_storage_children_shareable()
    {
        NativeBattleEffectArena live = NativeBattleEffectArena.CreateUnknown(32).Write(0, [31]);
        ImmutableList<StorageRow> source = [new(live)];
        Assert.Throws<NotSupportedException>(() => NativeBattleStorageSnapshots.CapturePrivate(source));
        Assert.Equal((byte)31, live.ReadByte(0));
    }

    [Fact]
    public void Immutable_list_does_not_hide_unknown_external_sequence_storage()
    {
        NativeBattleEffectArena live = NativeBattleEffectArena.CreateUnknown(32).Write(0, [41]);
        ImmutableList<ExternalRows<int>> source = [new([live])];
        Assert.Throws<NotSupportedException>(() => NativeBattleStorageSnapshots.CapturePrivate(source));
        Assert.Equal((byte)41, live.ReadByte(0));
    }

    [Fact]
    public void Nested_nullable_external_sequence_children_remain_rejected()
    {
        NativeBattleEffectArena live = NativeBattleEffectArena.CreateUnknown(32).Write(0, [43]);
        ImmutableList<ImmutableArray<ExternalRows<int>?>> source = [[null, new([live])]];
        Assert.Throws<NotSupportedException>(() => NativeBattleStorageSnapshots.CapturePrivate(source));
    }

    [Fact]
    public void Scalar_record_sequence_cannot_hide_external_storage_behind_immutable_fields()
    {
        ExternalRecordRows.Storage = NativeBattleEffectArena.CreateUnknown(32).Write(0, [47]);
        try
        {
            ImmutableList<ExternalRecordRows> source = [new(1)];
            Assert.Throws<NotSupportedException>(() => NativeBattleStorageSnapshots.CapturePrivate(source));
        }
        finally
        {
            ExternalRecordRows.Storage = null;
        }
    }

    [Fact]
    public void Sharing_immutable_history_preserves_independent_mutable_sibling_restoration()
    {
        HistoryRoot history = new([new(1, NativeBattleStackOperation.LiteralStore, 0, 1, 1, "store", [7], null)]);
        NativeBattleEffectArena live = NativeBattleEffectArena.CreateUnknown(32).Write(0, [51]);
        CompositeRoot captured = NativeBattleStorageSnapshots.CapturePrivate(new CompositeRoot(history, live));
        live.Write(0, [61]);
        CompositeRoot first = NativeBattleStorageSnapshots.Restore(captured);
        CompositeRoot second = NativeBattleStorageSnapshots.Restore(captured);
        first.Storage.Write(0, [71]);
        Assert.Same(history, captured.History);
        Assert.Same(history, first.History);
        Assert.Same(history, second.History);
        Assert.Equal((byte)51, captured.Storage.ReadByte(0));
        Assert.Equal((byte)51, second.Storage.ReadByte(0));
        Assert.Equal((byte)71, first.Storage.ReadByte(0));
        Assert.Equal((byte)61, live.ReadByte(0));
    }

    [Fact]
    public void Trusted_published_packet_slices_keep_parent_immutable_sharing()
    {
        NativeBattleImmutableSlice<uint>.Builder builder = new();
        NativeBattleImmutableSlice<uint> slice = builder.Append([7, 11]);
        builder.Freeze();
        SliceRoot source = new(slice);
        Assert.Same(source, NativeBattleStorageSnapshots.CapturePrivate(source));
        Assert.Same(source, NativeBattleStorageSnapshots.Restore(source));
        Assert.True(source.Slice.AsSpan().SequenceEqual([7u, 11u]));
        Assert.Throws<InvalidOperationException>(() => builder.Append([13]));
    }

    [Fact]
    public void First_stack_writer_after_restore_retains_prior_bytes_and_observation_order()
    {
        NativeBattleStackBytes live = NativeBattleStackBytes.Unknown("frame", 0, 8).StoreUInt32(0, 7, 1, "first");
        NativeBattleStackBytes captured = NativeBattleStorageSnapshots.CapturePrivate(live);
        NativeBattleStackBytes restored = NativeBattleStorageSnapshots.Restore(captured);
        NativeBattleStackBytes changed = restored.StoreUInt32(0, 11, 2, "next");
        Assert.Same(live, captured);
        Assert.Same(captured, restored);
        Assert.Equal((byte)7, live.Bytes[0]);
        Assert.Equal((byte)7, captured.Bytes[0]);
        Assert.Equal((byte)11, changed.Bytes[0]);
        Assert.Single(captured.Observations);
        Assert.Equal(new long[] { 1, 2 }, changed.Observations.Select(observation => observation.Order));
        captured.Validate();
        changed.Validate();
    }

    [Fact]
    public void External_value_sequences_are_detected_inside_lists_and_nullable_wrappers()
    {
        ExternalValueRows.Storage = NativeBattleEffectArena.CreateUnknown(32).Write(0, [73]);
        try
        {
            object[] sources = [ImmutableList.Create(new ExternalValueRows()), ImmutableList.Create(ImmutableList.Create(new ExternalValueRows())), ImmutableList.Create(new WrappedExternalValue(new ExternalValueRows()))];
            foreach (object source in sources)
            {
                Assert.Throws<NotSupportedException>(() => NativeBattleStorageSnapshots.CapturePrivate(source));
            }
        }
        finally
        {
            ExternalValueRows.Storage = null;
        }
    }

    private sealed record HistoryRoot(ImmutableList<NativeBattleStackObservation> History);
    private sealed record CompositeRoot(HistoryRoot History, NativeBattleEffectArena Storage);
    private sealed record SliceRoot(NativeBattleImmutableSlice<uint> Slice);
    private readonly record struct WrappedExternalValue(ExternalValueRows? Rows);
    private sealed record ValueRow(int Value);
    private sealed record NestedRoot(ImmutableList<ImmutableArray<ValueRow?>> Rows, ImmutableList<int?> NullableValues);
    private sealed record StorageRow(NativeBattleEffectArena Storage);

    private sealed record ExternalRecordRows(int Tag) : IEnumerable<NativeBattleEffectArena>
    {
        internal static NativeBattleEffectArena? Storage { get; set; }
        public IEnumerator<NativeBattleEffectArena> GetEnumerator() => ((IEnumerable<NativeBattleEffectArena>)new[] { Storage! }).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private readonly struct ExternalValueRows : IEnumerable<NativeBattleEffectArena>
    {
        internal static NativeBattleEffectArena? Storage { get; set; }
        public IEnumerator<NativeBattleEffectArena> GetEnumerator() => ((IEnumerable<NativeBattleEffectArena>)new[] { Storage! }).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ExternalRows<TTag>(NativeBattleEffectArena[] rows) : IEnumerable<NativeBattleEffectArena>
    {
        public IEnumerator<NativeBattleEffectArena> GetEnumerator() => ((IEnumerable<NativeBattleEffectArena>)rows).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
