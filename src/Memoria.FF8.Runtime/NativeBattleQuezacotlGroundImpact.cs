namespace Memoria.FF8.Runtime;

internal static class NativeBattleQuezacotlGroundImpact
{
    internal const uint Descriptor = 0x25216F8;
    internal const uint Callback = 0x6C8430;
    private const ushort Stride = 0x14;
    private const ushort Capacity = 64;

    internal static (NativeBattleEffectMemory Memory, NativeBattleOriginalEffectState Effect) Initialize(NativeBattleEffectMemory memory, NativeBattleOriginalEffectState effect)
    {
        effect = Detach(effect);
        NativeBattleEffectTaskPool pool = NativeBattleEffectTaskPool.Initialize(Descriptor, NativeBattleQuezacotlFragmentPool.Bank, Stride, Capacity);
        Bind(memory, pool);
        return (PublishHead(memory, pool), effect with { Pools = effect.Pools.Add(pool) });
    }

    internal static void Bind(NativeBattleEffectMemory memory, NativeBattleEffectTaskPool pool)
    {
        if (pool.DescriptorAddress != Descriptor || pool.BankAddress != NativeBattleQuezacotlFragmentPool.Bank || pool.Stride != Stride || pool.Slots.Length != Capacity)
        {
            throw new InvalidDataException("Native6C8430 requires its original 64x14 executable task bank.");
        }
        NativeBattleQuezacotlExecutableMemory executable = memory.QuezacotlExecutableMemory ?? throw new NotSupportedException("Native6C8430 requires the current executable task storage.");
        pool.BindStorage(executable.Arena, NativeBattleQuezacotlExecutableMemory.Address);
    }

    internal static NativeBattleEffectMemory Spawn(NativeBattleEffectMemory memory, NativeBattleOriginalEffectState effect, NativeBattleVector position)
    {
        NativeBattleEffectTaskPool pool = effect.Pools.SingleOrDefault(candidate => candidate.DescriptorAddress == Descriptor)
            ?? throw new NotSupportedException("Native6C8430 requires its initialized secondary impact pool.");
        if (pool.Slots.All(task => (task.Flags & 1) != 0))
        {
            return memory;
        }
        (pool, int slot) = pool.Append(Callback);
        pool.Slots[slot].WriteWord(12, unchecked((ushort)position.X)).WriteWord(14, unchecked((ushort)position.Y)).WriteWord(16, unchecked((ushort)position.Z)).WriteWord(18, 0);
        return PublishHead(memory, pool);
    }

    internal static NativeBattleEffectMemory PublishHead(NativeBattleEffectMemory memory, NativeBattleEffectTaskPool pool)
    {
        var heads = memory.QuezacotlSecondaryHeads ?? throw new NotSupportedException("Native6C8430 requires its retained secondary descriptor heads.");
        uint head = pool.Head is int slot ? checked(pool.BankAddress + (uint)slot * pool.Stride) : 0;
        return memory with { QuezacotlSecondaryHeads = heads.SetItem(3, head) };
    }

    internal static NativeBattleOriginalEffectState Detach(NativeBattleOriginalEffectState effect)
    {
        NativeBattleEffectTaskPool? pool = effect.Pools.SingleOrDefault(candidate => candidate.DescriptorAddress == Descriptor);
        if (pool is null)
        {
            return effect;
        }
        pool.Revoke();
        return effect with { Pools = effect.Pools.Remove(pool) };
    }
}
