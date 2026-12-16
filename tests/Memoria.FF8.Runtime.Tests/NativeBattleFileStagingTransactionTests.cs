using System.Collections.Immutable;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleFileStagingTransactionTests
{
    [Fact]
    public void Unknown_large_reads_refuse_before_allocating_the_requested_extent()
    {
        NativeBattleFileStaging source = NativeBattleFileStaging.Unknown().Write(NativeBattleFileStaging.Address, [1]);
        using NativeBattleFileStagingTransaction transaction = new(source);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<NotSupportedException>(() => transaction.View.Read(NativeBattleFileStaging.Address, 100_000_000));
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Assert.True(allocated < 1024 * 1024, $"Unobserved read allocated {allocated} bytes before refusing.");
        Assert.Throws<NotSupportedException>(() => transaction.View.Read(NativeBattleFileStaging.Address - 1, 0));
    }

    [Fact]
    public void KnownTransactionReadAllocatesOnlyTheDetachedPayload()
    {
        const int length = 128 * 1024;
        uint address = NativeBattleFileStaging.Address;
        NativeBattleFileStaging source = NativeBattleFileStaging.Unknown().Write(address, new byte[length]);
        using NativeBattleFileStagingTransaction transaction = new(source);
        transaction.View.Write(address + 4095, [3, 5]);
        transaction.View.Read(address, length);
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] data = transaction.View.Read(address, length);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.InRange(allocated, length, length + 1024);
        Assert.Equal(3, data[4095]);
        Assert.Equal(5, data[4096]);
        data[4096] = 9;
        Assert.Equal(5, transaction.View.ReadByte(address + 4096));
    }

    [Fact]
    public void Read_only_pages_do_not_publish_unknown_gaps_or_change_the_original_storage()
    {
        uint address = NativeBattleFileStaging.Address;
        NativeBattleFileStaging source = NativeBattleFileStaging.Unknown().Write(address + 2, [1, 2, 3, 4]).Write(address + 8194, [9]);
        using NativeBattleFileStagingTransaction transaction = new(source);
        (byte[] data, bool[] known) = transaction.View.ReadSnapshot(address, 9000);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, data.AsSpan(2, 4).ToArray());
        Assert.True(known[8194]);
        Assert.False(known[8193]);
        NativeBattleFileStaging unchanged = transaction.Freeze(transaction.View);
        Assert.Equal(SnapshotJson(source), SnapshotJson(unchanged));
        NativeBattleFileStaging current = transaction.View.Write(address + 3, [7]);
        Assert.Equal(new byte[] { 1, 7, 3, 4 }, current.Read(address + 2, 4));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, source.Read(address + 2, 4));
        NativeBattleFileStaging published = transaction.Freeze(current);
        Assert.Throws<NotSupportedException>(() => published.Read(address + 8193, 2));
    }

    [Fact]
    public void Ordered_stores_are_immediately_visible_to_callbacks_and_freeze_preserves_prior_publications()
    {
        uint address = NativeBattleFileStaging.Address;
        NativeBattleFileStaging source = NativeBattleFileStaging.Unknown().Write(address, new byte[16000]);
        using NativeBattleFileStagingTransaction transaction = new(source);
        NativeBattleFileStaging current = transaction.View.Write(address + 4094, [1, 2, 3, 4]);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, current.Read(address + 4094, 4));
        Assert.Equal(new byte[4], source.Read(address + 4094, 4));
        current = current.MarkUnknown(address + 4096, 1);
        Assert.Throws<NotSupportedException>(() => current.Read(address + 4094, 4));
        (byte[] data, bool[] known) = current.ReadSnapshot(address + 4094, 4);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, data);
        Assert.Equal(new[] { true, true, false, true }, known);
        NativeBattleFileStaging first = NativeBattleStorageSnapshots.Capture(transaction.Freeze(current));
        current = current.Write(address + 4096, [8]);
        NativeBattleFileStaging second = transaction.Freeze(current);
        Assert.Throws<NotSupportedException>(() => first.Read(address + 4096, 1));
        Assert.Equal(new byte[] { 1, 2, 8, 4 }, second.Read(address + 4094, 4));
        NativeBattleFileStaging restored = NativeBattleStorageSnapshots.Restore(JsonSerializer.Deserialize<NativeBattleFileStaging>(SnapshotJson(second))!);
        Assert.Equal(second.Read(address, 16000), restored.Read(address, 16000));
        Assert.Throws<InvalidOperationException>(() => SnapshotJson(current));
    }

    [Fact]
    public void Rebased_overlapping_copies_and_pointer_metadata_match_immutable_memory()
    {
        uint address = NativeBattleFileStaging.Address;
        NativeBattleFileStaging source = NativeBattleFileStaging.Unknown().Write(address, new byte[10000]);
        using NativeBattleFileStagingTransaction transaction = new(source);
        NativeBattleFileStaging expected = Apply(NativeBattleStorageSnapshots.Restore(NativeBattleStorageSnapshots.Capture(source)));
        NativeBattleFileStaging actual = transaction.Freeze(Apply(transaction.View));
        Assert.Equal(expected.BaseAddress, actual.BaseAddress);
        Assert.Equal(expected.ResourcePointers, actual.ResourcePointers);
        (byte[] expectedData, bool[] expectedKnown) = expected.ReadSnapshot(address - 11, 10011);
        (byte[] actualData, bool[] actualKnown) = actual.ReadSnapshot(address - 11, 10011);
        Assert.Equal(expectedKnown, actualKnown);
        Assert.Equal(expectedData, actualData);

        NativeBattleFileStaging Apply(NativeBattleFileStaging memory)
        {
            memory = memory.Write(address - 11, [7, 8]).Write(address + 4094, [1, 2, 3, 4, 5, 6]);
            memory = memory.MarkUnknown(address + 4096, 2).CopyMemory(address + 4094, address + 4095, 6);
            NativeBattleResourcePointer pointer = new(null, null) { CpuRow = 1 };
            memory = memory.WriteResourcePointer(address + 8190, pointer);
            Assert.Equal(pointer, memory.ReadResourcePointer(address + 8190));
            memory = memory.Write(address + 8191, [1, 2]);
            Assert.False(memory.ResourcePointers.ContainsKey(address + 8190));
            return memory.WriteResourcePointer(address + 32, new(null, address + 4094));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(64)]
    public void Private_copy_invalidates_only_overlapping_pointer_starts_across_layers(int unrelatedPointers)
    {
        uint address = NativeBattleFileStaging.Address;
        uint destination = address + 4095;
        NativeBattleFileStaging source = NativeBattleFileStaging.Unknown().Write(address, [1, 2, 3, 4]);
        for (uint index = 0; index < unrelatedPointers; index++)
        {
            source.SetResourcePointerMetadata(address + 64 + index * 4, null);
        }
        source.SetResourcePointerMetadata(destination - 4, null);
        source.SetResourcePointerMetadata(destination - 3, null);
        source.SetResourcePointerMetadata(destination + 4, null);
        using NativeBattleFileStagingTransaction parent = new(source);
        NativeBattleResourcePointer shadow = new(null, null) { CpuRow = 1 };
        parent.View.SetResourcePointerMetadata(destination - 3, shadow);
        parent.View.SetResourcePointerMetadata(destination, null);
        using NativeBattleFileStagingTransaction child = NativeBattleFileStagingTransaction.CreatePrivateChild(parent.View);
        child.View.SetResourcePointerMetadata(destination + 3, null);
        child.BeginCheckpoint();
        child.View.CopyMemory(address, destination, 4);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, child.View.Read(destination, 4));
        Assert.False(child.TryGetPointer(destination - 3, out _));
        Assert.False(child.TryGetPointer(destination, out _));
        Assert.False(child.TryGetPointer(destination + 3, out _));
        Assert.Equal(unrelatedPointers + 2, child.View.ResourcePointers.Count);
        Assert.Equal(shadow, parent.View.ReadResourcePointer(destination - 3));
        child.RollbackCheckpoint();
        Assert.Equal(shadow, child.View.ReadResourcePointer(destination - 3));
        Assert.True(child.TryGetPointer(destination, out _));
        Assert.True(child.TryGetPointer(destination + 3, out _));

        child.Freeze(child.View.CopyMemory(address, destination, 4));
        NativeBattleFileStaging published = parent.Freeze(parent.View);
        Assert.Equal(unrelatedPointers + 2, published.ResourcePointers.Count);
        Assert.True(published.TryGetResourcePointerMetadata(destination - 4, out _));
        Assert.True(published.TryGetResourcePointerMetadata(destination + 4, out _));
        Assert.Equal(0x04030201u, published.ReadResourcePointer(destination)!.StagingAddress);
    }

    [Fact]
    public void Child_invalidation_keeps_an_inherited_deletion_when_the_parent_restores_a_pointer()
    {
        uint address = NativeBattleFileStaging.Address;
        NativeBattleFileStaging source = NativeBattleFileStaging.Unknown();
        for (uint index = 0; index < 16; index++)
        {
            source.SetResourcePointerMetadata(address + index * 4, null);
        }
        using NativeBattleFileStagingTransaction parent = new(source);
        parent.View.InvalidateResourcePointers(address, 1);
        using NativeBattleFileStagingTransaction child = NativeBattleFileStagingTransaction.CreatePrivateChild(parent.View);
        child.View.InvalidateResourcePointers(address + 3, 1);
        parent.View.SetResourcePointerMetadata(address, null);
        Assert.True(parent.TryGetPointer(address, out _));
        Assert.False(child.TryGetPointer(address, out _));
        child.Freeze(child.View);
        Assert.False(parent.TryGetPointer(address, out _));
    }

    [Theory]
    [InlineData(0u, 0u)]
    [InlineData(NativeBattleFileStaging.Address, NativeBattleFileStaging.Address + int.MaxValue - 1)]
    public void Scalar_pointer_invalidation_handles_the_lowest_and_highest_staging_offsets(uint origin, uint address)
    {
        NativeBattleFileStaging source = new([]) { BaseAddress = origin };
        uint pointer = address == 0 ? 0 : address - 3;
        for (uint index = 1; index <= 16; index++)
        {
            source.SetResourcePointerMetadata(origin + index * 4, null);
        }
        source.SetResourcePointerMetadata(pointer, null);
        using NativeBattleFileStagingTransaction transaction = new(source);
        transaction.View.Write(address, [42]);
        Assert.False(transaction.TryGetPointer(pointer, out _));
        Assert.Equal(16, transaction.View.ResourcePointers.Count);
    }

    [Fact]
    public void Thousands_of_ordered_scratch_stores_publish_once_without_resource_image_copies()
    {
        uint address = NativeBattleFileStaging.Address;
        NativeBattleFileStaging source = new([new(0, ImmutableArray.CreateRange(new byte[1024 * 1024]))]);
        NativeBattleFileStaging original = NativeBattleStorageSnapshots.Capture(source);
        using NativeBattleFileStagingTransaction transaction = new(source);
        NativeBattleFileStaging current = transaction.View;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 4096; index++)
        {
            current = current.Write(address + 128, BitConverter.GetBytes(index));
        }
        current = transaction.Freeze(current);
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Assert.True(allocated < 4 * 1024 * 1024, $"Private scratch stores allocated {allocated} bytes.");
        Assert.Equal(4095, BitConverter.ToInt32(current.Read(address + 128, 4)));
        Assert.Equal(new byte[4], original.Read(address + 128, 4));
    }

    [Fact]
    public void Failed_private_pass_does_not_publish_and_disposed_views_refuse_access()
    {
        NativeBattleFileStaging source = NativeBattleFileStaging.Unknown().Write(NativeBattleFileStaging.Address, [1]);
        NativeBattleFileStaging? escaped = null;
        Assert.Throws<InvalidDataException>((Action)(() =>
        {
            using NativeBattleFileStagingTransaction transaction = new(source);
            escaped = transaction.View.Write(NativeBattleFileStaging.Address, [9]);
            throw new InvalidDataException("Private pass failed before publication.");
        }));
        Assert.Equal(new byte[] { 1 }, source.Read(NativeBattleFileStaging.Address, 1));
        Assert.Throws<ObjectDisposedException>(() => escaped!.Read(NativeBattleFileStaging.Address, 1));
        Assert.Throws<ObjectDisposedException>(() => escaped!.Write(NativeBattleFileStaging.Address, [2]));
    }
    private static string SnapshotJson<T>(T value) => JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(value));
}
