namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleGlobalRangeValidationTests
{
    [Fact]
    public void PoisonGas171_validates_retained_ranges_without_allocating()
    {
        const uint address = NativeBattlePoisonGas171Profile.FirstTargetGlobal;
        NativeBattlePoisonGas171State state = NativeBattlePoisonGas171State.FromUnknown().WriteDword(address, 0x12345678);
        CheckRanges(state.Validate, state.Read, address);
    }

    [Fact]
    public void GatlingGun150_validates_retained_ranges_without_allocating()
    {
        const uint address = NativeBattleGatlingGun150Profile.FirstTargetGlobal;
        NativeBattleGatlingGun150State state = NativeBattleGatlingGun150State.FromUnknown().WriteDword(address, 0x12345678);
        CheckRanges(state.Validate, state.Read, address);
    }

    [Fact]
    public void Acid170_validates_retained_ranges_without_allocating()
    {
        const uint address = NativeBattleAcid170Profile.FirstTargetGlobal;
        NativeBattleAcid170State state = NativeBattleAcid170State.FromUnknown().WriteDword(address, 0x12345678);
        CheckRanges(state.Validate, state.Read, address);
    }

    [Fact]
    public void Resonance49_validates_retained_ranges_without_allocating()
    {
        const uint address = NativeBattleResonance49Profile.PrimaryCursorGlobal;
        NativeBattleResonance49State state = NativeBattleResonance49State.FromUnknown().WriteDword(address, 0x12345678);
        CheckRanges(state.Validate, state.Read, address);
    }

    private static void CheckRanges(Action validate, Func<uint, int, byte[]> read, uint address)
    {
        Assert.Equal(new byte[] { 0x78, 0x56, 0x34, 0x12 }, read(address, 4));
        Assert.Throws<InvalidDataException>(() => read(address, 5));
        Assert.Throws<InvalidDataException>(() => read(address, -1));
        Assert.Throws<InvalidDataException>(() => read(uint.MaxValue, 2));

        validate();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int iteration = 0; iteration < 64; iteration++)
        {
            validate();
        }
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
