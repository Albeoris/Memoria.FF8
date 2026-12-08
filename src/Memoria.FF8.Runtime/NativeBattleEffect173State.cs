using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json.Serialization;
using static Memoria.FF8.Runtime.NativeBattleEffect173Profile;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleEffect173State([property: JsonRequired] NativeBattleEffectArena Storage, [property: JsonRequired] ImmutableDictionary<uint, NativeBattleEffectArena?> FixedBanks, [property: JsonRequired] NativeBattleEffectArena? CommonQueueStorage)
{
    public ImmutableArray<NativeBattleVector> IceTrailSpots { get; init; } = [];

    public static NativeBattleEffect173State FromColdProcess() => new(NativeBattleEffectArena.Clear(), Pools.ToImmutableDictionary(pool => pool.Bank, _ => (NativeBattleEffectArena?)NativeBattleEffectArena.Clear()), NativeBattleEffectArena.Clear());

    public static NativeBattleEffect173State FromUnknown()
    {
        NativeBattleEffectArena storage = NativeBattleEffectArena.Clear();
        foreach ((uint address, int length) in OwnedRanges)
        {
            storage = storage.MarkUnknown(checked((int)(address - BaseAddress)), length);
        }
        return new(storage, Pools.ToImmutableDictionary(pool => pool.Bank, pool => (NativeBattleEffectArena?)NativeBattleEffectArena.Clear().MarkUnknown(0, checked(pool.Stride * pool.Capacity))), NativeBattleEffectArena.Clear().MarkUnknown(0, CommonQueueLength));
    }

    public byte[] Read(uint address, int length) => ReadView(address, length).Read(0, length);
    public byte[] ReadBytes(uint address, int length) => Read(address, length);
    public ushort ReadWord(uint address) => BinaryPrimitives.ReadUInt16LittleEndian(Read(address, 2));
    public uint ReadDword(uint address) => BinaryPrimitives.ReadUInt32LittleEndian(Read(address, 4));

    internal BattleModelOwner ReadActor(uint address)
    {
        return Storage.ReadExecutionReference<BattleExecutionReference.Model>(Require(address, 4), 4).Owner;
    }

    internal NativeBattleEffect173State WriteActor(uint address, BattleModelOwner actor, NativeBattleModelAliases aliases)
    {
        Storage.WriteExecutionReference(Require(address, 4), 4, new BattleExecutionReference.Model(actor), aliases.EncodeOperand(actor, 4));
        return this;
    }

    public NativeBattleEffect173State Write(uint address, ReadOnlySpan<byte> bytes)
    {
        if (WithinCommonQueue(address, bytes.Length))
        {
            ReadCommonQueue().Write(checked((int)(address - CommonDescriptor)), bytes);
            return this;
        }
        int offset = Require(address, bytes.Length);
        Storage.Write(offset, bytes);
        return this;
    }
    public NativeBattleEffect173State WriteBytes(uint address, ReadOnlySpan<byte> bytes) => Write(address, bytes);
    public NativeBattleEffect173State WriteWord(uint address, ushort value)
    {
        Span<byte> encoded = stackalloc byte[2];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(encoded, value);
        return Write(address, encoded);
    }
    public NativeBattleEffect173State WriteDword(uint address, uint value)
    {
        Span<byte> encoded = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(encoded, value);
        return Write(address, encoded);
    }

    public NativeBattleEffectArena ReadView(uint address, int length)
    {
        if (WithinCommonQueue(address, length))
        {
            return NativeBattleEffectNodeContextMemory.Copy(ReadCommonQueue(), checked((int)(address - CommonDescriptor)), NativeBattleEffectArena.Clear().MarkUnknown(0, length), 0, length);
        }
        int offset = Require(address, length);
        return NativeBattleEffectNodeContextMemory.Copy(Storage, offset, NativeBattleEffectArena.Clear().MarkUnknown(0, length), 0, length);
    }

    public NativeBattleEffect173State WriteView(uint address, NativeBattleEffectArena source, int length)
    {
        if (WithinCommonQueue(address, length))
        {
            NativeBattleEffectNodeContextMemory.Copy(source, 0, ReadCommonQueue(), checked((int)(address - CommonDescriptor)), length);
            return this;
        }
        int offset = Require(address, length);
        NativeBattleEffectNodeContextMemory.Copy(source, 0, Storage, offset, length);
        return this;
    }

    public NativeBattleEffectArena ReadCommonQueue() => CommonQueueStorage ?? throw new InvalidDataException("Effect173 COMMON queue is exclusively owned by its active pool.");

    public NativeBattleEffect173State DetachCommonQueue()
    {
        _ = ReadCommonQueue();
        return this with { CommonQueueStorage = null };
    }

    public NativeBattleEffect173State AttachCommonQueue(NativeBattleEffectArena queue)
    {
        if (CommonQueueStorage is not null)
        {
            throw new InvalidDataException("Effect173 cannot duplicate its retained COMMON queue.");
        }
        NativeBattleEffectStateOwnership.ValidateBank(queue, CommonQueueLength);
        return this with { CommonQueueStorage = queue };
    }

    private static bool WithinCommonQueue(uint address, int length) => length >= 0 && address >= CommonDescriptor && (ulong)address + (uint)length <= (ulong)CommonDescriptor + CommonQueueLength;

    public NativeBattleEffectArena ReadBank(int index) => ReadBank(BankAddress(index));
    public NativeBattleEffect173State DetachBank(int index) => DetachBank(BankAddress(index));
    public NativeBattleEffect173State AttachBank(int index, NativeBattleEffectArena bank) => AttachBank(BankAddress(index), bank);

    public NativeBattleEffectArena ReadBank(uint address) => NativeBattleEffectStateOwnership.ReadBank(FixedBanks, address, "Effect173");

    public NativeBattleEffect173State DetachBank(uint address) => this with { FixedBanks = NativeBattleEffectStateOwnership.DetachBank(FixedBanks, address, "Effect173") };

    public NativeBattleEffect173State AttachBank(uint address, NativeBattleEffectArena bank) => this with { FixedBanks = NativeBattleEffectStateOwnership.AttachBank(FixedBanks, Pools, address, bank, "Effect173") };

    public void Validate()
    {
        Storage.Validate();
        if (IceTrailSpots.IsDefault || IceTrailSpots.Length > 8 || IceTrailSpots.Any(spot => spot.Y > 0))
        {
            throw new InvalidDataException("Ice trail snapshots require bounded physical target positions.");
        }
        if (CommonQueueStorage is { } queue)
        {
            NativeBattleEffectStateOwnership.ValidateBank(queue, CommonQueueLength);
        }
        foreach (NativeBattleEffectStorageRange region in Storage.EnumerateDataRanges())
        {
            _ = Require(checked(BaseAddress + (uint)region.Offset), region.Length);
        }
        foreach (NativeBattleEffectStorageRange region in Storage.EnumerateUnknownRanges())
        {
            _ = Require(checked(BaseAddress + (uint)region.Offset), region.Length);
        }
        if (FixedBanks is null || FixedBanks.Count != Pools.Length)
        {
            throw new InvalidDataException("Effect173 requires its exact physical banks.");
        }
        foreach (NativeBattleCureFamilyPool shape in Pools)
        {
            if (!FixedBanks.TryGetValue(shape.Bank, out NativeBattleEffectArena? bank))
            {
                throw new InvalidDataException("Effect173 is missing a physical bank owner.");
            }
            if (bank is not null)
            {
                NativeBattleEffectStateOwnership.ValidateBank(bank, shape.Stride * shape.Capacity);
            }
        }
    }

    private static int Require(uint address, int length) => NativeBattleEffectStateOwnership.Require(address, length, BaseAddress, OwnedRanges, "Effect173");

    private static uint BankAddress(int index)
    {
        if ((uint)index >= Pools.Length)
        {
            throw new InvalidDataException("Effect173 pool index leaves its two original fixed banks.");
        }
        return Pools[index].Bank;
    }
}
