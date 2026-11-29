namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleTypedDescriptorSubjectTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Unaliased_model_binding_does_not_replace_the_retained_native_word(bool throughBarrier)
    {
        BattleModelOwner owner = new BattleEnemyActorModel(new("addedEnemy"));
        BattleModelRoster roster = new([owner]);
        NativeBattleModelAliases aliases = new(roster, []);
        BattleEvent message = new(0, "NativeText", null, null, 61, "Message") { NativeMessageMode = 3 };
        (NativeBattleDescriptorState state, int slot) = NativeBattleDescriptorState.Clear().EnqueueMessage(message, 128, 0);
        (state, int activationSlot) = state.RemoveFirst().EnqueueModel(113, 128, 0x487670, owner, aliases, 17);
        Assert.Equal(slot, activationSlot);
        NativeBattleDescriptorPacket packet = state.Packets[slot];
        Assert.Equal(owner, Assert.IsType<NativeBattleDescriptorModelSubject.ExplicitModel>(packet.ModelSubject).Owner);
        Assert.Equal((short)61, packet.ScalarWord8);
        Assert.Equal((ushort)17, packet.Value);
        (NativeBattleDescriptorState active, int taskSlot) = state.AppendTask(NativeBattleDescriptorTaskKind.Callback502F30, slot);
        Assert.Equal(packet.ModelSubject, active.Tasks[taskSlot].ModelSubject);

        if (throughBarrier)
        {
            (state, int barrierSlot) = state.RemoveFirst().Enqueue(112, 128, 0);
            Assert.Equal(slot, barrierSlot);
            Assert.Null(state.Packets[barrierSlot].ModelSubject);
        }

        (state, int reused) = state.RemoveFirst().Enqueue(113, 128, 0x48AD10);
        Assert.Equal(slot, reused);
        packet = state.Packets[reused];
        Assert.Null(packet.ModelSubject);
        Assert.Equal((short)61, packet.ScalarWord8);
        Assert.Equal((ushort)17, packet.Value);

        (state, reused) = state.RemoveFirst().Enqueue(113, 128, 0x487670, 6);
        packet = state.Packets[reused];
        Assert.Equal(NativeBattleModelSlot.Decode(6), Assert.IsType<NativeBattleDescriptorModelSubject.AuthoredOriginalSlot>(packet.ModelSubject).Slot);
        Assert.Equal((short)6, packet.ScalarWord8);
        Assert.Equal((ushort)17, packet.Value);
    }

    [Fact]
    public void A_typed_only_write_preserves_a_genuinely_unknown_physical_word_until_a_native_write()
    {
        BattleModelOwner owner = new BattleEnemyActorModel(new("addedEnemy"));
        NativeBattleModelAliases aliases = new(new BattleModelRoster([owner]), []);
        NativeBattleDescriptorState state = NativeBattleDescriptorState.Clear();
        state = state with { Packets = state.Packets.SetItem(0, state.Packets[0] with { UnknownByteMask = 0x200 }) };

        (state, int slot) = state.EnqueueModel(105, 128, 0, owner, aliases);
        Assert.Equal((ushort)0x200, state.Packets[slot].UnknownByteMask);

        (state, slot) = state.RemoveFirst().Enqueue(113, 128, 0x48AD10);
        Assert.Null(state.Packets[slot].ModelSubject);
        Assert.Throws<NotSupportedException>(() => state.Packets[slot].ScalarWord8);

        (state, slot) = state.RemoveFirst().Enqueue(113, 128, 0x487670, 6);
        Assert.Equal((short)6, state.Packets[slot].ScalarWord8);
        Assert.Equal((ushort)0, state.Packets[slot].UnknownByteMask);
    }

    [Fact]
    public void Action_header_above_original_window_is_typed_without_a_fabricated_address()
    {
        BattleActionHeaderReference header = new(NativeBattleRetainedActionPackets.HeaderCapacity);
        (NativeBattleDescriptorState state, int slot) = NativeBattleDescriptorState.Clear().EnqueueAction(128, header);
        Assert.Equal(header, state.Packets[slot].Header);
        Assert.Throws<NotSupportedException>(() => state.Packets[slot].Argument);
        (state, int task) = state.AppendTask(NativeBattleDescriptorTaskKind.Action104, slot);
        Assert.Equal(header, state.Tasks[task].Header);
        state.Validate();

        (state, slot) = NativeBattleDescriptorState.Clear().EnqueueAction(128, new BattleActionHeaderReference(0));
        Assert.Equal(NativeBattleEffectParameterWindow.HeaderBase, state.Packets[slot].Argument);
    }
}
