using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect301Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect301Controller
{
    public static NativeBattleEffect301Frame Initialize(NativeBattleEffect301Frame frame, NativeBattleEffect301Resources resources, NativeBattleEffect301Inputs inputs)
    {
        RequireBinding(frame);
        resources.Validate();
        frame.State.Validate();
        if (!frame.Effect.Pools.IsEmpty)
        {
            throw new InvalidDataException("Effect301 entry requires its inactive root bank.");
        }
        int offset = frame.Effect.ResourcePointers.SingleOrDefault(pointer => pointer.GlobalAddress == InitializerGlobal)?.ArenaOffset ?? throw new NotSupportedException("Effect301 requires its executed texture initializer.");
        uint texture = checked(CommonAddress + (uint)offset);
        frame = frame with { State = frame.State.WriteDword(InitializerGlobal, texture) };
        frame = inputs.Execute(frame, new NativeBattleEffect301UploadTim505E30(texture));
        NativeBattleEffectParameters parameters = frame.Effect.Parameters ?? throw new NotSupportedException("Effect301 requires its actual parameters.");
        frame = frame with { State = frame.State.WriteDword(ArenaGlobal, CommonAddress).WriteDword(ParametersGlobal, 0x1D99A78) };
        frame = inputs.Execute(frame, new NativeBattleEffect301PartyVisibility(false));
        if (resources.RestartParticleScriptOnEntry)
        {
            frame = frame with { State = frame.State.RestartScript(resources) };
        }
        BattleModelOwner caster = parameters.Source;
        ushort casterFlags = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(inputs.ReadModelArena9C(frame, caster).Read(0, 2));
        frame = frame with { State = frame.State.WriteModel(CasterGlobal, caster, inputs.Aliases).WriteDword(SavedCasterFlagsGlobal, casterFlags) };
        frame = inputs.Execute(frame, new NativeBattleEffect301ModelFlags(caster, 1, 255, 12));
        NativeBattleEffectTaskPool root = CreatePool(frame, Pools[0], false);
        (root, _) = root.Append(RootCallback);
        frame = frame with { State = frame.State.DetachBank(0), Effect = frame.Effect with { Pools = [root], ReturnedDescriptor = RootDescriptor } };
        frame = ClearDwords701200(frame, RootBank + 12, 2);
        frame = inputs.Execute(frame, new NativeBattleEffect301ApplyCamera50A730());
        return inputs.Execute(frame, new NativeBattleEffect301RegisterCamera5099A0(CameraAddress));
    }

    public static NativeBattleEffect301Frame Advance(NativeBattleEffect301Frame frame, NativeBattleEffect301Resources resources, NativeBattleEffect301Inputs inputs)
    {
        RequireBinding(frame);
        return NativeBattleEffectPoolLifecycle.AdvanceRoot(frame, frame.Effect, resources, inputs, AdvancePool, static current =>
        {
            current = current with { State = current.State.AttachBank(0, NativeBattleEffectTaskMemory.CaptureBank(current.Effect.Pools[0])) };
            NativeBattleEffectTaskTransfer returned = NativeBattleEffectPoolLifecycle.ReturnCommonBanks(current.Memory, current.Effect);
            return current with { Memory = returned.Memory, Effect = returned.Effect };
        });
    }

    public static (NativeBattleEffect301Frame Frame, int Survivors) AdvancePool(NativeBattleEffect301Frame frame, int index, NativeBattleEffect301Resources resources, NativeBattleEffect301Inputs inputs)
    {
        NativeBattleEffectTaskStep step = frame.Effect.Pools[index].Advance((pool, slot) =>
        {
            frame = WithPool(frame, index, pool);
            NativeBattlePilotVisualIdentity? previousIdentity = frame.PilotIdentity;
            if (frame.CapturePresentation)
            {
                frame = frame with { PilotIdentity = NativeBattlePilotVisualLifetimes.Identity(301, pool.Slots[slot]) };
            }
            NativeBattleEffect301Step result = AdvanceTask(frame, checked(pool.BankAddress + (uint)(slot * pool.Stride)), resources, inputs);
            frame = result.Frame with { PilotIdentity = previousIdentity };
            return new(frame.Effect.Pools[index], result.Result);
        });
        return (WithPool(frame, index, step.Pool), step.Survivors);
    }

    public static NativeBattleEffect301Step AdvanceTask(NativeBattleEffect301Frame frame, uint address, NativeBattleEffect301Resources resources, NativeBattleEffect301Inputs inputs) => Read(frame, address).Callback switch
    {
        RootCallback => AdvanceRoot66D9F0(frame, address, resources, inputs),
        MainCallback => AdvanceMain66DBD0(frame, address, resources, inputs),
        _ => NativeBattleEffect301Lower.Advance(frame, address, resources, inputs)
    };

    private static NativeBattleEffectTaskPool CreatePool(NativeBattleEffect301Frame frame, NativeBattleCureFamilyPool shape, bool common)
    {
        uint bank = common ? checked(frame.State.ReadDword(ArenaGlobal) + shape.Bank) : shape.Bank;
        NativeBattleEffectArena source = common ? frame.Memory.Arena ?? throw new NotSupportedException("Effect301 requires current COMMON.") : frame.State.ReadBank(0);
        return NativeBattleEffectPoolLifecycle.InitializeBank(shape, source, bank, common ? checked((int)(bank - CommonAddress)) : 0);
    }

    private static void RequireBinding(NativeBattleEffect301Frame frame)
    {
        if (frame.Effect.RequestedEffect != Effect || frame.Effect.Binding.Entry != Entry || frame.Effect.Binding.Initializer != Initializer)
        {
            throw new InvalidDataException("Effect301 requires its selected entry.");
        }
    }
}
