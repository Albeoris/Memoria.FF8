using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json.Serialization;
using static Memoria.FF8.Runtime.NativeBattleEffect54Profile;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleEffect54State([property: JsonRequired] NativeBattleEffectArena Storage, [property: JsonRequired] ImmutableDictionary<uint, NativeBattleEffectArena?> FixedBanks, [property: JsonRequired] bool? ResourceSourcePending)
{
    public static NativeBattleEffect54State FromColdProcess() => new(NativeBattleEffectArena.Clear(), Pools.ToImmutableDictionary(pool => pool.Bank, _ => (NativeBattleEffectArena?)NativeBattleEffectArena.Clear()), true);

    public static NativeBattleEffect54State FromUnknown()
    {
        NativeBattleEffectArena storage = NativeBattleEffectArena.Clear();
        foreach ((uint address, int length) in OwnedRanges)
        {
            storage = storage.MarkUnknown(checked((int)(address - BaseAddress)), length);
        }
        return new(storage, Pools.ToImmutableDictionary(pool => pool.Bank, pool => (NativeBattleEffectArena?)NativeBattleEffectArena.Clear().MarkUnknown(0, checked(pool.Stride * pool.Capacity))), null);
    }

    public byte[] Read(uint address, int length) => ReadView(address, length).Read(0, length);
    public byte[] ReadBytes(uint address, int length) => Read(address, length);
    public ushort ReadWord(uint address) => BinaryPrimitives.ReadUInt16LittleEndian(Read(address, 2));
    public uint ReadDword(uint address) => BinaryPrimitives.ReadUInt32LittleEndian(Read(address, 4));
    public NativeBattleEffect54State Write(uint address, ReadOnlySpan<byte> bytes)
    {
        int offset = Require(address, bytes.Length);
        Storage.Write(offset, bytes);
        return this;
    }
    public NativeBattleEffect54State WriteBytes(uint address, ReadOnlySpan<byte> bytes) => Write(address, bytes);
    public NativeBattleEffect54State WriteWord(uint address, ushort value)
    {
        Span<byte> encoded = stackalloc byte[2];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(encoded, value);
        return Write(address, encoded);
    }
    public NativeBattleEffect54State WriteDword(uint address, uint value)
    {
        Span<byte> encoded = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(encoded, value);
        return Write(address, encoded);
    }

    public NativeBattleEffectArena ReadView(uint address, int length)
    {
        int offset = Require(address, length);
        return NativeBattleEffectNodeContextMemory.Copy(Storage, offset, NativeBattleEffectArena.Clear().MarkUnknown(0, length), 0, length);
    }

    public NativeBattleEffect54State WriteView(uint address, NativeBattleEffectArena source, int length)
    {
        int offset = Require(address, length);
        NativeBattleEffectNodeContextMemory.Copy(source, 0, Storage, offset, length);
        return this;
    }

    public NativeBattleEffectArena ReadBank(int index) => ReadBank(BankAddress(index));
    public NativeBattleEffect54State DetachBank(int index) => DetachBank(BankAddress(index));
    public NativeBattleEffect54State AttachBank(int index, NativeBattleEffectArena bank) => AttachBank(BankAddress(index), bank);

    public NativeBattleEffectArena ReadBank(uint address) => NativeBattleEffectStateOwnership.ReadBank(FixedBanks, address, "Effect54");

    public NativeBattleEffect54State DetachBank(uint address) => this with { FixedBanks = NativeBattleEffectStateOwnership.DetachBank(FixedBanks, address, "Effect54") };

    public NativeBattleEffect54State AttachBank(uint address, NativeBattleEffectArena bank) => this with { FixedBanks = NativeBattleEffectStateOwnership.AttachBank(FixedBanks, Pools, address, bank, "Effect54") };

    public (NativeBattleEffect54State State, NativeBattleFileStaging Staging) BindSources(NativeBattleFileStaging staging, NativeBattleEffect54Resources resources)
    {
        if (ResourceSourcePending is null)
        {
            throw new InvalidDataException("Effect54 resource source origin is unknown.");
        }
        foreach (uint address in NativeBattleEffect54Resources.MutableDwordAddresses)
        {
            bool[] known = staging.ReadSnapshot(address, 4).Known;
            if (ResourceSourcePending == true ? known.Any(value => value) : known.Any(value => !value))
            {
                throw new InvalidDataException("Effect54 resource cells conflict with their explicit source binding state.");
            }
        }
        if (ResourceSourcePending == false)
        {
            return (this, staging);
        }
        foreach (uint address in NativeBattleEffect54Resources.MutableDwordAddresses)
        {
            staging = staging.Write(address, resources.OriginalMutableDword(address));
        }
        return (this with { ResourceSourcePending = false }, staging);
    }

    public void Validate() => NativeBattleEffectStateOwnership.Validate(Storage, FixedBanks, Pools, BaseAddress, Require, "Effect54");

    private static int Require(uint address, int length) => NativeBattleEffectStateOwnership.Require(address, length, BaseAddress, OwnedRanges, "Effect54");

    private static uint BankAddress(int index)
    {
        if ((uint)index >= Pools.Length)
        {
            throw new InvalidDataException("Effect54 pool index leaves its original fixed bank.");
        }
        return Pools[index].Bank;
    }
}
