using System.Buffers.Binary;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleCinematicGeometryCacheTests
{
    [Fact]
    public void ReusesOnlyTheDecodedSourceBytesAndCurrentSkeleton()
    {
        byte[] source = new byte[48];
        BinaryPrimitives.WriteInt32LittleEndian(source, 1);
        BinaryPrimitives.WriteInt32LittleEndian(source.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16LittleEndian(source.AsSpan(14), -12);
        NativeBattleCinematicGeometryCache cache = new();

        NativeBattleCinematicGeometry original = cache.Read(0x1000, 1, Read);
        NativeBattleRawVertex vertex = Assert.Single(original.Mesh.Vertices);
        source[47] = 90;
        Assert.Same(original, cache.Read(0x1000, 1, Read));

        BinaryPrimitives.WriteInt16LittleEndian(source.AsSpan(14), 30);
        NativeBattleCinematicGeometry patched = cache.Read(0x1000, 1, Read);
        Assert.NotSame(original, patched);
        Assert.NotEqual(vertex, Assert.Single(patched.Mesh.Vertices));
        Assert.Equal(vertex, Assert.Single(original.Mesh.Vertices));
        Assert.Throws<InvalidDataException>(() => cache.Read(0x1000, 0, Read));
        Assert.Same(patched, cache.Read(0x1000, 1, Read));

        void Read(int offset, Span<byte> destination) => source.AsSpan(offset, destination.Length).CopyTo(destination);
    }
}
