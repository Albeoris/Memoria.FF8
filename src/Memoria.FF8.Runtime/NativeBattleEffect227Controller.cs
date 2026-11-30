using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect227Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect227Controller
{
    public static NativeBattleEffect227Frame Initialize(NativeBattleEffect227Frame frame, NativeBattleEffect227Resources resources, NativeBattleEffect227Inputs inputs, NativeBattleActionPacketsState packets)
    {
        RequireBinding(frame);
        resources.Validate();
        frame.State.Validate();
        if (!frame.Effect.Pools.IsEmpty)
        {
            throw new InvalidDataException("Effect227 entry requires its inactive root bank.");
        }
        int offset = frame.Effect.ResourcePointers.SingleOrDefault(pointer => pointer.GlobalAddress == InitializerGlobal)?.ArenaOffset ?? throw new NotSupportedException("Effect227 requires its executed texture initializer.");
        uint texture = checked(CommonAddress + (uint)offset);
        frame = frame with { State = frame.State.WriteDword(InitializerGlobal, texture) };
        frame = inputs.Execute(frame, new NativeBattleEffect227UploadTim505E30(texture));
        NativeBattleEffectParameters parameters = frame.Effect.Parameters ?? throw new NotSupportedException("Effect227 requires its actual parameters.");
        frame = frame with { State = frame.State.WriteModelAddress(CasterGlobal, parameters.Source, packets.ModelAliases).WriteDword(ArenaGlobal, CommonAddress).WriteDword(ParametersGlobal, 0x1D99A78) };
        frame = inputs.Execute(frame, new NativeBattleEffect227ModelFlags(frame.State.ReadModelAddress(CasterGlobal), 2, 0xFFFB, 0));
        NativeBattleEffectTaskPool root = CreatePool(frame, Pools[0], false);
        (root, _) = root.Append(RootCallback);
        frame = frame with { State = frame.State.DetachBank(0), Effect = frame.Effect with { Pools = [root], ReturnedDescriptor = RootDescriptor } };
        frame = ClearDwords701200(frame, RootBank + 12, 1);
        return inputs.Execute(frame, new NativeBattleEffect227RegisterCamera5099A0(CameraAddress));
    }

    public static NativeBattleEffect227Frame Advance(NativeBattleEffect227Frame frame, NativeBattleEffect227Resources resources, NativeBattleEffect227Inputs inputs)
    {
        RequireBinding(frame);
        return NativeBattleEffectPoolLifecycle.AdvanceRoot(frame, frame.Effect, resources, inputs, AdvancePool, static current =>
        {
            current = current with { State = current.State.AttachBank(0, NativeBattleEffectTaskMemory.CaptureBank(current.Effect.Pools[0])) };
            NativeBattleEffectTaskTransfer returned = NativeBattleEffectPoolLifecycle.ReturnCommonBanks(current.Memory, current.Effect);
            return current with { Memory = returned.Memory, Effect = returned.Effect };
        });
    }

    public static (NativeBattleEffect227Frame Frame, int Survivors) AdvancePool(NativeBattleEffect227Frame frame, int index, NativeBattleEffect227Resources resources, NativeBattleEffect227Inputs inputs)
    {
        return NativeBattleEffectPoolLifecycle.AdvancePool(frame, index, static current => current.Effect.Pools, WithPool, resources, inputs, AdvanceTask, static step => (step.Frame, step.Result));
    }

    public static NativeBattleEffect227Step AdvanceTask(NativeBattleEffect227Frame frame, uint address, NativeBattleEffect227Resources resources, NativeBattleEffect227Inputs inputs)
    {
        frame = frame with { PresentationIdentity = frame.CapturePresentation ? NativeBattlePilotVisualLifetimes.Identity(227, Read(frame, address)) : null };
        return Read(frame, address).Callback switch
        {
            RootCallback => AdvanceRoot693840(frame, address, resources, inputs),
            MainCallback => AdvanceMain693A10(frame, address, resources, inputs),
            _ => NativeBattleEffect227Lower.Advance(frame, address, resources, inputs)
        };
    }

    private static NativeBattleEffectTaskPool CreatePool(NativeBattleEffect227Frame frame, NativeBattleCureFamilyPool shape, bool common)
    {
        uint bank = common ? checked(frame.State.ReadDword(ArenaGlobal) + shape.Bank) : shape.Bank;
        NativeBattleEffectArena source = common ? frame.Memory.Arena ?? throw new NotSupportedException("Effect227 requires current COMMON.") : frame.State.ReadBank(0);
        return NativeBattleEffectPoolLifecycle.InitializeBank(shape, source, bank, common ? checked((int)(bank - CommonAddress)) : 0);
    }

    private static void RequireBinding(NativeBattleEffect227Frame frame)
    {
        if (frame.Effect.RequestedEffect != Effect || frame.Effect.Binding.Entry != Entry || frame.Effect.Binding.Initializer != Initializer)
        {
            throw new InvalidDataException("Effect227 requires its selected entry.");
        }
    }
}
