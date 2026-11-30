using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect290Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect290Controller
{
    public static NativeBattleEffect290Frame Initialize(NativeBattleEffect290Frame frame, NativeBattleEffect290Resources resources, NativeBattleEffect290Inputs inputs)
    {
        RequireBinding(frame);
        resources.Validate();
        frame.State.Validate();
        if (!frame.Effect.Pools.IsEmpty)
        {
            throw new InvalidDataException("Effect290 entry requires its inactive root bank.");
        }
        int offset = frame.Effect.ResourcePointers.SingleOrDefault(pointer => pointer.GlobalAddress == InitializerGlobal)?.ArenaOffset ?? throw new NotSupportedException("Effect290 requires its executed texture initializer.");
        uint texture = checked(CommonAddress + (uint)offset);
        frame = frame with { State = frame.State.WriteDword(InitializerGlobal, texture) };
        frame = inputs.Execute(frame, new NativeBattleEffect290UploadTim505E30(texture));
        NativeBattleEffectParameters parameters = frame.Effect.Parameters ?? throw new NotSupportedException("Effect290 requires its actual parameters.");
        frame = frame with { State = frame.State.WriteDword(ArenaGlobal, CommonAddress).WriteDword(ParametersGlobal, 0x1D99A78) };
        BattleModelOwner caster = parameters.Source;
        frame = frame with { State = frame.State.WriteModel(CasterGlobal, caster, inputs.Aliases) };
        frame = inputs.Execute(frame, new NativeBattleEffect290ModelFlags(caster, 2, 0xFFF3, 0));
        frame = inputs.Execute(frame, new NativeBattleEffect290ModelFlags(caster, 1, 255, 8));
        NativeBattleEffectTaskPool root = CreatePool(frame, Pools[0], false);
        (root, _) = root.Append(RootCallback);
        frame = frame with { State = frame.State.DetachBank(0), Effect = frame.Effect with { Pools = [root], ReturnedDescriptor = RootDescriptor } };
        frame = ClearDwords701200(frame, RootBank + 12, 2);
        return inputs.Execute(frame, new NativeBattleEffect290RegisterCamera5099A0(CameraAddress));
    }

    public static NativeBattleEffect290Frame Advance(NativeBattleEffect290Frame frame, NativeBattleEffect290Resources resources, NativeBattleEffect290Inputs inputs)
    {
        RequireBinding(frame);
        return NativeBattleEffectPoolLifecycle.AdvanceRoot(frame, frame.Effect, resources, inputs, AdvancePool, static current =>
        {
            current = current with { State = current.State.AttachBank(0, NativeBattleEffectTaskMemory.CaptureBank(current.Effect.Pools[0])) };
            NativeBattleEffectTaskTransfer returned = NativeBattleEffectPoolLifecycle.ReturnCommonBanks(current.Memory, current.Effect);
            return current with { Memory = returned.Memory, Effect = returned.Effect };
        });
    }

    public static (NativeBattleEffect290Frame Frame, int Survivors) AdvancePool(NativeBattleEffect290Frame frame, int index, NativeBattleEffect290Resources resources, NativeBattleEffect290Inputs inputs)
    {
        return NativeBattleEffectPoolLifecycle.AdvancePool(frame, index, static current => current.Effect.Pools, WithPool, resources, inputs, AdvanceTask, static step => (step.Frame, step.Result));
    }

    public static NativeBattleEffect290Step AdvanceTask(NativeBattleEffect290Frame frame, uint address, NativeBattleEffect290Resources resources, NativeBattleEffect290Inputs inputs) => Read(frame, address).Callback switch
    {
        RootCallback => AdvanceRoot675340(frame, address, resources, inputs),
        MainCallback => AdvanceMain6767B0(frame, address, resources, inputs),
        0x6756A0 => AdvanceScript6756A0(frame, address, resources, inputs),
        _ => (inputs.AdvanceLower ?? throw new NotSupportedException("Effect290 requires its selected lower callback provider."))(frame, address, resources, inputs)
    };

    private static NativeBattleEffectTaskPool CreatePool(NativeBattleEffect290Frame frame, NativeBattleCureFamilyPool shape, bool common)
    {
        uint bank = common ? checked(frame.State.ReadDword(ArenaGlobal) + shape.Bank) : shape.Bank;
        NativeBattleEffectArena source = common ? frame.Memory.Arena ?? throw new NotSupportedException("Effect290 requires current COMMON.") : frame.State.ReadBank(0);
        return NativeBattleEffectPoolLifecycle.InitializeBank(shape, source, bank, common ? checked((int)(bank - CommonAddress)) : 0);
    }

    private static void RequireBinding(NativeBattleEffect290Frame frame)
    {
        if (frame.Effect.RequestedEffect != Effect || frame.Effect.Binding.Entry != Entry || frame.Effect.Binding.Initializer != Initializer)
        {
            throw new InvalidDataException("Effect290 requires its selected entry.");
        }
    }
}
