using static Memoria.FF8.Runtime.NativeBattleEffect209Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect209Controller
{
    public static NativeBattleEffect209Frame Initialize(NativeBattleEffect209Frame frame, NativeBattleEffect209Resources resources, NativeBattleEffect209Inputs inputs)
    {
        RequireBinding(frame);
        resources.Validate();
        frame.State.Validate();
        if (!frame.Effect.Pools.IsEmpty)
        {
            throw new InvalidDataException("Effect209 entry requires its inactive fixed banks.");
        }
        NativeBattleEffectParameters parameters = frame.Effect.Parameters ?? throw new NotSupportedException("Effect209 requires its current parameters.");
        NativeBattleActionPacketsState packets = inputs.ReadPackets(frame);
        NativeBattleActionHeaderSlot header = packets.ReadHeader(parameters.Header);
        BattleModelOwner actor = parameters.Source;
        BattleModelOwner target = packets.ReadContact(header.FirstContact).Primary.Recipient;
        frame = frame with { State = frame.State.WriteDword(ArenaGlobal, CommonAddress).WriteDword(GuardianGlobal, GuardianAddress).WriteDword(ParametersGlobal, 0x1D99A78).WriteModel(CasterGlobal, actor, packets.ModelAliases).WriteModel(TargetGlobal, target, packets.ModelAliases) };
        NativeBattleEffectTaskPool root = InitializeBank(frame, 0);
        (root, int rootSlot) = root.Append(RootCallback);
        root = root.WriteSlot(rootSlot, root.Slots[rootSlot].WriteWord(12, 0));
        NativeBattleEffectTaskPool child = InitializeBank(frame, 1);
        byte modelId = inputs.ReadModel(frame, actor).ModelId4 ?? throw new NotSupportedException("Effect209 requires its current caster model byte.");
        (child, int mainSlot) = child.Append(modelId == 0x85 ? AlternateCallback : MainCallback);
        child = child.WriteSlot(mainSlot, child.Slots[mainSlot].WriteWord(12, 0));
        frame = frame with { State = frame.State.DetachBank(0).DetachBank(1), Effect = frame.Effect with { Pools = [root, child], ReturnedDescriptor = RootDescriptor } };
        frame = inputs.Execute(frame, new NativeBattleEffect209RegisterCamera5099A0(CameraAddress));
        return inputs.Execute(frame, new NativeBattleEffect209UploadTim505E30(TimAddress));
    }

    private static NativeBattleEffectTaskPool InitializeBank(NativeBattleEffect209Frame frame, int index)
    {
        return NativeBattleEffectPoolLifecycle.InitializeBank(Pools[index], frame.State.ReadBank(index));
    }

    public static NativeBattleEffect209Frame Advance(NativeBattleEffect209Frame frame, NativeBattleEffect209Resources resources, NativeBattleEffect209Inputs inputs)
    {
        RequireBinding(frame);
        return NativeBattleEffectPoolLifecycle.AdvanceFixedBanks(frame, 209, Pools, static current => current.Effect, resources, inputs, AdvancePool,
            static (current, index, bank) => current with { State = current.State.AttachBank(index, bank) },
            static (current, effect) => current with { Effect = effect });
    }

    public static (NativeBattleEffect209Frame Frame, int Survivors) AdvancePool(NativeBattleEffect209Frame frame, int index, NativeBattleEffect209Resources resources, NativeBattleEffect209Inputs inputs)
    {
        return NativeBattleEffectPoolLifecycle.AdvancePool(frame, index, static current => current.Effect.Pools, WithPool, resources, inputs, AdvanceTask, static step => (step.Frame, step.Result));
    }

    public static NativeBattleEffect209Step AdvanceTask(NativeBattleEffect209Frame frame, uint address, NativeBattleEffect209Resources resources, NativeBattleEffect209Inputs inputs)
    {
        frame = frame with { PresentationIdentity = frame.CapturePresentation ? NativeBattlePilotVisualLifetimes.Identity(209, Read(frame, address)) : null };
        return Read(frame, address).Callback switch
        {
            RootCallback => AdvanceRoot639100(frame, address, resources, inputs),
            MainCallback => AdvanceMain6375D0(frame, address, resources, inputs),
            AlternateCallback => AdvanceAlternate638BD0(frame, address, resources, inputs),
            CleanupCallback => AdvanceCleanup639170(frame, address, inputs),
            _ => NativeBattleEffect209Lower.Advance(frame, address, resources, inputs)
        };
    }

    private static void RequireBinding(NativeBattleEffect209Frame frame)
    {
        if (frame.Effect.RequestedEffect != Effect || frame.Effect.Binding.Entry != Entry || frame.Effect.Binding.Initializer != Initializer)
        {
            throw new InvalidDataException("Effect209 requires its selected entry.");
        }
    }
}
