using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleLogicalTraversalAllocationTests
{
    [Fact]
    public void EqualRootIndicesInDifferentBanksRemainDistinctAndTheirActualCycleStillFails()
    {
        NativeBattlePrimitiveReference first = new("20DFAB8", 0, 0);
        NativeBattlePrimitiveReference second = new("20DFAB8", 0, 16);
        NativeBattleLogicalOrdering source = NativeBattleLogicalOrdering.Clear();
        source = NativeBattleOrderingTestFixture.Frozen(source, data => data with
        {
            Table = data.Table.SetItem(source.Table.Length - 1, new(false, 0)).SetItem(0, new(true, 0)),
            OtherTable = data.OtherTable!.Value.SetItem(0, new(true, 1)),
            Proxies = [new(first, 0, [], null) { NextHigh22 = 1 }, new(second, 0, [], null) { NextHigh22 = 255 }],
            Packets = [new(first, Tile(1), new(false, 0)) { NextTableBuffer = 1 }, new(second, Tile(2), new(false, -1)) { NextTableBuffer = 0 }]
        });
        Assert.Equal(new[] { first, second }, source.Traverse(Lengths()).Select(command => command.Packet));
        NativeBattleLogicalOrdering cyclic = NativeBattleOrderingTestFixture.Frozen(source, data => data with
        {
            Proxies = data.Proxies.SetItem(1, source.Proxies[1] with { NextHigh22 = 1 }),
            Packets = data.Packets.SetItem(1, source.Packets[1] with { Next = new(false, 0) })
        });
        Assert.Contains("link cycle", Assert.Throws<InvalidDataException>(() => cyclic.Traverse(Lengths())).Message);
    }

    [Fact]
    public void RootProxyAndAddressedCyclesKeepTheirOwnVisitedIdentities()
    {
        NativeBattleLogicalOrdering roots = NativeBattleLogicalOrdering.Clear();
        roots = NativeBattleOrderingTestFixture.Frozen(roots, data => data with { Table = data.Table.SetItem(data.Table.Length - 1, new(false, data.Table.Length - 1)) });
        Assert.Contains("link cycle", Assert.Throws<InvalidDataException>(() => roots.Traverse(Lengths())).Message);
        NativeBattlePrimitiveReference reference = new("20DFAB8", 0, 0);
        NativeBattleLogicalOrdering proxy = NativeBattleLogicalOrdering.Clear().Prepend(17, reference, Tile(1), 0, []).Prepend(17, reference, Tile(2), 0, []);
        Assert.Contains("link cycle", Assert.Throws<InvalidDataException>(() => proxy.Traverse(Lengths())).Message);
        uint address = NativeBattleEffectNodeMemory.ArenaAddress;
        int reads = 0;
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => NativeBattleLogicalOrdering.Clear().Traverse(Lengths(), initialOrderingAddress: address, readAddressedRoot: current =>
        {
            Assert.Equal(address, current);
            reads++;
            return new(address, 17);
        }));
        Assert.Contains("addressed-root link cycle", error.Message);
        Assert.Equal(1, reads);
    }

    [Fact]
    public void PhysicalAliasesRereadBothCurrentHeadersAndPayloadsWithoutChangingEarlierCommands()
    {
        NativeBattlePrimitiveReference reference = new("off_B6D070", 1, 0);
        NativeBattleLogicalOrdering source = NativeBattleLogicalOrdering.Clear().Prepend(17, reference, Tile(1), 0, []).ResetAfterDraw45D080();
        source = NativeBattleOrderingTestFixture.Frozen(source, data => data with { Proxies = data.Proxies.SetItem(0, data.Proxies[0] with { Packet = new("off_B6D070", 0, 114688) }) });
        byte[] physical = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(physical, 0x03000000 | ((0x1D8E058u + 16 * 4) & 0xFFFFFF));
        BinaryPrimitives.WriteUInt32LittleEndian(physical.AsSpan(4), 0x62010203);
        BinaryPrimitives.WriteUInt32LittleEndian(physical.AsSpan(12), 0xABCD1234);
        List<int> reads = [];
        NativeBattleLogicalCommand first = Assert.Single(source.Traverse(Lengths(), Read));
        BinaryPrimitives.WriteUInt32LittleEndian(physical.AsSpan(4), 0x62040506);
        NativeBattleLogicalCommand second = Assert.Single(source.Traverse(Lengths(), Read));
        physical.AsSpan().Clear();
        Assert.Equal(new[] { 4, 16, 4, 16 }, reads);
        Assert.Equal(0x62010203u, first.Words[0]);
        Assert.Equal(0x62040506u, second.Words[0]);
        Assert.Equal(0xABCD1234u, first.Words[2]);
        Assert.Equal(0x62000001u, source.Packets[0].Words[1]);

        byte[] Read(NativeBattlePrimitiveReference selected, int length)
        {
            Assert.Equal(reference, selected);
            reads.Add(length);
            return physical.AsSpan(0, length).ToArray();
        }
    }

    [Fact]
    public void MissingOwnersAndDuplicatePacketValidationRetainTheirFailureBoundaries()
    {
        NativeBattleLogicalOrdering source = NativeBattleLogicalOrdering.Clear();
        NativeBattleLogicalOrdering missingProxy = NativeBattleOrderingTestFixture.Frozen(source, data => data with { Table = data.Table.SetItem(data.Table.Length - 1, new(true, 0)) });
        Assert.Contains("missing proxy", Assert.Throws<InvalidDataException>(() => missingProxy.Traverse(Lengths())).Message);
        NativeBattlePrimitiveReference reference = new("20DFAB8", 0, 0);
        NativeBattleLogicalOrdering missingPacket = NativeBattleOrderingTestFixture.Frozen(missingProxy, data => data with { Proxies = [new(reference, 0, [], null)] });
        Assert.Contains("unobserved", Assert.Throws<NotSupportedException>(() => missingPacket.Traverse(Lengths())).Message);
        NativeBattleLogicalPacket packet = new(reference, Tile(1), new(false, -1));
        NativeBattleLogicalOrdering duplicate = NativeBattleOrderingTestFixture.Frozen(source, data => data with { Packets = [packet, packet], TableBuffer = null });
        Assert.Throws<ArgumentException>(() => duplicate.Traverse(Lengths()));
    }

    [Fact]
    public void EmptyBoundedRootWalkDoesNotAllocateAHeapVisitedSetPerDisplay()
    {
        NativeBattleLogicalOrdering source = NativeBattleLogicalOrdering.Clear();
        ImmutableArray<byte> lengths = Lengths();
        _ = source.Traverse(lengths);
        long before = GC.GetAllocatedBytesForCurrentThread();
        int commands = 0;
        for (int callback = 0; callback < 100; callback++)
        {
            commands += source.Traverse(lengths).Length;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, commands);
        Assert.True(allocated < 64 * 1024, $"Bounded root walks allocated {allocated} bytes.");
    }

    [Fact]
    public void ShortenedPageReleasesRemovedOwnersButKeepsEarlierFullPages()
    {
        NativeBattleCommandPages<int>.Builder builder = new();
        for (int index = 0; index < 512; index++)
        {
            builder.Add(index);
        }
        var full = builder.Publish(default, static (a, b) => a == b);
        builder.Reset();
        for (int index = 0; index < 257; index++)
        {
            builder.Add(index);
        }
        var shorter = builder.Publish(full, static (a, b) => a == b);
        builder.Reset();

        Assert.True(new ReadOnlySpan<int>(in full[0]).Overlaps(new ReadOnlySpan<int>(in shorter[0])));
        Assert.False(new ReadOnlySpan<int>(in full[256]).Overlaps(new ReadOnlySpan<int>(in shorter[256])));
        Assert.Equal(256, shorter[256]);
        Assert.Equal(511, full[511]);
    }

    [Fact]
    public void RepeatedModelOrderingReusesPagesAndKeepsPublishedRowsIndependent()
    {
        const int count = 520;
        NativeBattleModelPrimitiveBatch.Builder batch = new();
        int emission = batch.BeginEmission(new("ally", null, null, default, false, false));
        var packets = ImmutableArray.CreateBuilder<NativeBattlePrimitiveReference>(count);
        for (int index = 0; index < count; index++)
        {
            batch.AddRaw(41, [0x04000000, 0x20000000u + (uint)index, 0, 8, 8 << 16], [50, 60, 70, 0], [], [], default, emission);
            packets.Add(new("off_B6D070", 0, 20 * index));
        }
        NativeBattlePlacedModelPrimitives placed = new(batch.Freeze(), packets.MoveToImmutable(), null, null);
        using NativeBattleLogicalOrdering.Builder writer = new(NativeBattleLogicalOrdering.Clear());
        for (int row = 0; row < count; row++)
        {
            writer.PrependPlacedModel(placed, row);
        }
        NativeBattleLogicalOrdering ordering = writer.ToImmutable();
        ImmutableArray<uint> empty = new uint[256].ToImmutableArray();
        NativeBattlePrimitiveTables tables = new(Lengths().SetItem(0x20, 4), new byte[256].ToImmutableArray(), empty, empty.SetItem(0x20, 1), empty);
        NativeBattlePrimitiveDrawMode mode = new(0);
        NativeBattleOrderingWorkspace workspace = new();
        NativeBattleResolvedCommandList held = Execute(mode, default);
        Assert.Equal(count, held.Length);
        var current = held;
        for (int index = 0; index < 16; index++)
        {
            current = Execute(mode, current);
        }
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 32; index++)
        {
            current = Execute(mode, current);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(0, bytes);
        Assert.Equal(held, current);

        NativeBattlePrimitiveDrawMode changed = new(1);
        NativeBattleResolvedCommandList next = Execute(changed, current);
        for (int index = 0; index < count; index++)
        {
            Assert.Same(mode, held[index].DrawMode);
            Assert.Same(changed, next[index].DrawMode);
            Assert.Equal(0x20000000u + count - 1 - (uint)index, held[index].Command.WordSpan[0]);
            Assert.Equal(held[index].Command.WordSpan[0], next[index].Command.WordSpan[0]);
        }

        NativeBattleResolvedCommandList Execute(NativeBattlePrimitiveDrawMode input, NativeBattleResolvedCommandList previous)
        {
            return NativeBattleLogicalPasses.ExecuteAdmitted(ordering, tables, input, 0, null, null, null, workspace, previous).Commands;
        }
    }

    private static ImmutableArray<uint> Tile(uint value) => [0x03000000, 0x62000000 | value, 0, 1];

    private static ImmutableArray<byte> Lengths()
    {
        byte[] lengths = new byte[256];
        lengths[0x62] = 3;
        return lengths.ToImmutableArray();
    }
}
