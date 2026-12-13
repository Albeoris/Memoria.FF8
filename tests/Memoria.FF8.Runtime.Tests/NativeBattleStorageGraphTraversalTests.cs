using System.Collections;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleStorageGraphTraversalTests
{
    [Fact]
    public void Immutable_observation_histories_do_not_allocate_per_row_during_ownership_enumeration()
    {
        ImmutableList<ObservationRow> rows = Enumerable.Range(0, 100000).Select(index => new ObservationRow("phase", index, 0x508420, index % 2 == 0 ? 7u : null)).ToImmutableList();
        ImmutableRows graph = new(rows);
        Assert.Empty(NativeBattleStorageGraphViews.Enumerate(graph));
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Empty(NativeBattleStorageGraphViews.Enumerate(graph));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 32768);
    }

    [Fact]
    public void Shared_immutable_history_does_not_hide_mutable_aliases_or_join_restored_branches()
    {
        ImmutableList<ObservationRow> rows = [new("phase", -4, 0x508420, 7)];
        NativeBattleEffectArena live = NativeBattleEffectArena.CreateUnknown(32).Write(0, [31]);
        MixedRows captured = NativeBattleStorageSnapshots.Capture(new MixedRows(rows, new(live), new(live)));
        MixedRows first = NativeBattleStorageSnapshots.Restore(captured);
        MixedRows second = NativeBattleStorageSnapshots.Restore(captured);
        Assert.Same(rows, captured.History);
        Assert.Same(rows, first.History);
        Assert.Same(first.First.Arena.Working, first.Second.Arena.Working);
        first.First.Arena.Write(0, [41]);
        Assert.Equal((byte)41, first.Second.Arena.ReadByte(0));
        Assert.Equal((byte)31, second.First.Arena.ReadByte(0));
        Assert.Equal((byte)31, captured.First.Arena.ReadByte(0));
        Assert.Equal((byte)31, live.ReadByte(0));
        Assert.Equal(2, NativeBattleStorageGraphViews.Enumerate(first).Count());
    }

    [Fact]
    public void Immutable_containers_do_not_hide_explicit_carriers_with_external_storage()
    {
        ExternalCarrier.Arena = NativeBattleStorageSnapshots.Capture(NativeBattleEffectArena.CreateUnknown(32).Write(0, [51]));
        try
        {
            ImmutableList<ExternalCarrier> rows = [new()];
            Assert.Same(ExternalCarrier.Arena, Assert.Single(NativeBattleStorageGraphViews.Enumerate(rows)));
            Assert.Same(ExternalCarrier.Arena, Assert.Single(NativeBattleStorageGraphViews.Enumerate(new CarrierRows(rows))));
        }
        finally
        {
            ExternalCarrier.Arena = null;
        }
    }

    [Fact]
    public void Reference_free_rows_do_not_allocate_per_element_during_ownership_enumeration()
    {
        ValueRows graph = new(Enumerable.Repeat<uint?>(7, 100000).ToImmutableArray(), Enumerable.Repeat(new PositionRow(1, 2, 3), 100000).ToArray());
        Assert.Empty(NativeBattleStorageGraphViews.Enumerate(graph));
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Empty(NativeBattleStorageGraphViews.Enumerate(graph));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 32768);
    }

    [Fact]
    public void Nested_nullable_value_wrappers_keep_their_arena_references()
    {
        NativeBattleEffectArena first = NativeBattleEffectArena.CreateUnknown(32).Write(0, [11]);
        NativeBattleEffectArena second = NativeBattleEffectArena.CreateUnknown(32).Write(0, [22]);
        WrappedRows graph = new([new(new(first)), null, new(new(second))]);
        NativeBattleEffectArena[] observed = NativeBattleStorageGraphViews.Enumerate(graph).ToArray();
        Assert.Equal(2, observed.Length);
        Assert.Same(first, observed[0]);
        Assert.Same(second, observed[1]);
    }

    [Fact]
    public void Value_wrapped_arena_capture_restores_independently_writable_owners()
    {
        NativeBattleEffectArena live = NativeBattleEffectArena.CreateUnknown(32).Write(0, [31]);
        WrappedRows captured = NativeBattleStorageSnapshots.Capture(new WrappedRows([new(new(live))]));
        WrappedRows first = NativeBattleStorageSnapshots.Restore(captured);
        WrappedRows second = NativeBattleStorageSnapshots.Restore(captured);
        NativeBattleEffectArena firstArena = Assert.Single(NativeBattleStorageGraphViews.Enumerate(first));
        NativeBattleEffectArena secondArena = Assert.Single(NativeBattleStorageGraphViews.Enumerate(second));
        firstArena.Write(0, [41]);
        Assert.Equal((byte)41, firstArena.ReadByte(0));
        Assert.Equal((byte)31, secondArena.ReadByte(0));
        Assert.Equal((byte)31, live.ReadByte(0));
        Assert.Equal((byte)31, Assert.Single(NativeBattleStorageGraphViews.Enumerate(captured)).ReadByte(0));
    }

    [Fact]
    public void Unknown_generic_sequence_uses_its_actual_enumerator_instead_of_its_tag_type()
    {
        NativeBattleEffectArena arena = NativeBattleEffectArena.CreateUnknown(32).Write(0, [51]);
        TaggedRows<PositionRow> graph = new([new(arena)]);
        Assert.Same(arena, Assert.Single(NativeBattleStorageGraphViews.Enumerate(graph)));
    }

    [Fact]
    public void Reference_free_sequence_struct_keeps_externally_owned_carriers_visible()
    {
        ExternalRows.Arena = NativeBattleEffectArena.CreateUnknown(32).Write(0, [61]);
        try
        {
            Assert.Same(ExternalRows.Arena, Assert.Single(NativeBattleStorageGraphViews.Enumerate(new ExternalRows())));
            Assert.Same(ExternalRows.Arena, Assert.Single(NativeBattleStorageGraphViews.Enumerate(new[] { new ExternalRows() })));
            Assert.Same(ExternalRows.Arena, Assert.Single(NativeBattleStorageGraphViews.Enumerate(new ExternalRows?[] { null, new() })));
            Assert.Same(ExternalRows.Arena, Assert.Single(NativeBattleStorageGraphViews.Enumerate(new[] { new WrappedExternalRows(new()) })));
            Assert.Same(ExternalRows.Arena, Assert.Single(NativeBattleStorageGraphViews.Enumerate(ImmutableList.Create(new WrappedExternalRows(new())))));
        }
        finally
        {
            ExternalRows.Arena = null;
        }
    }

    private sealed record ValueRows(ImmutableArray<uint?> NullableWords, PositionRow[] Positions);
    private sealed record ObservationRow(string Phase, int Offset, uint Instruction, uint? Register);
    private sealed record ImmutableRows(ImmutableList<ObservationRow> Rows);
    private sealed record MixedRows(ImmutableList<ObservationRow> History, ArenaRow First, ArenaRow Second);
    private sealed record CarrierRows(ImmutableList<ExternalCarrier> Rows);
    private sealed record ExternalCarrier : INativeBattleArenaStorageNode
    {
        internal static NativeBattleEffectArena? Arena { get; set; }
        NativeBattleEffectArena? INativeBattleArenaStorageNode.SnapshotArena => Arena;
    }
    private readonly record struct PositionRow(int X, int Y, int Z);
    private readonly record struct ArenaRow(NativeBattleEffectArena Arena);
    private readonly record struct WrappedRow(ArenaRow Value);
    private sealed record WrappedRows(ImmutableArray<WrappedRow?> Rows);
    private readonly record struct WrappedExternalRows(ExternalRows Rows);

    private sealed class TaggedRows<TTag>(ArenaRow[] rows) : IEnumerable<ArenaRow>
    {
        public IEnumerator<ArenaRow> GetEnumerator() => ((IEnumerable<ArenaRow>)rows).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private readonly struct ExternalRows : IEnumerable<ArenaRow>
    {
        internal static NativeBattleEffectArena? Arena { get; set; }
        public IEnumerator<ArenaRow> GetEnumerator()
        {
            yield return new(Arena!);
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
