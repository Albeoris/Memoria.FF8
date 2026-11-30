using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect322Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect322Controller
{
    public static NativeBattleEffect322Frame Initialize(NativeBattleEffect322Frame frame, NativeBattleEffect322Resources resources, NativeBattleEffect322Inputs inputs)
    {
        RequireBinding(frame);
        resources.Validate();
        frame.State.Validate();
        if (!frame.Effect.Pools.IsEmpty)
        {
            throw new InvalidDataException("Effect322 entry requires its inactive root bank.");
        }
        int offset = frame.Effect.ResourcePointers.SingleOrDefault(pointer => pointer.GlobalAddress == InitializerGlobal)?.ArenaOffset ?? throw new NotSupportedException("Effect322 requires its executed texture initializer.");
        uint texture = checked(CommonAddress + (uint)offset);
        frame = frame with { State = frame.State.WriteDword(InitializerGlobal, texture) };
        frame = inputs.Execute(frame, new NativeBattleEffect322UploadTim505E30(texture));
        NativeBattleEffectParameters parameters = frame.Effect.Parameters ?? throw new NotSupportedException("Effect322 requires its actual parameters.");
        frame = frame with { State = frame.State.WriteModelAddress(CasterGlobal, parameters.Source, inputs.ReadPackets(frame).ModelAliases).WriteDword(ArenaGlobal, CommonAddress).WriteDword(ParametersGlobal, 0x1D99A78) };
        NativeBattleEffectTaskPool root = CreatePool(frame, Pools[0], false);
        (root, _) = root.Append(RootCallback);
        frame = frame with { State = frame.State.DetachBank(0), Effect = frame.Effect with { Pools = [root], ReturnedDescriptor = RootDescriptor } };
        frame = ClearDwords701200(frame, RootBank + 12, 2);
        return inputs.Execute(frame, new NativeBattleEffect322RegisterCamera5099A0(0xFE7004));
    }

    public static NativeBattleEffect322Frame Advance(NativeBattleEffect322Frame frame, NativeBattleEffect322Resources resources, NativeBattleEffect322Inputs inputs)
    {
        RequireBinding(frame);
        return NativeBattleEffectPoolLifecycle.AdvanceRoot(frame, frame.Effect, resources, inputs, AdvancePool, static current =>
        {
            current = current with { State = current.State.AttachBank(0, NativeBattleEffectTaskMemory.CaptureBank(current.Effect.Pools[0])) };
            NativeBattleEffectTaskTransfer returned = NativeBattleEffectPoolLifecycle.ReturnCommonBanks(current.Memory, current.Effect);
            return current with { Memory = returned.Memory, Effect = returned.Effect };
        });
    }

    public static (NativeBattleEffect322Frame Frame, int Survivors) AdvancePool(NativeBattleEffect322Frame frame, int index, NativeBattleEffect322Resources resources, NativeBattleEffect322Inputs inputs)
    {
        return NativeBattleEffectPoolLifecycle.AdvancePool(frame, index, static current => current.Effect.Pools, WithPool, resources, inputs, AdvanceTask, static step => (step.Frame, step.Result));
    }

    public static NativeBattleEffect322Step AdvanceTask(NativeBattleEffect322Frame frame, uint address, NativeBattleEffect322Resources resources, NativeBattleEffect322Inputs inputs) => Read(frame, address).Callback switch
    {
        RootCallback => AdvanceRoot65AC20(frame, address, resources, inputs),
        MainCallback => AdvanceMain65AE00(frame, address, resources, inputs),
        _ => NativeBattleEffect322Lower.Advance(frame, address, resources, inputs)
    };

    private static NativeBattleEffectTaskPool CreatePool(NativeBattleEffect322Frame frame, NativeBattleCureFamilyPool shape, bool common)
    {
        uint bank = common ? checked(frame.State.ReadDword(ArenaGlobal) + shape.Bank) : shape.Bank;
        NativeBattleEffectArena source = common ? frame.Memory.Arena ?? throw new NotSupportedException("Effect322 requires current COMMON.") : frame.State.ReadBank(0);
        return NativeBattleEffectPoolLifecycle.InitializeBank(shape, source, bank, common ? checked((int)(bank - CommonAddress)) : 0);
    }

    private static void RequireBinding(NativeBattleEffect322Frame frame)
    {
        if (frame.Effect.RequestedEffect != Effect || frame.Effect.Binding.Entry != Entry || frame.Effect.Binding.Initializer != Initializer)
        {
            throw new InvalidDataException("Effect322 requires its selected entry.");
        }
    }
}
