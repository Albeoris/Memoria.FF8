using System.Buffers.Binary;
using static Memoria.FF8.Runtime.NativeBattleEffect140Controller;
using static Memoria.FF8.Runtime.Tests.NativeBattleEffect140LowerFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleEffect140ReadAllocationTests
{
    [Fact]
    public void Scalar_reads_preserve_signed_values_unknownness_aliases_and_transaction_routes()
    {
        NativeBattleEffectArena owner = NativeBattleEffectArena.Clear().Write(3, [0x00, 0x80, 0xFF, 0xFF, 0xFF, 0x7F]);
        NativeBattleEffectArena alias = NativeBattleEffectArena.BorrowWorking(owner.Working, 0, owner.LogicalLength);
        Assert.Equal(short.MinValue, NativeBattleEffect140Fields.S(alias, 3));
        Assert.Equal(-1, NativeBattleEffect140Fields.S(alias, 5));
        Assert.Equal(short.MaxValue, NativeBattleEffect140Fields.S(alias, 7));
        Assert.Equal(BinaryPrimitives.ReadUInt32LittleEndian(owner.Read(3, 4)), NativeBattleEffect140Fields.U(alias, 3));
        using (NativeBattleEffectArenaTransaction transaction = new(owner))
        {
            transaction.View.WriteUInt32(3, 0x80000000);
            Assert.Equal(0x80000000u, NativeBattleEffect140Fields.U(alias, 3));
            Assert.Equal(int.MinValue, NativeBattleEffect140Fields.I(alias, 3));
            transaction.Freeze();
        }
        Assert.Equal(0x80000000u, NativeBattleEffect140Fields.U(owner, 3));
        owner.MarkUnknown(4, 1);
        SameFailure(() => BinaryPrimitives.ReadUInt32LittleEndian(owner.Read(3, 4)), () => NativeBattleEffect140Fields.U(alias, 3));
        SameFailure(() => BinaryPrimitives.ReadInt16LittleEndian(owner.Read(3, 2)), () => NativeBattleEffect140Fields.S(alias, 3));
        SameFailure(() => owner.Read(owner.LogicalLength - 3, 4), () => NativeBattleEffect140Fields.U(alias, owner.LogicalLength - 3));
        SameFailure(() => owner.Read(-1, 2), () => NativeBattleEffect140Fields.S(alias, -1));
    }

    [Fact]
    public void Frozen_scalar_views_and_disposed_transactions_keep_the_existing_read_contract()
    {
        NativeBattleEffectArena owner = NativeBattleEffectArena.Clear().Write(0, [0x00, 0x80, 0xFF, 0xFF, 0xFF, 0x7F]);
        NativeBattleEffectArena frozen = owner.Capture();
        owner.WriteUInt16(0, 7);
        Assert.Equal(short.MinValue, NativeBattleEffect140Fields.S(frozen, 0));
        Assert.Equal(new NativeBattleVector(short.MinValue, -1, short.MaxValue), NativeBattleEffect140Fields.Vector(frozen, 0));
        NativeBattleEffectArenaTransaction transaction = new(owner);
        NativeBattleEffectArena view = transaction.View;
        transaction.Dispose();
        SameFailure(() => view.Read(0, 2), () => NativeBattleEffect140Fields.S(view, 0));
    }

    [Fact]
    public void Warm_scalar_reads_allocate_no_result_arrays()
    {
        NativeBattleEffectArena arena = NativeBattleEffectArena.Clear().Write(0, [0xFF, 0xFF, 0x00, 0x80]);
        for (int index = 0; index < 64; index++)
        {
            _ = NativeBattleEffect140Fields.U(arena, 0);
            _ = NativeBattleEffect140Fields.S(arena, 0);
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        uint checksum = 0;
        for (int index = 0; index < 10_000; index++)
        {
            checksum ^= NativeBattleEffect140Fields.U(arena, 0);
            checksum ^= unchecked((uint)NativeBattleEffect140Fields.S(arena, 0));
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0u, checksum);
        Assert.InRange(allocated, 0, 64);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(56)]
    [InlineData(1025)]
    public void Staging_reads_return_detached_bytes_and_keep_current_knownness(int length)
    {
        const uint address = NativeBattleTemporaryMemory.Address;
        NativeBattleEffect140Frame frame = Frame();
        byte[] source = Enumerable.Range(0, length).Select(index => (byte)(index * 17)).ToArray();
        frame.Staging!.Write(address, source);
        byte[] expected = ReadBytes(frame, address, length).Read(0, length);
        byte[] held = ReadData(frame, address, length);
        Assert.Equal(expected, held);
        byte[] next = ReadData(frame, address, length);
        Assert.NotSame(held, next);
        frame.Staging.Write(address, Enumerable.Repeat((byte)0xA7, length).ToArray());
        Assert.Equal(source, held);
        Assert.Equal(source, next);
        Assert.Equal(ReadBytes(frame, address, length).Read(0, length), ReadData(frame, address, length));
        frame.Staging.MarkUnknown(address + (uint)(length - 1), 1);
        SameFailure(() => ReadBytes(frame, address, length).Read(0, length), () => ReadData(frame, address, length));
    }

    [Fact]
    public void Address_dispatch_preserves_pool_common_crossing_and_empty_or_invalid_requests()
    {
        const uint common = 0x20DFAB8;
        NativeBattleEffect140Frame frame = Frame();
        frame.Staging!.Write(common, Enumerable.Repeat((byte)0xAA, 128).ToArray());
        frame.Memory.Arena!.Write(0, Enumerable.Repeat((byte)0xBB, 128).ToArray());
        NativeBattleEffectTaskPool pool = NativeBattleEffectTaskPool.Initialize(0x2517AD8, common + 32, 28, 1);
        pool = pool.WriteSlot(0, pool.Slots[0].WriteDword(12, 0x44332211));
        frame = frame with { Effect = frame.Effect with { Pools = [pool] } };
        Assert.Equal(new byte[] { 0x11, 0x22, 0x33, 0x44 }, ReadData(frame, common + 44, 4));
        foreach ((uint address, int length) in new (uint, int)[] { (common + 8, 4), (common + 28, 8), (common + 56, 8), (uint.MaxValue, 0), (uint.MaxValue - 1, 4), (common, -1), (common, NativeBattleEffectArena.Length + 1) })
        {
            Exception? expected = Record.Exception(() => ReadBytes(frame, address, length).Read(0, length));
            if (expected is null)
            {
                Assert.Equal(ReadBytes(frame, address, length).Read(0, length), ReadData(frame, address, length));
            }
            else
            {
                Exception actual = Assert.IsAssignableFrom<Exception>(Record.Exception(() => ReadData(frame, address, length)));
                Assert.Equal(expected.GetType(), actual.GetType());
                Assert.Equal(expected.Message, actual.Message);
            }
        }
    }

    private static void SameFailure(Action before, Action after)
    {
        Exception expected = Assert.IsAssignableFrom<Exception>(Record.Exception(before));
        Exception actual = Assert.IsAssignableFrom<Exception>(Record.Exception(after));
        Assert.Equal(expected.GetType(), actual.GetType());
        Assert.Equal(expected.Message, actual.Message);
    }
}
