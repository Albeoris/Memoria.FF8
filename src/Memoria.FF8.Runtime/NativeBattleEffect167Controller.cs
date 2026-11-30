using static Memoria.FF8.Runtime.NativeBattleEffect167Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect167Controller
{
    public static NativeBattleEffect167Frame Initialize(NativeBattleEffect167Frame frame, NativeBattleEffect167Resources resources, NativeBattleEffect167Inputs inputs)
    {
        RequireBinding(frame);
        resources.Validate();
        frame.State.Validate();
        if (!frame.Effect.Pools.IsEmpty)
        {
            throw new InvalidDataException("Effect167 entry requires its inactive fixed banks.");
        }
        NativeBattleEffectParameters parameters = frame.Effect.Parameters ?? throw new NotSupportedException("Effect167 requires its current parameters.");
        NativeBattleActionPacketsState packets = inputs.ReadPackets(frame);
        NativeBattleActionHeaderSlot header = packets.ReadHeader(parameters.Header);
        BattleModelOwner actor = parameters.Source;
        BattleModelOwner target = packets.ReadContact(header.FirstContact).Primary.Recipient;
        int textureOffset = frame.Effect.ResourcePointers.SingleOrDefault(pointer => pointer.GlobalAddress == InitializerGlobal)?.ArenaOffset ?? throw new NotSupportedException("Effect167 requires its actual executed initializer pointer.");
        uint source = checked(CommonAddress + (uint)textureOffset);
        frame = frame with { State = frame.State.WriteDword(InitializerGlobal, source).WriteDword(ArenaGlobal, CommonAddress).WriteDword(ParametersGlobal, 0x1D99A78).WriteModelOperand(CasterGlobal, actor, packets.ModelAliases).WriteModelOperand(TargetGlobal, target, packets.ModelAliases) };
        NativeBattleEffectTaskPool root = InitializeBank(frame, 0);
        NativeBattleEffectTaskPool child = InitializeBank(frame, 1);
        (root, int rootSlot) = root.Append(RootCallback);
        root = root.WriteSlot(rootSlot, root.Slots[rootSlot].WriteWord(12, 0));
        (child, int mainSlot) = child.Append(MainCallback);
        child = child.WriteSlot(mainSlot, child.Slots[mainSlot].WriteWord(12, 0));
        frame = frame with { State = frame.State.DetachBank(0).DetachBank(1), Effect = frame.Effect with { Pools = [root, child], ReturnedDescriptor = RootDescriptor } };
        for (int index = 0; index < FirstRecordCount; index++)
        {
            frame = WriteBytes(frame, FirstRecordsAddress + (uint)(index * FirstRecordStride), NativeBattleEffectArena.Clear(), 4);
        }
        frame = inputs.Execute(frame, new NativeBattleEffect167ForceCamera50A730());
        frame = inputs.Execute(frame, new NativeBattleEffect167RegisterCamera5099A0(CameraAddress));
        return inputs.Execute(frame, new NativeBattleEffect167UploadTim505E30(source));
    }

    private static NativeBattleEffectTaskPool InitializeBank(NativeBattleEffect167Frame frame, int index)
    {
        return NativeBattleEffectPoolLifecycle.InitializeBank(Pools[index], frame.State.ReadBank(index));
    }

    public static NativeBattleEffect167Frame Advance(NativeBattleEffect167Frame frame, NativeBattleEffect167Resources resources, NativeBattleEffect167Inputs inputs)
    {
        RequireBinding(frame);
        return NativeBattleEffectPoolLifecycle.AdvanceFixedBanks(frame, 167, Pools, static current => current.Effect, resources, inputs, AdvancePool,
            static (current, index, bank) => current with { State = current.State.AttachBank(index, bank) },
            static (current, effect) => current with { Effect = effect });
    }

    public static (NativeBattleEffect167Frame Frame, int Survivors) AdvancePool(NativeBattleEffect167Frame frame, int index, NativeBattleEffect167Resources resources, NativeBattleEffect167Inputs inputs)
    {
        return NativeBattleEffectPoolLifecycle.AdvancePool(frame, index, static current => current.Effect.Pools, WithPool, resources, inputs, AdvanceTask, static step => (step.Frame, step.Result));
    }

    public static NativeBattleEffect167Step AdvanceTask(NativeBattleEffect167Frame frame, uint address, NativeBattleEffect167Resources resources, NativeBattleEffect167Inputs inputs) => Read(frame, address).Callback switch
    {
        RootCallback => AdvanceRoot5E4E20(frame, address, resources, inputs),
        MainCallback => AdvanceMain5E2AD0(frame, address, resources, inputs),
        _ => NativeBattleEffect167Lower.Advance(frame, address, resources, inputs)
    };

    public static NativeBattleEffect167Step AdvanceRoot5E4E20(NativeBattleEffect167Frame frame, uint address, NativeBattleEffect167Resources resources, NativeBattleEffect167Inputs inputs)
    {
        uint bank = frame.State.ReadDword(ArenaGlobal) + ((Read(frame, address).ReadByte(12) & 1) != 0 ? 0x8000u : 0u);
        frame = frame with { State = frame.State.WriteDword(CursorGlobal, bank) };
        (frame, int survivors) = AdvancePool(frame, 1, resources, inputs);
        frame = Write(frame, address, Read(frame, address).WriteWord(12, unchecked((ushort)(Read(frame, address).ReadWord(12) + 1))));
        return new(frame, survivors == 0 ? 2 : 0);
    }

    private static void RequireBinding(NativeBattleEffect167Frame frame)
    {
        if (frame.Effect.RequestedEffect != Effect || frame.Effect.Binding.Entry != Entry || frame.Effect.Binding.Initializer != Initializer)
        {
            throw new InvalidDataException("Effect167 requires its selected entry.");
        }
    }
}
