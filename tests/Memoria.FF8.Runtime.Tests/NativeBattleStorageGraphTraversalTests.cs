using System.Collections;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleStorageGraphTraversalTests
{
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
        }
        finally
        {
            ExternalRows.Arena = null;
        }
    }

    private sealed record ValueRows(ImmutableArray<uint?> NullableWords, PositionRow[] Positions);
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
