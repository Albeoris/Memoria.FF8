using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleDuelEchoPacketsTests
{
    [Fact]
    public void CornerObserverSeesBothDwordsWithExactUnknownMaskAndRetainedPredecessors()
    {
        NativeBattleModulePoolTask original = Context(1, 0);
        NativeBattleModulePoolTask preserved = NativeBattleStorageSnapshots.Restore(NativeBattleStorageSnapshots.Capture(original));
        List<NativeBattleModulePoolTask> observed = [];
        NativeBattleDuelEchoPackets.Emit68AAE0(original, 12, Faces().AsSpan(0, 16).ToArray().ToImmutableArray(), _ => new(0xAABBCCDD, 0x1234, 16) { KnownBytesMask = 0xC5 }, 17, 0, 0x155, 0x100, (task, offset, length) =>
        {
            if (offset == 40 && length == 8)
            {
                observed.Add(task);
                Assert.Equal(0xDD, task.ReadByte(40));
                Assert.Equal(0xBB, task.ReadByte(42));
                Assert.Equal(16, task.ReadWord(46));
                Assert.Throws<NotSupportedException>(() => task.ReadByte(41));
                Assert.Throws<NotSupportedException>(() => task.ReadWord(44));
            }
        });
        Assert.Single(observed);
        Assert.Equal(0u, preserved.ReadDword(40));
        Assert.Equal(16, observed[0].ReadWord(46));
    }

    [Fact]
    public void NativeEchoRetainsRawPacketTailsAndClearsOnlyTheTpageBlendBit()
    {
        NativeBattleModulePoolTask context = Context(1, 1);
        byte[] faces = Faces();
        NativeBattleDuelEchoPacketsResult result = NativeBattleDuelEchoPackets.Emit68AAE0(context, 12, faces.ToImmutableArray(), Vertex, 17, 0, 0x155, 0x100);
        Assert.Equal(72, result.Batch.AllocationBytes);
        Assert.Equal(2, result.Batch.Attempts.Length);
        Assert.Equal(ushort.MaxValue, result.Context.ReadWord(20));
        Assert.Equal(ushort.MaxValue, result.Context.ReadWord(22));
        NativeBattleGfGeometryAttempt triangle = result.Batch.Attempts[0];
        NativeBattleGfGeometryAttempt quad = result.Batch.Attempts[1];
        Assert.Equal(0, triangle.ByteOffsetRelative);
        Assert.Equal(32, quad.ByteOffsetRelative);
        Assert.Equal(0x26123456u, BinaryPrimitives.ReadUInt32LittleEndian(triangle.Data.AsSpan().Slice(4)));
        Assert.Equal(0x07000000u, BinaryPrimitives.ReadUInt32LittleEndian(triangle.Data.AsSpan()));
        Assert.Equal(0xABCD1234u & ~0x02000000u, BinaryPrimitives.ReadUInt32LittleEndian(triangle.Data.AsSpan().Slice(20)));
        Assert.Equal((ushort)0x2468, BinaryPrimitives.ReadUInt16LittleEndian(triangle.Data.AsSpan().Slice(28)));
        Assert.Equal(NativeBattleGfPacketByteState.Untouched, triangle.WriteMask[30]);
        Assert.Equal(NativeBattleGfPacketByteState.Untouched, triangle.WriteMask[31]);
        Assert.Equal(NativeBattleGfPacketByteState.Untouched, quad.WriteMask[38]);
        Assert.Equal(NativeBattleGfPacketByteState.Untouched, quad.WriteMask[39]);
        Assert.Equal(17 + ((3 * 1600 * 0x155) >> 12), triangle.Primitive!.Bucket);
        Assert.Equal(17 + 400, quad.Primitive!.Bucket);
    }

    [Fact]
    public void MixedFacesRetainEachAcceptedPacketAndSkipWorldReadsAndDepthWritesForBackfaces()
    {
        byte[] source = Faces();
        byte[] faces = [.. source[..16], .. source[..16], .. source];
        BinaryPrimitives.WriteUInt16LittleEndian(faces, 0xF000);
        BinaryPrimitives.WriteUInt16LittleEndian(faces.AsSpan(18), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(faces.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(faces.AsSpan(32), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(faces.AsSpan(34), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(faces.AsSpan(38), 0xBEEF);
        List<int> writes = [];
        List<int> worldReads = [];
        NativeBattlePilotVisualIdentity identity = new(274, 0x68AAE0, 3, 5, 7);
        NativeBattleDuelEchoPacketsResult result = NativeBattleDuelEchoPackets.Emit68AAE0(Context(3, 1), 12, faces.ToImmutableArray(), index => Vertex(index) with { Depth = (ushort)(1600 + 4 * index) }, 17, 4, 0x155, -0x100, (_, offset, _) => writes.Add(offset), identity, index =>
        {
            worldReads.Add(index);
            return new(index, index + 10, index + 20);
        });

        Assert.Equal(new[] { 20, 40, 48, 56, 72, 80, 20, 40, 48, 56, 72, 20, 40, 48, 56, 72, 80, 20, 22, 40, 48, 56, 64, 72, 80, 22 }, writes);
        Assert.Equal(new[] { 0, 1, 2, 1, 3, 2, 0, 1, 2, 3 }, worldReads);
        Assert.Equal(104, result.Batch.AllocationBytes);
        Assert.Equal(new[] { 0, 32, 64 }, result.Batch.Attempts.Select(attempt => attempt.ByteOffsetRelative));
        NativeBattleGfGeometryAttempt first = result.Batch.Attempts[0];
        NativeBattleGfGeometryAttempt second = result.Batch.Attempts[1];
        NativeBattleGfGeometryAttempt quad = result.Batch.Attempts[2];
        Assert.Same(ImmutableCollectionsMarshal.AsArray(first.WriteMask), ImmutableCollectionsMarshal.AsArray(second.WriteMask));
        Assert.Equal(new uint[] { 0x07000000, 0x26123456, 0x00100010, 0x12345678, 0x00100020, 0xA9CD1234, 0x00200010, 0x2468 }, first.Primitive!.Words);
        Assert.Equal(0xBEEFu, second.Primitive!.Words[7]);
        Assert.Equal(0x1357u, quad.Primitive!.Words[9]);
        foreach (NativeBattleGfGeometryAttempt attempt in result.Batch.Attempts)
        {
            for (int word = 0; word < attempt.Primitive!.Words.Length; word++)
            {
                Assert.Equal(attempt.Primitive.Words[word], BinaryPrimitives.ReadUInt32LittleEndian(attempt.Data.AsSpan()[(word * 4)..]));
            }
        }
        uint quadDepth = unchecked((uint)(-256 * (1600 + 1604 + 1608 + 1612))) >> 12;
        Assert.Equal(quadDepth, result.Context.ReadDword(80));
        Assert.Equal(17 + (int)(quadDepth >> 4), quad.Primitive.Bucket);
        NativeBattlePilotVisualGeometry pilot = Assert.IsType<NativeBattlePilotVisualGeometry>(second.Primitive.PilotGeometry);
        Assert.Equal(identity with { Primitive = 7 * 397 + 32 }, pilot.Identity);
        Assert.True(pilot.Continuous);
        Assert.False(pilot.ScreenSpace);
        Assert.True(pilot.UseSourceDepths);
        Assert.Equal(new Vector4(1604, 1612, 1608, 0), pilot.SourceDepths);
        Assert.Equal(new Vector3(3, 13, 23), pilot.B);
        Assert.Equal(new Vector3(3, 13, 23), quad.Primitive.PilotGeometry!.D);
    }

    [Fact]
    public void ScreenSpacePilotUsesSignedCoordinatesAndTheActualOpcodeDepthPayload()
    {
        ImmutableArray<byte> triangle = ImmutableArray.Create((ReadOnlySpan<byte>)Faces().AsSpan(0, 16));
        NativeBattlePilotVisualIdentity identity = new(274, 0x68AAE0, 0, 0, 0);
        NativeBattleModulePoolTask context = Context(1, 0).WriteDword(32, 0x80123456);
        NativeBattleDuelEchoPacketsResult result = NativeBattleDuelEchoPackets.Emit68AAE0(context, 12, triangle, index => index == 0 ? new(0xFFFEFFFF, 1600, 0) : Vertex(index), 17, 4, 0x155, 0x100, pilotIdentity: identity);
        NativeBattleGeometryPrimitive primitive = Assert.IsType<NativeBattleGeometryPrimitive>(Assert.Single(result.Batch.Attempts).Primitive);
        Assert.Equal(0xA6123456u, primitive.Words[1]);
        Assert.Equal(new[] { 0, 0, 0, 0 }, primitive.VertexPayload4);
        NativeBattlePilotVisualGeometry pilot = Assert.IsType<NativeBattlePilotVisualGeometry>(primitive.PilotGeometry);
        Assert.Equal(new Vector3(-1, -2, 0), pilot.A);
        Assert.Equal(Vector4.Zero, pilot.SourceDepths);
        Assert.True(pilot.ScreenSpace);
        Assert.False(pilot.Continuous);
    }

    [Fact]
    public void ClipMarkerStopsVertexReadsBeforeTouchingLaterCornersOrAllocating()
    {
        List<int> reads = [];
        NativeBattleDuelEchoPacketsResult result = NativeBattleDuelEchoPackets.Emit68AAE0(Context(1, 0), 12, Faces().AsSpan(0, 16).ToArray().ToImmutableArray(), index =>
        {
            reads.Add(index);
            return new(0x00100010, 0, 16);
        }, 17, 0, 0x155, 0x100);
        Assert.Equal(new[] { 0 }, reads);
        Assert.Equal(0, result.Batch.AllocationBytes);
        Assert.Empty(result.Batch.Attempts);
        Assert.Equal(0x00100010u, result.Context.ReadDword(40));
    }

    [Fact]
    public void NativeRejectedVertexCopiesUnknownScreenAndDepthWithoutInventingTheirValues()
    {
        NativeBattleDuelEchoPacketsResult result = NativeBattleDuelEchoPackets.Emit68AAE0(Context(1, 0), 12, Faces().AsSpan(0, 16).ToArray().ToImmutableArray(), _ => new(0xAABBCCDD, 0x1234, 16) { KnownBytesMask = 0xC0 }, 17, 0, 0x155, 0x100);
        Assert.Empty(result.Batch.Attempts);
        Assert.Throws<NotSupportedException>(() => result.Context.ReadDword(40));
        Assert.Throws<NotSupportedException>(() => result.Context.ReadWord(44));
        Assert.Equal(16, result.Context.ReadWord(46));
        Assert.Throws<NotSupportedException>(() => NativeBattleDuelEchoPackets.Emit68AAE0(Context(1, 0), 12, Faces().AsSpan(0, 16).ToArray().ToImmutableArray(), _ => new(0, 0, 16) { KnownBytesMask = 0x3F }, 17, 0, 0x155, 0x100));
        Assert.Throws<NotSupportedException>(() => NativeBattleDuelEchoPackets.Emit68AAE0(Context(1, 0), 12, Faces().AsSpan(0, 16).ToArray().ToImmutableArray(), _ => new(0, 0, 0) { KnownBytesMask = 0xC0 }, 17, 0, 0x155, 0x100));
    }

    private static NativeBattleModulePoolTask Context(ushort triangles, ushort quads) => new NativeBattleModulePoolTask(1, 0, null, 0, ImmutableArray.CreateRange(new byte[88])).WriteWord(20, triangles).WriteWord(22, quads).WriteDword(32, 0x123456);

    private static NativeBattleDuelEchoProjectedVertex Vertex(int index) => index switch
    {
        0 => new(0x00100010, 1600, 0),
        1 => new(0x00100020, 1600, 0),
        2 => new(0x00200010, 1600, 0),
        3 => new(0x00200020, 1600, 0),
        _ => throw new InvalidOperationException()
    };

    private static byte[] Faces()
    {
        byte[] faces = new byte[36];
        BinaryPrimitives.WriteUInt16LittleEndian(faces.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(faces.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(faces.AsSpan(6), 0x2468);
        BinaryPrimitives.WriteUInt32LittleEndian(faces.AsSpan(8), 0x12345678);
        BinaryPrimitives.WriteUInt32LittleEndian(faces.AsSpan(12), 0xABCD1234);
        BinaryPrimitives.WriteUInt16LittleEndian(faces.AsSpan(18), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(faces.AsSpan(20), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(faces.AsSpan(22), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(faces.AsSpan(24), 0x12345678);
        BinaryPrimitives.WriteUInt32LittleEndian(faces.AsSpan(28), 0xABCD1234);
        BinaryPrimitives.WriteUInt16LittleEndian(faces.AsSpan(32), 0x2468);
        BinaryPrimitives.WriteUInt16LittleEndian(faces.AsSpan(34), 0x1357);
        return faces;
    }
}
