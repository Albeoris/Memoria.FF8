using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json.Serialization;
using static Memoria.FF8.Runtime.NativeBattleEffect213Profile;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleEffect213State([property: JsonRequired] NativeBattleEffectArena Storage, [property: JsonRequired] ImmutableDictionary<uint, NativeBattleEffectArena?> FixedBanks, bool? MutableStreamPending = null)
{
    internal ImmutableArray<int> ExtendedTargetOrder { get; init; }
    internal bool FinalContactDispatched { get; init; }

    public static NativeBattleEffect213State FromColdProcess() => new(NativeBattleEffectArena.Clear(), Pools.ToImmutableDictionary(pool => pool.Bank, _ => (NativeBattleEffectArena?)NativeBattleEffectArena.Clear()), true);

    public static NativeBattleEffect213State FromUnknown()
    {
        NativeBattleEffectArena storage = NativeBattleEffectArena.Clear();
        foreach ((uint address, int length) in OwnedRanges)
        {
            storage = storage.MarkUnknown(checked((int)(address - BaseAddress)), length);
        }
        return new(storage, Pools.ToImmutableDictionary(pool => pool.Bank, pool => (NativeBattleEffectArena?)NativeBattleEffectArena.Clear().MarkUnknown(0, checked(pool.Stride * pool.Capacity))));
    }

    public (NativeBattleEffect213State State, NativeBattleFileStaging Staging) BindSources(NativeBattleFileStaging staging, NativeBattleEffect213Resources resources)
    {
        if (MutableStreamPending is null)
        {
            throw new NotSupportedException("Effect213 mutable stream binding requires a known process origin.");
        }
        if (MutableStreamPending == false)
        {
            _ = staging.Read(MutableStreamAddress, MutableStreamLength);
            return (this, staging);
        }
        NativeBattleFileStaging current = staging.Rebase(Math.Min(staging.BaseAddress, MutableStreamAddress));
        var snapshot = current.ReadSnapshot(MutableStreamAddress, MutableStreamLength);
        if (snapshot.Known.Any(value => value))
        {
            _ = current.Read(MutableStreamAddress, MutableStreamLength);
        }
        else
        {
            current = current.Write(MutableStreamAddress, resources.OriginalMutableVertices.AsSpan());
        }
        return (this with { MutableStreamPending = false }, current);
    }

    public byte[] Read(uint address, int length) => ReadView(address, length).Read(0, length);
    public byte[] ReadBytes(uint address, int length) => Read(address, length);
    public ushort ReadWord(uint address) => BinaryPrimitives.ReadUInt16LittleEndian(Read(address, 2));
    public uint ReadDword(uint address) => BinaryPrimitives.ReadUInt32LittleEndian(Read(address, 4));
    public NativeBattleEffect213State Write(uint address, ReadOnlySpan<byte> bytes)
    {
        int offset = Require(address, bytes.Length);
        Storage.Write(offset, bytes);
        return this;
    }
    public NativeBattleEffect213State WriteBytes(uint address, ReadOnlySpan<byte> bytes) => Write(address, bytes);
    public NativeBattleEffect213State WriteWord(uint address, ushort value)
    {
        Span<byte> encoded = stackalloc byte[2];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(encoded, value);
        return Write(address, encoded);
    }
    internal BattleModelOwner ReadModelAddress(uint address) => Storage.ReadExecutionReference<BattleExecutionReference.Model>(Require(address, 4), 4).Owner;

    internal NativeBattleEffect213State WriteModelAddress(uint address, BattleModelOwner owner, NativeBattleModelAliases aliases)
    {
        NativeBattleEffectArena storage = Storage.WriteExecutionReference(Require(address, 4), 4, new BattleExecutionReference.Model(owner), aliases.EncodeAddress(owner));
        return this with { Storage = storage };
    }

    public NativeBattleEffect213State WriteDword(uint address, uint value)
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

    public NativeBattleEffect213State WriteView(uint address, NativeBattleEffectArena source, int length)
    {
        int offset = Require(address, length);
        NativeBattleEffectNodeContextMemory.Copy(source, 0, Storage, offset, length);
        return this;
    }

    public NativeBattleEffectArena ReadBank(int index) => ReadBank(BankAddress(index));
    public NativeBattleEffect213State DetachBank(int index) => DetachBank(BankAddress(index));
    public NativeBattleEffect213State AttachBank(int index, NativeBattleEffectArena bank) => AttachBank(BankAddress(index), bank);

    public NativeBattleEffectArena ReadBank(uint address) => NativeBattleEffectStateOwnership.ReadBank(FixedBanks, address, "Effect213");

    public NativeBattleEffect213State DetachBank(uint address) => this with { FixedBanks = NativeBattleEffectStateOwnership.DetachBank(FixedBanks, address, "Effect213") };

    public NativeBattleEffect213State AttachBank(uint address, NativeBattleEffectArena bank) => this with { FixedBanks = NativeBattleEffectStateOwnership.AttachBank(FixedBanks, Pools, address, bank, "Effect213") };

    public void Validate() => NativeBattleEffectStateOwnership.Validate(Storage, FixedBanks, Pools, BaseAddress, Require, "Effect213");

    private static int Require(uint address, int length) => NativeBattleEffectStateOwnership.Require(address, length, BaseAddress, OwnedRanges, "Effect213");

    private static uint BankAddress(int index)
    {
        if ((uint)index >= Pools.Length)
        {
            throw new InvalidDataException("Effect213 pool index leaves its original fixed bank.");
        }
        return Pools[index].Bank;
    }
}
