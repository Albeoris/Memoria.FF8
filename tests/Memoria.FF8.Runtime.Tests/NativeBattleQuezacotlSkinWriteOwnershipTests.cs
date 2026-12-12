using System.Runtime.InteropServices;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleQuezacotlSkinWriteOwnershipTests
{
    [Fact]
    public void PublishedWritesReuseTheirOwnedPlanesUntilARealLaterMutation()
    {
        SkinWrites writer = new(16, 20, retainOwnedStorage: true);
        writer.Word(0, 0x11223344);
        writer.Word16(4, 0x5566);
        writer.Byte(6, 0x77);
        writer.Unknown(8, 2);
        NativeBattleGfGeometryAttempt first = writer.Attempt(null);
        NativeBattleGfGeometryAttempt repeated = writer.Attempt(null);

        Assert.Same(ImmutableCollectionsMarshal.AsArray(first.Data), ImmutableCollectionsMarshal.AsArray(repeated.Data));
        Assert.Same(ImmutableCollectionsMarshal.AsArray(first.WriteMask), ImmutableCollectionsMarshal.AsArray(repeated.WriteMask));

        writer.Word(0, 0xAABBCCDD);
        writer.Word16(4, 0xEEFF);
        writer.Byte(6, 0x99);
        writer.Unknown(0, 2);
        NativeBattleGfGeometryAttempt later = writer.Attempt(null);

        Assert.Equal(new byte[] { 0x44, 0x33, 0x22, 0x11, 0x66, 0x55, 0x77 }, first.Data.AsSpan()[..7].ToArray());
        Assert.Equal(NativeBattleGfPacketByteState.Known, first.WriteMask[0]);
        Assert.Equal(NativeBattleGfPacketByteState.Unknown, first.WriteMask[8]);
        Assert.Equal(NativeBattleGfPacketByteState.Untouched, first.WriteMask[7]);
        Assert.Equal(new byte[] { 0xDD, 0xCC, 0xBB, 0xAA, 0xFF, 0xEE, 0x99 }, later.Data.AsSpan()[..7].ToArray());
        Assert.Equal(NativeBattleGfPacketByteState.Unknown, later.WriteMask[0]);
        Assert.NotSame(ImmutableCollectionsMarshal.AsArray(first.Data), ImmutableCollectionsMarshal.AsArray(later.Data));
        Assert.NotSame(ImmutableCollectionsMarshal.AsArray(first.WriteMask), ImmutableCollectionsMarshal.AsArray(later.WriteMask));
        Assert.Equal(JsonSerializer.Serialize(first), JsonSerializer.Serialize(JsonSerializer.Deserialize<NativeBattleGfGeometryAttempt>(JsonSerializer.Serialize(first))));
    }

    [Fact]
    public void MaskOnlyStoresDetachThePublishedWriteWithoutChangingItsHistoricalBytes()
    {
        SkinWrites writer = new(8, 0, retainOwnedStorage: true);
        writer.Word(0, 0x04030201);
        NativeBattleGfGeometryAttempt first = writer.Attempt(null);
        writer.Unknown(1, 2);
        NativeBattleGfGeometryAttempt later = writer.Attempt(null);

        Assert.Equal(first.Data, later.Data);
        Assert.Equal(NativeBattleGfPacketByteState.Known, first.WriteMask[1]);
        Assert.Equal(NativeBattleGfPacketByteState.Unknown, later.WriteMask[1]);
    }

    [Fact]
    public void CommandWordsRemainImmutableAcrossLaterPhysicalStores()
    {
        SkinWrites writer = new(8, 0, retainOwnedStorage: true);
        writer.Word(0, 0x01000000);
        writer.Word(4, 0xE1000240);
        var first = writer.Words();
        NativeBattleGfGeometryAttempt physical = writer.Attempt(null);
        writer.Byte(4, 0xA5);
        var later = writer.Words();

        Assert.Equal(new uint[] { 0x01000000, 0xE1000240 }, first);
        Assert.Equal(0xE10002A5u, later[1]);
        Assert.Equal(0x40, physical.Data[4]);
    }

    [Fact]
    public void ExistingCallersKeepTheirIndependentPublicationCopies()
    {
        SkinWrites writer = new(8, 0);
        writer.Word(0, 0x04030201);
        NativeBattleGfGeometryAttempt first = writer.Attempt(null);
        NativeBattleGfGeometryAttempt repeated = writer.Attempt(null);

        Assert.NotSame(ImmutableCollectionsMarshal.AsArray(first.Data), ImmutableCollectionsMarshal.AsArray(repeated.Data));
        Assert.NotSame(ImmutableCollectionsMarshal.AsArray(first.WriteMask), ImmutableCollectionsMarshal.AsArray(repeated.WriteMask));
        writer.Byte(0, 0xA5);
        Assert.Equal(1, first.Data[0]);
        Assert.Equal(1, repeated.Data[0]);
    }
}
