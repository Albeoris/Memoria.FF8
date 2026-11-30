using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

internal enum NativeBattleEffectRegionOwner
{
    ActiveBank,
    FixedBank,
    State,
    Common,
    Temporary
}

internal readonly record struct NativeBattleEffectRegion(NativeBattleEffectRegionOwner Owner, int Offset, int Length, int PoolIndex = -1, uint BankAddress = 0);

internal readonly record struct NativeBattleEffectTaskSlot(NativeBattleEffectTaskPool Pool, int PoolIndex, int Index)
{
    public NativeBattleModulePoolTask Task => Pool.Slots[Index];

    public NativeBattleEffectTaskPool WritePreservingLink(NativeBattleModulePoolTask task)
    {
        return Pool.WriteSlot(Index, task.UpdateHeader(task.Flags, task.State, Task.Next, task.Callback));
    }

    public NativeBattleEffectTaskPool WritePhysicalHeader(NativeBattleModulePoolTask task)
    {
        return Pool.WriteSlot(Index, task);
    }
}

public static partial class NativeBattleEffectTaskMemory
{
    internal static NativeBattleEffectTaskSlot ResolvePhysicalTaskSlot(ImmutableArray<NativeBattleEffectTaskPool> pools, uint address, ushort effect, bool writing = false)
    {
        return ResolveTaskSlot(pools, address, effect, writing, wrapped: false);
    }

    internal static NativeBattleEffectTaskSlot ResolveCanonicalTaskSlot(ImmutableArray<NativeBattleEffectTaskPool> pools, uint address, ushort effect, bool writing = false)
    {
        return ResolveTaskSlot(pools, address, effect, writing, wrapped: true);
    }

    private static NativeBattleEffectTaskSlot ResolveTaskSlot(ImmutableArray<NativeBattleEffectTaskPool> pools, uint address, ushort effect, bool writing, bool wrapped)
    {
        for (int index = 0; index < pools.Length; index++)
        {
            NativeBattleEffectTaskPool pool = pools[index];
            // The canonical address family uses the native DWORD subtraction.
            long offset = wrapped ? unchecked(address - pool.BankAddress) : (long)address - pool.BankAddress;
            long bankLength = wrapped ? (uint)(pool.Stride * pool.Slots.Length) : (long)pool.Stride * pool.Slots.Length;
            if (offset >= 0 && offset < bankLength && offset % pool.Stride == 0)
            {
                return new(pool, index, checked((int)(offset / pool.Stride)));
            }
        }
        string operation = writing ? "write" : "pointer";
        string owner = wrapped ? "canonical physical pools" : "physical banks";
        throw new InvalidDataException($"Effect{effect} task {operation} leaves its {owner}.");
    }

    internal static NativeBattleEffectRegion ResolveStateFirstRegion(ImmutableArray<NativeBattleEffectTaskPool> pools, ImmutableArray<(uint Address, int Length)> ownedRanges, ImmutableArray<NativeBattleCureFamilyPool> fixedPools, uint address, int length)
    {
        for (int index = 0; index < pools.Length; index++)
        {
            NativeBattleEffectTaskPool pool = pools[index];
            ulong end = (ulong)pool.BankAddress + (uint)(pool.Stride * pool.Slots.Length);
            if (address >= pool.BankAddress && address < end)
            {
                return new(NativeBattleEffectRegionOwner.ActiveBank, checked((int)(address - pool.BankAddress)), Math.Min(length, checked((int)(end - address))), index);
            }
        }
        foreach ((uint start, int count) in ownedRanges)
        {
            ulong end = (ulong)start + (uint)count;
            if (address >= start && address < end)
            {
                int contiguous = Math.Min(length, checked((int)(end - address)));
                // The first state declaration sets the width. A fixed bank owns the bytes only if it covers that whole span.
                foreach (NativeBattleCureFamilyPool pool in fixedPools)
                {
                    if (address >= pool.Bank && (ulong)address + (uint)contiguous <= (ulong)pool.Bank + (uint)(pool.Stride * pool.Capacity))
                    {
                        return new(NativeBattleEffectRegionOwner.FixedBank, checked((int)(address - pool.Bank)), contiguous, BankAddress: pool.Bank);
                    }
                }
                return new(NativeBattleEffectRegionOwner.State, 0, contiguous);
            }
        }
        foreach (NativeBattleCureFamilyPool pool in fixedPools)
        {
            ulong end = (ulong)pool.Bank + (uint)(pool.Stride * pool.Capacity);
            if (address >= pool.Bank && address < end)
            {
                return new(NativeBattleEffectRegionOwner.FixedBank, checked((int)(address - pool.Bank)), Math.Min(length, checked((int)(end - address))), BankAddress: pool.Bank);
            }
        }
        if (address >= ArenaAddress && (ulong)address < (ulong)ArenaAddress + NativeBattleEffectArena.Length)
        {
            return new(NativeBattleEffectRegionOwner.Common, checked((int)(address - ArenaAddress)), Math.Min(length, checked((int)((ulong)ArenaAddress + NativeBattleEffectArena.Length - address))));
        }
        return new(NativeBattleEffectRegionOwner.Temporary, 0, length);
    }
}
