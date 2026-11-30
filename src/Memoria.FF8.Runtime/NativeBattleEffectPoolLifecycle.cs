using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

internal static class NativeBattleEffectPoolLifecycle
{
    public static (TFrame Frame, int Survivors) AdvancePool<TFrame, TResources, TInputs, TStep>(TFrame frame, int index, Func<TFrame, ImmutableArray<NativeBattleEffectTaskPool>> getPools, Func<TFrame, int, NativeBattleEffectTaskPool, TFrame> withPool, TResources resources, TInputs inputs, Func<TFrame, uint, TResources, TInputs, TStep> advanceTask, Func<TStep, (TFrame Frame, int Result)> readStep)
    {
        NativeBattleEffectTaskStep step = getPools(frame)[index].Advance((pool, slot) =>
        {
            frame = withPool(frame, index, pool);
            uint address = checked(pool.BankAddress + (uint)(slot * pool.Stride));
            (frame, int result) = readStep(advanceTask(frame, address, resources, inputs));
            return new(getPools(frame)[index], result);
        });
        return (withPool(frame, index, step.Pool), step.Survivors);
    }

    public static NativeBattleEffectTaskPool InitializeBank(NativeBattleCureFamilyPool shape, NativeBattleEffectArena source)
    {
        return InitializeBank(shape, source, shape.Bank, 0);
    }

    public static NativeBattleEffectTaskPool InitializeBank(NativeBattleCureFamilyPool shape, NativeBattleEffectArena source, uint bank, int start)
    {
        NativeBattleEffectTaskPool pool = NativeBattleEffectTaskPool.Initialize(shape.Descriptor, bank, shape.Stride, shape.Capacity);
        int payloadLength = shape.Stride - 12;
        for (int slot = 0; slot < shape.Capacity; slot++)
        {
            int offset = slot * shape.Stride + 12;
            NativeBattleEffectArena payload = NativeBattleEffectFrameMemory.CopyBytes(source, start + offset, NativeBattleEffectArena.Clear(), 0, payloadLength);
            pool = NativeBattleEffectTaskMemory.WriteBankSpan(pool, offset, payload, payloadLength);
        }
        return pool;
    }

    public static TFrame AdvanceRoot<TFrame, TResources, TInputs>(TFrame frame, NativeBattleOriginalEffectState effect, TResources resources, TInputs inputs, Func<TFrame, int, TResources, TInputs, (TFrame Frame, int Survivors)> advance, Func<TFrame, TFrame> complete)
    {
        if (effect.ReturnedDescriptor == 0)
        {
            return frame;
        }
        (frame, int survivors) = advance(frame, 0, resources, inputs);
        return survivors == 0 ? complete(frame) : frame;
    }

    public static TFrame AdvanceFixedBanks<TFrame, TResources, TInputs>(TFrame frame, ushort effectId, ImmutableArray<NativeBattleCureFamilyPool> shapes, Func<TFrame, NativeBattleOriginalEffectState> getEffect, TResources resources, TInputs inputs, Func<TFrame, int, TResources, TInputs, (TFrame Frame, int Survivors)> advance, Func<TFrame, int, NativeBattleEffectArena, TFrame> attachBank, Func<TFrame, NativeBattleOriginalEffectState, TFrame> withEffect)
    {
        NativeBattleOriginalEffectState effect = getEffect(frame);
        if (effect.ReturnedDescriptor == 0)
        {
            return frame;
        }
        if (effect.Pools.Length != 2)
        {
            throw new InvalidDataException($"Effect{effectId} requires its two exclusive active banks.");
        }
        for (int index = 0; index < 2; index++)
        {
            NativeBattleCureFamilyPool shape = shapes[index];
            NativeBattleEffectTaskPool pool = effect.Pools[index];
            if (pool.DescriptorAddress != shape.Descriptor || pool.BankAddress != shape.Bank || pool.Stride != shape.Stride || pool.Slots.Length != shape.Capacity)
            {
                throw new InvalidDataException($"Effect{effectId} fixed bank dimensions changed.");
            }
            pool.Validate();
        }
        (frame, int survivors) = advance(frame, 0, resources, inputs);
        if (survivors != 0)
        {
            return frame;
        }
        for (int index = 0; index < 2; index++)
        {
            frame = attachBank(frame, index, NativeBattleEffectTaskMemory.CaptureBank(getEffect(frame).Pools[index]));
        }
        return withEffect(frame, getEffect(frame) with { Pools = [], ReturnedDescriptor = 0 });
    }

    public static NativeBattleEffectTaskTransfer ReturnCommonBanks(NativeBattleEffectMemory memory, NativeBattleOriginalEffectState effect)
    {
        ImmutableArray<NativeBattleEffectTaskPool> pools = effect.Pools;
        for (int index = 1; index < pools.Length; index++)
        {
            NativeBattleEffectTaskTransfer transfer = NativeBattleEffectTaskMemory.DetachArenaBank(memory, effect, pools[index].DescriptorAddress);
            memory = transfer.Memory;
            effect = transfer.Effect;
        }
        return new(memory, effect with { Pools = [], ReturnedDescriptor = 0 });
    }
}
