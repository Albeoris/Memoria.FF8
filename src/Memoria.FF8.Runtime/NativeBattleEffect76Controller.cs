using static Memoria.FF8.Runtime.NativeBattleEffect76Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect76Controller
{
    public static NativeBattleEffect76Frame Initialize(NativeBattleEffect76Frame frame, NativeBattleEffect76Resources resources, NativeBattleEffect76Inputs inputs)
    {
        RequireBinding(frame);
        resources.Validate();
        frame.State.Validate();
        if (!frame.Effect.Pools.IsEmpty)
        {
            throw new InvalidDataException("Effect76 entry requires its inactive fixed banks.");
        }
        NativeBattleEffectParameters parameters = frame.Effect.Parameters ?? throw new NotSupportedException("Effect76 requires its current parameters.");
        NativeBattleActionPacketsState packets = inputs.ReadPackets(frame);
        NativeBattleActionHeaderSlot header = packets.ReadHeader(parameters.Header);
        BattleModelOwner actor = parameters.Source;
        BattleModelOwner target = packets.ReadContact(header.FirstContact).Primary.Recipient;
        int textureOffset = frame.Effect.ResourcePointers.SingleOrDefault(pointer => pointer.GlobalAddress == InitializerGlobal)?.ArenaOffset ?? throw new NotSupportedException("Effect76 requires its actual executed initializer pointer.");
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
            frame = WriteBytes(frame, FirstRecordsAddress + (uint)(index * RecordStride), NativeBattleEffectArena.Clear(), 4);
        }
        for (int index = 0; index < SecondRecordCount; index++)
        {
            frame = WriteBytes(frame, SecondRecordsAddress + (uint)(index * RecordStride), NativeBattleEffectArena.Clear(), 4);
        }
        frame = inputs.Execute(frame, new NativeBattleEffect76UploadTim505E30(source));
        return WriteBytes(frame, CapturedWorldAddress, PackedArena(inputs.ReadWorld(frame, actor)), 32);
    }

    private static NativeBattleEffectTaskPool InitializeBank(NativeBattleEffect76Frame frame, int index)
    {
        return NativeBattleEffectPoolLifecycle.InitializeBank(Pools[index], frame.State.ReadBank(index));
    }

    public static NativeBattleEffect76Frame Advance(NativeBattleEffect76Frame frame, NativeBattleEffect76Resources resources, NativeBattleEffect76Inputs inputs)
    {
        RequireBinding(frame);
        return NativeBattleEffectPoolLifecycle.AdvanceFixedBanks(frame, 76, Pools, static current => current.Effect, resources, inputs, AdvancePool,
            static (current, index, bank) => current with { State = current.State.AttachBank(index, bank) },
            static (current, effect) => current with { Effect = effect });
    }

    public static (NativeBattleEffect76Frame Frame, int Survivors) AdvancePool(NativeBattleEffect76Frame frame, int index, NativeBattleEffect76Resources resources, NativeBattleEffect76Inputs inputs)
    {
        return NativeBattleEffectPoolLifecycle.AdvancePool(frame, index, static current => current.Effect.Pools, WithPool, resources, inputs, AdvanceTask, static step => (step.Frame, step.Result));
    }

    public static NativeBattleEffect76Step AdvanceTask(NativeBattleEffect76Frame frame, uint address, NativeBattleEffect76Resources resources, NativeBattleEffect76Inputs inputs)
    {
        if (inputs.CapturePresentation)
        {
            inputs = inputs with { PilotIdentity = NativeBattlePilotVisualLifetimes.Identity(76, Read(frame, address)) };
        }
        return Read(frame, address).Callback switch
        {
            RootCallback => AdvanceRoot6225A0(frame, address, resources, inputs),
            MainCallback => AdvanceStartup61FA80(frame, address, resources, inputs),
            0x61FC90 => AdvanceDelay61FC90(frame, address, inputs),
            DriverCallback => AdvanceMain61FCD0(frame, address, resources, inputs),
            0x6200F0 or 0x620140 => AdvanceWhite(frame, address, inputs),
            0x63E9C0 => AdvanceCamera63E9C0(frame, address, inputs),
            _ => NativeBattleEffect76Lower.Advance(frame, address, resources, inputs)
        };
    }

    public static NativeBattleEffect76Step AdvanceRoot6225A0(NativeBattleEffect76Frame frame, uint address, NativeBattleEffect76Resources resources, NativeBattleEffect76Inputs inputs)
    {
        uint bank = frame.State.ReadDword(ArenaGlobal) + ((Read(frame, address).ReadByte(12) & 1) != 0 ? 0xC000u : 0u);
        frame = frame with { State = frame.State.WriteDword(CursorGlobal, bank) };
        (frame, int survivors) = AdvancePool(frame, 1, resources, inputs);
        frame = Write(frame, address, Read(frame, address).WriteWord(12, unchecked((ushort)(Read(frame, address).ReadWord(12) + 1))));
        return new(frame, survivors == 0 ? 2 : 0);
    }

    private static void RequireBinding(NativeBattleEffect76Frame frame)
    {
        if (frame.Effect.RequestedEffect != Effect || frame.Effect.Binding.Entry != Entry || frame.Effect.Binding.Initializer != Initializer)
        {
            throw new InvalidDataException("Effect76 requires its selected entry.");
        }
    }
}
