using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect318Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect318Controller
{
    public static NativeBattleEffect318Frame Initialize(NativeBattleEffect318Frame frame, NativeBattleEffect318Resources resources, NativeBattleEffect318Inputs inputs)
    {
        RequireBinding(frame);
        resources.Validate();
        frame.State.Validate();
        if (!frame.Effect.Pools.IsEmpty)
        {
            throw new InvalidDataException("Effect318 entry requires its inactive root bank.");
        }
        int offset = frame.Effect.ResourcePointers.SingleOrDefault(pointer => pointer.GlobalAddress == InitializerGlobal)?.ArenaOffset ?? throw new NotSupportedException("Effect318 requires its executed texture initializer.");
        uint texture = checked(CommonAddress + (uint)offset);
        frame = frame with { State = frame.State.WriteDword(InitializerGlobal, texture) };
        frame = inputs.Execute(frame, new NativeBattleEffect318UploadTim505E30(texture));
        NativeBattleEffectParameters parameters = frame.Effect.Parameters ?? throw new NotSupportedException("Effect318 requires its actual parameters.");
        frame = frame with { State = frame.State.WriteModelAddress(CasterGlobal, parameters.Source, inputs.ReadPackets(frame).ModelAliases).WriteDword(ArenaGlobal, CommonAddress).WriteDword(ParametersGlobal, 0x1D99A78) };
        NativeBattleEffectTaskPool root = CreatePool(frame, Pools[0], false);
        (root, _) = root.Append(RootCallback);
        frame = frame with { State = frame.State.DetachBank(0), Effect = frame.Effect with { Pools = [root], ReturnedDescriptor = RootDescriptor } };
        frame = ClearDwords701200(frame, RootBank + 12, 2);
        return inputs.Execute(frame, new NativeBattleEffect318RegisterCamera5099A0(CameraAddress));
    }

    public static NativeBattleEffect318Frame Advance(NativeBattleEffect318Frame frame, NativeBattleEffect318Resources resources, NativeBattleEffect318Inputs inputs)
    {
        RequireBinding(frame);
        return NativeBattleEffectPoolLifecycle.AdvanceRoot(frame, frame.Effect, resources, inputs, AdvancePool, static current =>
        {
            current = current with { State = current.State.AttachBank(0, NativeBattleEffectTaskMemory.CaptureBank(current.Effect.Pools[0])) };
            NativeBattleEffectTaskTransfer returned = NativeBattleEffectPoolLifecycle.ReturnCommonBanks(current.Memory, current.Effect);
            return current with { Memory = returned.Memory, Effect = returned.Effect };
        });
    }

    public static (NativeBattleEffect318Frame Frame, int Survivors) AdvancePool(NativeBattleEffect318Frame frame, int index, NativeBattleEffect318Resources resources, NativeBattleEffect318Inputs inputs)
    {
        return NativeBattleEffectPoolLifecycle.AdvancePool(frame, index, static current => current.Effect.Pools, WithPool, resources, inputs, AdvanceTask, static step => (step.Frame, step.Result));
    }

    public static NativeBattleEffect318Step AdvanceTask(NativeBattleEffect318Frame frame, uint address, NativeBattleEffect318Resources resources, NativeBattleEffect318Inputs inputs)
    {
        NativeBattleModulePoolTask task = Read(frame, address);
        NativeBattlePilotVisualIdentity? parent = frame.PilotIdentity;
        frame = frame with { PilotIdentity = frame.CapturePresentation ? NativeBattlePilotVisualLifetimes.Identity(318, task) : null };
        NativeBattleEffect318Step step = task.Callback switch
        {
            RootCallback => AdvanceRoot65E5C0(frame, address, resources, inputs),
            MainCallback => AdvanceMain65E790(frame, address, resources, inputs),
            _ => NativeBattleEffect318Lower.Advance(frame, address, resources, inputs)
        };
        return step with { Frame = step.Frame with { PilotIdentity = parent } };
    }

    private static NativeBattleEffectTaskPool CreatePool(NativeBattleEffect318Frame frame, NativeBattleCureFamilyPool shape, bool common)
    {
        uint bank = common ? checked(frame.State.ReadDword(ArenaGlobal) + shape.Bank) : shape.Bank;
        NativeBattleEffectArena source = common ? frame.Memory.Arena ?? throw new NotSupportedException("Effect318 requires current COMMON.") : frame.State.ReadBank(0);
        return NativeBattleEffectPoolLifecycle.InitializeBank(shape, source, bank, common ? checked((int)(bank - CommonAddress)) : 0);
    }

    private static void RequireBinding(NativeBattleEffect318Frame frame)
    {
        if (frame.Effect.RequestedEffect != Effect || frame.Effect.Binding.Entry != Entry || frame.Effect.Binding.Initializer != Initializer)
        {
            throw new InvalidDataException("Effect318 requires its selected entry.");
        }
    }
}
