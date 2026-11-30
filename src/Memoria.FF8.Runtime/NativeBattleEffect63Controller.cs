using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect63Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect63Controller
{
    public static NativeBattleEffect63Frame Initialize(NativeBattleEffect63Frame frame, NativeBattleEffect63Resources resources, NativeBattleEffect63Inputs inputs)
    {
        RequireBinding(frame);
        resources.Validate();
        frame.State.Validate();
        if (!frame.Effect.Pools.IsEmpty)
        {
            throw new InvalidDataException("Effect63 entry requires inactive task banks.");
        }
        int offset = frame.Effect.ResourcePointers.SingleOrDefault(pointer => pointer.GlobalAddress == InitializerGlobal)?.ArenaOffset ?? throw new NotSupportedException("Effect63 requires its executed texture initializer.");
        uint texture = checked(CommonAddress + (uint)offset);
        frame = frame with { State = frame.State.WriteDword(InitializerGlobal, texture) };
        frame = inputs.Execute(frame, new NativeBattleEffect63UploadTim505E30(texture));
        NativeBattleEffectParameters parameters = frame.Effect.Parameters ?? throw new NotSupportedException("Effect63 requires its actual action parameters.");
        NativeBattleActionPacketsState packets = inputs.ReadPackets(frame);
        BattleContactCursor first = packets.ReadHeader(parameters.Header).FirstContact;
        frame = frame with { State = frame.State.WriteDword(WorkGlobal, CommonAddress).WriteDword(ParametersGlobal, 0x1D99A78).WriteModelAddress(CasterGlobal, parameters.Source, packets.ModelAliases).WriteModelAddress(TargetGlobal, packets.ReadContact(first).Primary.Recipient, packets.ModelAliases) };
        NativeBattleEffectTaskPool root = CreatePool(frame, FixedPools[0], false);
        (root, _) = root.Append(RootCallback);
        frame = frame with { State = frame.State.DetachBank(0), Effect = frame.Effect with { Pools = [root], ReturnedDescriptor = RootDescriptor } };
        frame = ClearDwords701200(frame, RootBank + 12, 1);
        return inputs.Execute(frame, new NativeBattleEffect63RegisterCamera5099A0(CameraAddress));
    }

    public static NativeBattleEffect63Frame Advance(NativeBattleEffect63Frame frame, NativeBattleEffect63Resources resources, NativeBattleEffect63Inputs inputs)
    {
        RequireBinding(frame);
        return NativeBattleEffectPoolLifecycle.AdvanceRoot(frame, frame.Effect, resources, inputs, AdvancePool, static current =>
        {
            current = current with { State = current.State.AttachBank(0, NativeBattleEffectTaskMemory.CaptureBank(current.Effect.Pools[0])) };
            NativeBattleEffectTaskTransfer returned = NativeBattleEffectPoolLifecycle.ReturnCommonBanks(current.Memory, current.Effect);
            return current with { Memory = returned.Memory, Effect = returned.Effect };
        });
    }

    public static (NativeBattleEffect63Frame Frame, int Survivors) AdvancePool(NativeBattleEffect63Frame frame, int index, NativeBattleEffect63Resources resources, NativeBattleEffect63Inputs inputs)
    {
        return NativeBattleEffectPoolLifecycle.AdvancePool(frame, index, static current => current.Effect.Pools, WithPool, resources, inputs, AdvanceTask, static step => (step.Frame, step.Result));
    }

    public static NativeBattleEffect63Step AdvanceTask(NativeBattleEffect63Frame frame, uint address, NativeBattleEffect63Resources resources, NativeBattleEffect63Inputs inputs) => Read(frame, address).Callback switch
    {
        RootCallback => AdvanceRoot6E6CB0(frame, address, resources, inputs),
        MainCallback => AdvanceMain6E6E10(frame, address, resources, inputs),
        _ => NativeBattleEffect63Lower.Advance(frame, address, resources, inputs)
    };

    private static NativeBattleEffectTaskPool CreatePool(NativeBattleEffect63Frame frame, NativeBattleCureFamilyPool shape, bool common)
    {
        uint bank = common ? checked(frame.State.ReadDword(WorkGlobal) + shape.Bank) : shape.Bank;
        NativeBattleEffectTaskPool pool = NativeBattleEffectTaskPool.Initialize(shape.Descriptor, bank, shape.Stride, shape.Capacity);
        NativeBattleEffectArena source = common ? frame.Memory.Arena ?? throw new NotSupportedException("Effect63 requires current COMMON.") : frame.State.ReadBank(0);
        int start = common ? checked((int)(bank - CommonAddress)) : 0;
        for (int slot = 0; slot < shape.Capacity; slot++)
        {
            int offset = slot * shape.Stride + 12;
            pool = NativeBattleEffectTaskMemory.WriteBankSpan(pool, offset, CopyBytes(source, start + offset, NativeBattleEffectArena.Clear(), 0, shape.Stride - 12), shape.Stride - 12);
        }
        return pool;
    }


    private static void RequireBinding(NativeBattleEffect63Frame frame)
    {
        if (frame.Effect.RequestedEffect != Effect || frame.Effect.Binding.Entry != Entry || frame.Effect.Binding.Initializer != Initializer)
        {
            throw new InvalidDataException("Effect63 requires its selected entry.");
        }
    }
}
