using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

internal static class NativeBattleEffectStateOwnership
{
    public static int Require(uint address, int length, uint baseAddress, ImmutableArray<(uint Address, int Length)> ownedRanges, string context)
    {
        if (length >= 0)
        {
            ulong cursor = address;
            ulong end = (ulong)address + (uint)length;
            foreach ((uint start, int size) in ownedRanges)
            {
                if (cursor < start)
                {
                    break;
                }
                if (cursor >= start && cursor <= (ulong)start + (uint)size)
                {
                    cursor = Math.Max(cursor, (ulong)start + (uint)size);
                    if (cursor >= end)
                    {
                        return checked((int)(address - baseAddress));
                    }
                }
            }
        }
        throw new InvalidDataException($"{context} storage excludes fixed pools, descriptors, shared matrices, COMMON and unobserved gaps.");
    }

    public static void Validate(NativeBattleEffectArena storage, ImmutableDictionary<uint, NativeBattleEffectArena?> banks, ImmutableArray<NativeBattleCureFamilyPool> pools, uint baseAddress, Func<uint, int, int> require, string context)
    {
        storage.Validate();
        foreach (NativeBattleEffectStorageRange region in storage.EnumerateDataRanges())
        {
            _ = require(checked(baseAddress + (uint)region.Offset), region.Length);
        }
        foreach (NativeBattleEffectStorageRange region in storage.EnumerateUnknownRanges())
        {
            _ = require(checked(baseAddress + (uint)region.Offset), region.Length);
        }
        if (banks is null || banks.Count != pools.Length)
        {
            throw new InvalidDataException($"{context} requires its exact physical banks.");
        }
        foreach (NativeBattleCureFamilyPool shape in pools)
        {
            if (!banks.TryGetValue(shape.Bank, out NativeBattleEffectArena? bank))
            {
                throw new InvalidDataException($"{context} is missing a physical bank owner.");
            }
            if (bank is not null)
            {
                ValidateBank(bank, shape.Stride * shape.Capacity);
            }
        }
    }

    public static NativeBattleEffectArena ReadBank(ImmutableDictionary<uint, NativeBattleEffectArena?> banks, uint address, string context)
    {
        return banks.TryGetValue(address, out NativeBattleEffectArena? bank) && bank is not null ? bank : throw new InvalidDataException($"{context} inactive bank is missing or owned exclusively by the hierarchy.");
    }

    public static ImmutableDictionary<uint, NativeBattleEffectArena?> DetachBank(ImmutableDictionary<uint, NativeBattleEffectArena?> banks, uint address, string context)
    {
        _ = ReadBank(banks, address, context);
        return banks.SetItem(address, null);
    }

    public static ImmutableDictionary<uint, NativeBattleEffectArena?> AttachBank(ImmutableDictionary<uint, NativeBattleEffectArena?> banks, ImmutableArray<NativeBattleCureFamilyPool> pools, uint address, NativeBattleEffectArena bank, string context)
    {
        NativeBattleCureFamilyPool shape = pools.SingleOrDefault(pool => pool.Bank == address) ?? throw new InvalidDataException($"{context} bank address leaves its original physical pools.");
        if (!banks.TryGetValue(address, out NativeBattleEffectArena? current) || current is not null)
        {
            throw new InvalidDataException($"{context} cannot duplicate an already retained physical bank.");
        }
        ValidateBank(bank, shape.Stride * shape.Capacity);
        return banks.SetItem(address, bank);
    }

    public static void ValidateBank(NativeBattleEffectArena bank, int length)
    {
        bank.Validate();
        bank.ValidateExtent(length);
    }
}
