using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleEffect165ComponentSourceTests
{
    [Fact]
    public void Installed_Lion_Heart_centers_its_camera_cut_and_retains_all_seventeen_contact_writers()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(game is not null, "Select installed original resources with MEMORIA_FF8_GAME_DIR.");
        GameSession session = GameWorld.CreateColdProcess(game!);
        session.StartNewGame();
        using GameWorld world = new(session, game!);
        BattleSession source = NativeBattleComponentSourceTests.PrepareComponentSource(world, NativeBattleComponentSourceTests.CreateComponentRequest(165));
        BattleDiagnosticComponentAdmission admission = GameWorld.ValidateEffectComponentSource(source, 165);
        Assert.Equal((byte)0, admission.OriginalActorIndex);
        Assert.Equal((byte)249, admission.Command);
        Assert.Equal((ushort)3, admission.Action);
        BattlePresentationProcess process = source.Presentation!;
        Assert.Equal(0, Assert.Single(source.Combatants, actor => actor.IsPlayer && actor.NativeActorIndex == 0).ModelId);
        BattleModelOwner target = process.FindOriginalActor(NativeBattleModelSlot.Decode(3))!;
        BattleActionHeaderReference reference = new(admission.HeaderIndex);
        NativeBattleActionHeaderSlot header = process.ActionPackets.ReadHeader(reference);
        Assert.Equal((byte)0, header.Sequence);
        NativeBattleContactPacket[] contacts = process.ActionPackets.ReadHeaderContacts(reference).ToArray();
        Assert.Equal(17, contacts.Length);
        Assert.All(contacts, contact =>
        {
            Assert.Equal(target, contact.Primary.Recipient);
            Assert.Equal(0, contact.Primary.Amount6);
            Assert.Equal(source.NativePresentationStatusMemory.Rows[3].Saved, contact.Primary.SavedStatuses4);
            Assert.Equal(source.NativePresentationStatusMemory.Rows[3].Battle, contact.Primary.BattleStatuses8);
            Assert.Null(contact.Secondary);
        });
        NativeBattleGraphicsState graphics = process.Graphics;
        NativeBattleStageState stage = process.NativeStage!;
        long? callback = source.NativeHostCallbacks;
        int events = source.Events.Count;
        var combat = source.Combatants.Select(actor => (actor.Id, actor.CurrentHp, actor.NativeStatus0, actor.NativeStatus1, actor.IsActive, actor.Hidden, actor.Untargetable, actor.Suspended)).ToArray();
        BattleSession fork = source.ForkForContinuation();
        List<NativeBattleContactPacket> consumed = [];
        NativeBattleCameraPose? nextCutPose = null;
        bool comparedCutContinuation = false;
        for (int frame = 0; frame < 2400 && consumed.Count < 17; frame++)
        {
            fork.AdvanceNativeGraphicsPresentation(BattlePresentationTiming.ElapsedForCallbacks(1));
            BattlePresentationProcess presentation = fork.Presentation!;
            if (presentation.LastFrameServices is { } services)
            {
                consumed.AddRange(services.ReadOrderedReceipts().OfType<NativeBattlePresentationContactReceived>().Select(receipt => receipt.Packet));
            }
            if (nextCutPose is not null && !comparedCutContinuation)
            {
                Assert.Equal(nextCutPose, presentation.NativeCamera!.CurrentPose);
                comparedCutContinuation = true;
            }
            if (nextCutPose is null && presentation.Graphics.OriginalEffect is { Binding.Effect: 165, Pools.Length: 2 } effect && effect.Pools[1].Slots[0] is { Callback: 0x5E9650 } task && task.ReadWord(12) == 91)
            {
                AssertCameraCut(presentation, task);
                BattleSession cutFork = fork.ForkForContinuation();
                cutFork.AdvanceNativeGraphicsPresentation(BattlePresentationTiming.ElapsedForCallbacks(1));
                BattlePresentationProcess continued = cutFork.Presentation!;
                Assert.Equal(92, continued.Graphics.OriginalEffect!.Pools[1].Slots[0].ReadWord(12));
                nextCutPose = Assert.IsType<NativeBattleCameraPose>(continued.NativeCamera!.CurrentPose);
            }
        }
        Assert.True(comparedCutContinuation);
        Assert.Equal(17, consumed.Count);
        Assert.All(consumed, contact => Assert.Equal(contacts[0], contact));
        Assert.Same(graphics, process.Graphics);
        Assert.Same(stage, process.NativeStage);
        Assert.Equal(callback, source.NativeHostCallbacks);
        Assert.Equal(events, source.Events.Count);
        Assert.Equal(header, process.ActionPackets.ReadHeader(reference));
        Assert.Equal(contacts, process.ActionPackets.ReadHeaderContacts(reference));
        Assert.Equal(combat, source.Combatants.Select(actor => (actor.Id, actor.CurrentHp, actor.NativeStatus0, actor.NativeStatus1, actor.IsActive, actor.Hidden, actor.Untargetable, actor.Suspended)).ToArray());
    }

    private static void AssertCameraCut(BattlePresentationProcess presentation, NativeBattleModulePoolTask task)
    {
        (byte[] bytes, bool[] known) = presentation.NativeFileStaging!.ReadSnapshot(0x23C58E0, 32);
        NativeBattleActionMatrix basis = NativeBattlePackedMatrix32.ReadMatrix(bytes, known);
        Assert.Equal(unchecked((short)task.ReadWord(16)), basis.X);
        Assert.Equal(unchecked((short)task.ReadWord(18)), basis.Y);
        Assert.Equal(unchecked((short)task.ReadWord(20)), basis.Z);
        NativeBattleGuardianCameraProcess camera = presentation.Memory.GuardianCameraProcess!;
        NativeBattleCameraPose pose = presentation.NativeCamera!.CurrentPose!;
        Assert.Equal(WorldPoint(camera.Eye.Current), pose.Eye);
        Assert.Equal(WorldPoint(camera.Target.Current), pose.Target);

        NativeBattleCameraPoint WorldPoint(NativeBattleVector local)
        {
            NativeBattleVector rotated = NativeBattleGfMatrices.RotateShort56C4F0(basis, local);
            return new(unchecked((short)(rotated.X + basis.X)), unchecked((short)(rotated.Y + basis.Y)), unchecked((short)(rotated.Z + basis.Z)));
        }
    }
}
