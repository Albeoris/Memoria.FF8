using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect285Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect285Controller
{
    public static NativeBattleEffect285Frame Initialize(NativeBattleEffect285Frame frame, NativeBattleEffect285Resources resources, NativeBattleEffect285Inputs inputs)
    {
        RequireBinding(frame);
        resources.Validate();
        frame.State.Validate();
        if (!frame.Effect.Pools.IsEmpty)
        {
            throw new InvalidDataException("Effect285 entry requires its inactive root bank.");
        }
        int offset = frame.Effect.ResourcePointers.SingleOrDefault(pointer => pointer.GlobalAddress == InitializerGlobal)?.ArenaOffset ?? throw new NotSupportedException("Effect285 requires its executed texture initializer.");
        uint texture = checked(CommonAddress + (uint)offset);
        frame = frame with { State = frame.State.WriteDword(InitializerGlobal, texture) };
        frame = inputs.Execute(frame, new NativeBattleEffect285UploadTim505E30(texture));
        NativeBattleEffectParameters parameters = frame.Effect.Parameters ?? throw new NotSupportedException("Effect285 requires its actual parameters.");
        frame = frame with { State = frame.State.WriteModelAddress(CasterGlobal, parameters.Source, inputs.ReadPackets(frame).ModelAliases).WriteDword(ArenaGlobal, CommonAddress).WriteDword(ParametersGlobal, 0x1D99A78) };
        NativeBattleEffectTaskPool root = CreatePool(frame, Pools[0], false);
        (root, _) = root.Append(RootCallback);
        frame = frame with { State = frame.State.DetachBank(0), Effect = frame.Effect with { Pools = [root], ReturnedDescriptor = RootDescriptor } };
        frame = ClearDwords701200(frame, RootBank + 12, 2);
        return frame;
    }

    public static NativeBattleEffect285Frame Advance(NativeBattleEffect285Frame frame, NativeBattleEffect285Resources resources, NativeBattleEffect285Inputs inputs)
    {
        RequireBinding(frame);
        return NativeBattleEffectPoolLifecycle.AdvanceRoot(frame, frame.Effect, resources, inputs, AdvancePool, static current =>
        {
            current = current with { State = current.State.AttachBank(0, NativeBattleEffectTaskMemory.CaptureBank(current.Effect.Pools[0])) };
            NativeBattleEffectTaskTransfer returned = NativeBattleEffectPoolLifecycle.ReturnCommonBanks(current.Memory, current.Effect);
            return current with { Memory = returned.Memory, Effect = returned.Effect };
        });
    }

    public static (NativeBattleEffect285Frame Frame, int Survivors) AdvancePool(NativeBattleEffect285Frame frame, int index, NativeBattleEffect285Resources resources, NativeBattleEffect285Inputs inputs)
    {
        return NativeBattleEffectPoolLifecycle.AdvancePool(frame, index, static current => current.Effect.Pools, WithPool, resources, inputs, AdvanceTask, static step => (step.Frame, step.Result));
    }

    public static NativeBattleEffect285Step AdvanceTask(NativeBattleEffect285Frame frame, uint address, NativeBattleEffect285Resources resources, NativeBattleEffect285Inputs inputs) => Read(frame, address).Callback switch
    {
        RootCallback => AdvanceRoot67A900(frame, address, resources, inputs),
        MainCallback => AdvanceMain67AC00(frame, address, resources, inputs),
        _ => NativeBattleEffect285Lower.Advance(frame, address, resources, inputs)
    };

    private static NativeBattleEffectTaskPool CreatePool(NativeBattleEffect285Frame frame, NativeBattleCureFamilyPool shape, bool common)
    {
        uint bank = common ? checked(frame.State.ReadDword(ArenaGlobal) + shape.Bank) : shape.Bank;
        NativeBattleEffectArena source = common ? frame.Memory.Arena ?? throw new NotSupportedException("Effect285 requires current COMMON.") : frame.State.ReadBank(0);
        return NativeBattleEffectPoolLifecycle.InitializeBank(shape, source, bank, common ? checked((int)(bank - CommonAddress)) : 0);
    }

    private static void RequireBinding(NativeBattleEffect285Frame frame)
    {
        if (frame.Effect.RequestedEffect != Effect || frame.Effect.Binding.Entry != Entry || frame.Effect.Binding.Initializer != Initializer)
        {
            throw new InvalidDataException("Effect285 requires its selected entry.");
        }
    }
}
