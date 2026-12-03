namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleFileStagingSnapshotTests
{
    [Fact]
    public void ReadProofAppliesOnlyToTheExactValidatedFrozenRanges()
    {
        const uint address = NativeBattleFileStaging.Address;
        NativeBattleFileStaging original = NativeBattleStorageSnapshots.Capture(NativeBattleFileStaging.Unknown().Write(address, [1, 2, 3]));
        NativeBattleFileStaging replacement = original with { KnownRanges = [new(0, [7, 8, 9])] };
        NativeBattleFileStaging overlapping = original with { KnownRanges = [new(0, [1, 2]), new(1, [9])] };
        NativeBattleFileStaging wrongOrigin = original with { BaseAddress = address + 1 };
        NativeBattleFileStaging forgedPointer = original with { ResourcePointers = original.ResourcePointers.Add(address, new(null, address)) };

        Assert.Equal(new byte[] { 1, 2, 3 }, original.Read(address, 3));
        Assert.Equal(new byte[] { 7, 8, 9 }, replacement.Read(address, 3));
        Assert.Throws<InvalidDataException>(() => overlapping.ReadSnapshot(address, 3));
        Assert.Throws<InvalidDataException>(() => wrongOrigin.Read(address, 1));
        Assert.Throws<InvalidDataException>(() => forgedPointer.ReadSnapshot(address, 3));
        Assert.Equal(new byte[] { 1, 2, 3 }, original.Read(address, 3));
    }

    [Fact]
    public void SnapshotTransportsOnlyObservedBytesAcrossTheRetainedPhysicalOrigin()
    {
        NativeBattleFileStaging staging = NativeBattleFileStaging.Unknown().Write(0x196A000, [1, 2]).Write(0x196A006, [7, 8]);
        (byte[] bytes, bool[] known) = staging.ReadSnapshot(0x1969FFE, 12);
        Assert.Equal(new byte[] { 0, 0, 1, 2, 0, 0, 0, 0, 7, 8, 0, 0 }, bytes);
        Assert.Equal(new bool[] { false, false, true, true, false, false, false, false, true, true, false, false }, known);
        Assert.Throws<NotSupportedException>(() => staging.Read(0x196A000, 8));
        Assert.Equal(0x196A000u, staging.BaseAddress);
        Assert.Throws<InvalidDataException>(() => staging.ReadSnapshot(uint.MaxValue, 2));
    }
}
