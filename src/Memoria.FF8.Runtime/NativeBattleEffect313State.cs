using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json.Serialization;
using static Memoria.FF8.Runtime.NativeBattleEffect313Profile;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleEffect313State([property: JsonRequired] NativeBattleEffectArena Storage, [property: JsonRequired] ImmutableDictionary<uint, NativeBattleEffectArena?> FixedBanks)
{
    public static NativeBattleEffect313State FromColdProcess() => new(NativeBattleEffectArena.Clear(), Pools.ToImmutableDictionary(pool => pool.Bank, _ => (NativeBattleEffectArena?)NativeBattleEffectArena.Clear()));

    public static NativeBattleEffect313State FromUnknown()
    {
        NativeBattleEffectArena storage = NativeBattleEffectArena.Clear();
        foreach ((uint address, int length) in OwnedRanges)
        {
            storage = storage.MarkUnknown(checked((int)(address - BaseAddress)), length);
        }
        return new(storage, Pools.ToImmutableDictionary(pool => pool.Bank, pool => (NativeBattleEffectArena?)NativeBattleEffectArena.Clear().MarkUnknown(0, checked(pool.Stride * pool.Capacity))));
    }

    public byte[] Read(uint address, int length) => ReadView(address, length).Read(0, length);
    public byte[] ReadBytes(uint address, int length) => Read(address, length);
    public ushort ReadWord(uint address) => BinaryPrimitives.ReadUInt16LittleEndian(Read(address, 2));
    public uint ReadDword(uint address) => BinaryPrimitives.ReadUInt32LittleEndian(Read(address, 4));
    public NativeBattleEffect313State Write(uint address, ReadOnlySpan<byte> bytes)
    {
        int offset = Require(address, bytes.Length);
        Storage.Write(offset, bytes);
        return this;
    }
    public NativeBattleEffect313State WriteBytes(uint address, ReadOnlySpan<byte> bytes) => Write(address, bytes);
    public NativeBattleEffect313State WriteWord(uint address, ushort value)
    {
        Span<byte> encoded = stackalloc byte[2];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(encoded, value);
        return Write(address, encoded);
    }
    internal BattleModelOwner ReadModelOperand(uint address) => Storage.ReadExecutionReference<BattleExecutionReference.Model>(Require(address, 4), 4).Owner;

    internal NativeBattleEffect313State WriteModelOperand(uint address, BattleModelOwner owner, NativeBattleModelAliases aliases)
    {
        NativeBattleEffectArena storage = Storage.WriteExecutionReference(Require(address, 4), 4, new BattleExecutionReference.Model(owner), aliases.EncodeOperand(owner, 4));
        return this with { Storage = storage };
    }

    [JsonIgnore]
    internal ImmutableDictionary<BattleModelOwner, NativeBattleEffectArena> SavedActors { get; init; } = ImmutableDictionary<BattleModelOwner, NativeBattleEffectArena>.Empty;

    public NativeBattleEffect313State WriteDword(uint address, uint value)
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

    public NativeBattleEffect313State WriteView(uint address, NativeBattleEffectArena source, int length)
    {
        int offset = Require(address, length);
        NativeBattleEffectNodeContextMemory.Copy(source, 0, Storage, offset, length);
        return this;
    }

    public NativeBattleEffectArena ReadBank(int index) => ReadBank(BankAddress(index));
    public NativeBattleEffect313State DetachBank(int index) => DetachBank(BankAddress(index));
    public NativeBattleEffect313State AttachBank(int index, NativeBattleEffectArena bank) => AttachBank(BankAddress(index), bank);

    public NativeBattleEffectArena ReadBank(uint address) => NativeBattleEffectStateOwnership.ReadBank(FixedBanks, address, "Effect313");

    public NativeBattleEffect313State DetachBank(uint address) => this with { FixedBanks = NativeBattleEffectStateOwnership.DetachBank(FixedBanks, address, "Effect313") };

    public NativeBattleEffect313State AttachBank(uint address, NativeBattleEffectArena bank) => this with { FixedBanks = NativeBattleEffectStateOwnership.AttachBank(FixedBanks, Pools, address, bank, "Effect313") };

    public void Validate() => NativeBattleEffectStateOwnership.Validate(Storage, FixedBanks, Pools, BaseAddress, Require, "Effect313");

    private static int Require(uint address, int length) => NativeBattleEffectStateOwnership.Require(address, length, BaseAddress, OwnedRanges, "Effect313");

    private static uint BankAddress(int index)
    {
        if ((uint)index >= Pools.Length)
        {
            throw new InvalidDataException("Effect313 pool index leaves its original fixed bank.");
        }
        return Pools[index].Bank;
    }
}
