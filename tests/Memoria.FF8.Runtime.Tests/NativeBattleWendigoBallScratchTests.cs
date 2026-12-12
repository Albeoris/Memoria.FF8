using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleWendigoBallScratchTests
{
    [Theory]
    [InlineData(false, 513)]
    [InlineData(false, 1663)]
    [InlineData(true, 1049)]
    [InlineData(true, 1663)]
    [Trait("Category", "GameplayRegression")]
    public void Full_selected_vertex_publication_preserves_native_bytes_and_adjacent_descriptor(bool shoot, int vertices)
    {
        uint start = shoot ? 0x2672DF0u : 0x2690BE8u;
        uint descriptor = shoot ? 0x267AC68u : 0x2698A60u;
        int offset = checked((int)(start - NativeBattleWendigoController.ModuleBase(shoot)));
        ImmutableArray<NativeBattleEffectTaskPool> pools = InitializedPools(shoot);
        int nativeLength = NativeBattleWendigoBallScratch.OwnedLength(start, descriptor, pools);
        Assert.Equal(0x7D00, nativeLength);
        Assert.True(NativeBattleWendigoController.ModuleLength(shoot) - offset + (shoot ? 0x834 : 0x16A8) <= nativeLength + 0x2000);
        int descriptorOffset = checked((int)(descriptor - start));
        byte[] seed = Enumerable.Range(0, nativeLength + 0x2000).Select(index => (byte)(index % 251)).ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(seed.AsSpan(descriptorOffset + 4), start);
        NativeBattleEffectArena module = NativeBattleEffectArena.Clear().Write(offset, seed);
        NativeBattleEffectArena legacy = NativeBattleEffectArena.Clear().Write(offset, seed);
        for (int vertex = 0; vertex < vertices; vertex++)
        {
            NativeBattleVector point = new(unchecked((short)vertex), unchecked((short)-vertex), 123);
            NativeBattleModuleProjectedVertex projected = new((uint)vertex, checked((ushort)(vertex + 100)), 0);
            module = NativeBattleWendigoBallScratch.PublishVertex(module, offset, nativeLength, vertex, point, projected);
            legacy = Legacy(legacy, offset + vertex * 20, point, projected);
        }
        AssertSnapshotEqual(legacy, module, offset, nativeLength);
        Assert.Equal(seed.AsSpan(nativeLength).ToArray(), module.Read(offset + nativeLength, 0x2000));
        Assert.Equal(start, BinaryPrimitives.ReadUInt32LittleEndian(module.Read(offset + descriptorOffset + 4, 4)));
        if (vertices > 1619)
        {
            Assert.NotEqual(start, BinaryPrimitives.ReadUInt32LittleEndian(legacy.Read(offset + descriptorOffset + 4, 4)));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(9)]
    [InlineData(13)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(19)]
    public void Partial_last_row_preserves_byte_ownership_and_unknown_masks(int nativeLength)
    {
        byte[] sentinel = Enumerable.Repeat((byte)0xA5, 40).ToArray();
        NativeBattleEffectArena module = NativeBattleEffectArena.Clear().Write(100, sentinel);
        NativeBattleVector point = new(-1, 2, -3);
        NativeBattleModuleProjectedVertex projected = new(0xAABBCCDD, 0x5678, 0);
        NativeBattleEffectArena legacy = Legacy(NativeBattleEffectArena.Clear().Write(100, sentinel), 100, point, projected);
        module = NativeBattleWendigoBallScratch.PublishVertex(module, 100, nativeLength, 0, point, projected);
        AssertSnapshotEqual(legacy, module, 100, nativeLength);
        Assert.Equal(sentinel.AsSpan(nativeLength).ToArray(), module.Read(100 + nativeLength, sentinel.Length - nativeLength));
    }

    [Fact]
    public void Out_of_prefix_vertex_does_not_allocate_an_overflow_owner_or_change_other_module_bytes()
    {
        NativeBattleEffectArena module = NativeBattleEffectArena.Clear().Write(100, new byte[40]);
        Assert.Same(module, NativeBattleWendigoBallScratch.PublishVertex(module, 100, 16, 1, default, new(1, 2, 0)));
        Assert.Throws<InvalidDataException>(() => NativeBattleWendigoBallScratch.PublishVertex(module, -1, 16, 0, default, new(0, 0, 0)));
        Assert.Throws<InvalidDataException>(() => NativeBattleWendigoBallScratch.PublishVertex(module, 100, -1, 0, default, new(0, 0, 0)));
    }

    [Fact]
    public void Packet_consumer_keeps_selected_vertices_beyond_the_physical_prefix()
    {
        NativeBattleModuleProjectedVertex[] projected = Enumerable.Repeat(new NativeBattleModuleProjectedVertex(0, 64, 0), 1663).ToArray();
        projected[1660] = new(Screen(-10, -10), 64, 0);
        projected[1661] = new(Screen(10, -10), 64, 0);
        projected[1662] = new(Screen(-10, 10), 64, 0);
        byte[] polygon = new byte[16];
        for (int corner = 0; corner < 3; corner++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(polygon.AsSpan(corner * 2), checked((ushort)(1660 + corner)));
        }
        NativeBattleGfGeometryBatch batch = NativeBattleWendigoBallGeometry.Packets([new(false, polygon.ToImmutableArray())], projected.ToImmutableArray(), 0x808080);
        NativeBattleGfGeometryAttempt attempt = Assert.Single(batch.Attempts);
        NativeBattleGeometryPrimitive primitive = Assert.IsType<NativeBattleGeometryPrimitive>(attempt.Primitive);
        Assert.Equal(32, batch.AllocationBytes);
        for (int corner = 0; corner < 3; corner++)
        {
            Assert.Equal(projected[1660 + corner].Screen, primitive.Words[2 + corner * 2]);
        }
    }

    private static uint Screen(short x, short y) => unchecked((ushort)x) | unchecked((uint)y << 16);

    private static ImmutableArray<NativeBattleEffectTaskPool> InitializedPools(bool shoot)
    {
        // Initialize's complete addressed allocations, deliberately reversed to avoid an ordering assumption.
        ImmutableArray<NativeBattleEffectTaskPool> pools =
        [
            NativeBattleEffectTaskPool.Initialize(shoot ? 0x266CB60u : 0x268F288u, shoot ? 0x266CA98u : 0x268F1C0u, 0x64, 2),
            NativeBattleEffectTaskPool.Initialize(shoot ? 0x267AAF0u : 0x26988E8u, shoot ? 0x267AB00u : 0x26988F8u, 0x58, 4),
            NativeBattleEffectTaskPool.Initialize(shoot ? 0x2672DE0u : 0x2690BD8u, shoot ? 0x26725F0u : 0x26903E8u, 0x2A4, 3),
            NativeBattleEffectTaskPool.Initialize(shoot ? 0x266CB70u : 0x268F298u, shoot ? 0x266CB80u : 0x268F2A8u, shoot ? (ushort)0x1FC : (ushort)0xDC, shoot ? (ushort)40 : (ushort)20)
        ];
        if (shoot)
        {
            pools = pools.Add(NativeBattleEffectTaskPool.Initialize(0x26725D8, 0x2671AE8, 0x118, 10));
        }
        return pools.Reverse().ToImmutableArray();
    }

    private static void AssertSnapshotEqual(NativeBattleEffectArena expected, NativeBattleEffectArena actual, int offset, int length)
    {
        var first = expected.ReadSnapshot(offset, length);
        var second = actual.ReadSnapshot(offset, length);
        Assert.Equal(first.Data, second.Data);
        Assert.Equal(first.Known, second.Known);
    }

    private static NativeBattleEffectArena Legacy(NativeBattleEffectArena module, int offset, NativeBattleVector point, NativeBattleModuleProjectedVertex projected)
    {
        byte[] bytes = new byte[16];
        BinaryPrimitives.WriteInt16LittleEndian(bytes, point.X);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(2), point.Y);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(4), point.Z);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), projected.Screen);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), projected.Depth);
        return module.Write(offset, bytes.AsSpan(0, 6)).MarkUnknown(offset + 6, 2).Write(offset + 8, bytes.AsSpan(8));
    }
}

