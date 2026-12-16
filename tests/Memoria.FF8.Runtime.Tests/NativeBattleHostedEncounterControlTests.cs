using System.Collections.Immutable;
using System.Reflection;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleHostedEncounterControlTests
{
    [Fact]
    public void Allocation_statistics_poll_after_a_typed_load_and_a_barrier_reuse_its_packet()
    {
        (_, BattleSession child, NativeBattleGraphicsState graphics, BattleModelOwner owner, NativeBattleModelLifecycleServices initialServices) = Fixture();
        BattleEnemyActorModel enemy = Assert.IsType<BattleEnemyActorModel>(owner);
        NativeBattleGraphicsBinding binding = new("reserve", 77, new([]));
        NativeBattleDescriptorModelSubject.PlannedLoad load = new(enemy, null, binding);
        var admission = new BattlePresentationProcess.HostedModelLoadAdmission(new BattlePresentationProcess.HostedDispatchControl.LoadEnemy(enemy, BattleRosterSlot.Enemy(0), null, 0, 77), binding, ImmutableHashSet<BattleModelOwner>.Empty, UsesOriginalSceneResource: true);
        var registry = new BattlePresentationProcess.HostedModelRegistry(graphics.ActorModels.Roster, ImmutableDictionary<BattleModelOwner, BattlePresentationProcess.HostedModelLoadAdmission>.Empty.Add(enemy, admission));
        var services = new NativeBattleModelLifecycleServices(initialServices.Facts) { Allocation = new(enemy, 0, false) };
        NativeBattleHostedTestFixture.SetField(child.Presentation!, "hostedModelRegistry", registry);
        NativeBattleHostedTestFixture.SetField(child.Presentation!, "hostedFrameServices", services);

        (NativeBattleDescriptorState descriptors, int slot) = graphics.Descriptors.EnqueuePlannedLoad(102, 128, 0, load, 77);
        (descriptors, int barrierSlot) = descriptors.RemoveFirst().Enqueue(112, 128, 0);
        (descriptors, int callbackSlot) = descriptors.RemoveFirst().Enqueue(113, 128, 0x48AD10);
        Assert.Equal(slot, barrierSlot);
        Assert.Equal(slot, callbackSlot);

        NativeBattleGraphicsState advanced = AdvanceDescriptors(child, graphics with { Descriptors = descriptors });
        Assert.Equal(byte.MaxValue, advanced.Descriptors.Packets[callbackSlot].PriorityState);
        Assert.Equal(new NativeBattleAllocationStatisticsRequested(enemy, 0), Assert.Single(services.ReadReceipts()));
        NativeBattleDescriptorPacket followup = Assert.Single(advanced.Descriptors.Queue.Select(queued => advanced.Descriptors.Packets[queued]), packet => packet.Command == 103);
        Assert.Equal(load, followup.ModelSubject);
    }

    [Fact]
    public void Effect20_schedules_its_current_hosted_model_activation_and_rejects_missing_or_stale_owners()
    {
        (_, BattleSession child, NativeBattleGraphicsState graphics, BattleModelOwner owner, NativeBattleModelLifecycleServices services) = Fixture();
        BattleModelOwner retired = new BattleEnemyActorModel(new("retired"));
        AssertRejected(child, "QueueEffectPresentationActivation", graphics, retired);
        NativeBattleHostedTestFixture.SetField(child.Presentation!, "hostedFrameServices", new NativeBattleModelLifecycleServices(services.Facts.Remove(owner)));
        AssertRejected(child, "QueueEffectPresentationActivation", graphics, owner);
        Assert.Empty(graphics.Descriptors.Queue);

        NativeBattleHostedTestFixture.SetField(child.Presentation!, "hostedFrameServices", services);
        NativeBattleGraphicsState queued = Assert.IsType<NativeBattleGraphicsState>(Invoke(child.Presentation!, "QueueEffectPresentationActivation", graphics, owner));
        int slot = Assert.Single(queued.Descriptors.Queue);
        NativeBattleDescriptorPacket descriptor = queued.Descriptors.Packets[slot];
        Assert.Equal((ushort)113, descriptor.Command);
        Assert.Equal(0x487670u, descriptor.Argument);
        Assert.Equal(owner, Assert.IsType<NativeBattleDescriptorModelSubject.ExplicitModel>(descriptor.ModelSubject).Owner);
        Assert.Empty(services.ReadOrderedReceipts());

        NativeBattleGraphicsState completed = AdvanceDescriptors(child, queued);
        Assert.Equal(slot, Assert.Single(completed.Descriptors.Queue));
        Assert.Equal(byte.MaxValue, completed.Descriptors.Packets[slot].PriorityState);
        NativeBattleModelParticipantActivated receipt = Assert.IsType<NativeBattleModelParticipantActivated>(Assert.Single(services.ReadOrderedReceipts()));
        Assert.Equal(owner, receipt.Owner);
        Assert.Equal("reserve", receipt.ActorId);

        NativeBattleGraphicsState drained = AdvanceDescriptors(child, completed);
        Assert.Empty(drained.Descriptors.Queue);
        Assert.Same(receipt, Assert.Single(services.ReadOrderedReceipts()));
    }

    [Fact]
    public void Effect76_delivers_hosted_file_audio_and_its_original_actor_text_once_in_order()
    {
        (BattleSession logical, BattleSession child, NativeBattleGraphicsState graphics, BattleModelOwner owner, NativeBattleModelLifecycleServices services) = Fixture();
        BattlePresentationProcess process = child.Presentation!;
        Assert.Throws<InvalidDataException>(() => process.QueueNativeEffectActorText4876F0(graphics, new BattleEnemyActorModel(new("retired")), 1, 60));
        Assert.Throws<InvalidDataException>(() => process.QueueNativeEffectActorText4876F0(graphics, owner, 2, 60));
        Assert.Empty(services.ReadOrderedReceipts());
        _ = Invoke(child.Presentation!, "PublishNativeEffect76WaveRequest", new NativeBattleEffect76WaveRequest46CBB0(0, "field2.fs", 127));
        NativeBattleGraphicsState queued = process.QueueNativeEffectActorText4876F0(graphics, owner, 1, 60);
        NativeBattleDescriptorPacket descriptor = queued.Descriptors.Packets[Assert.Single(queued.Descriptors.Queue)];
        Assert.Equal((ushort)8, descriptor.Command);
        Assert.Equal((byte)240, descriptor.PriorityState);
        Assert.Equal((short)60, descriptor.ScalarWord8);
        Assert.Collection(services.ReadOrderedReceipts(),
            next => Assert.IsType<NativeBattlePresentationFileAudioRequested>(next),
            next => Assert.Equal(owner, Assert.IsType<NativeBattleModelTurnAdvanceStopRequested>(next).Owner));

        NativeBattleGraphicsState stepped = AdvanceDescriptors(child, queued);
        AdvanceDescriptors(child, stepped);
        NativeBattlePresentationDescriptorText text = Assert.Single(services.ReadOrderedReceipts().OfType<NativeBattlePresentationDescriptorText>());
        Assert.Equal("original text", text.Message.Message);
        Assert.Equal("reserve", text.Message.ActorId);
        _ = typeof(BattleSession).GetMethod("ApplyExpandedHostedFrameReceipts", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(logical, [services, null]);
        Assert.Collection(logical.Events.Where(entry => entry.Kind is "NativeText" or "NativeFileAudio"),
            audio =>
            {
                NativeBattleFileAudioRequest request = Assert.IsType<NativeBattleFileAudioRequest>(audio.NativeFileAudio);
                Assert.Equal("field2.fs", request.ResourceName);
                Assert.Equal(127, request.Gain);
            },
            message =>
            {
                Assert.Equal("original text", message.Message);
                Assert.Equal(60, message.Amount);
                Assert.Equal(BattleTextIdentity.Enemy(77, 1), message.NativeTextIdentity);
            });
    }

    private static (BattleSession Logical, BattleSession Child, NativeBattleGraphicsState Graphics, BattleModelOwner Owner, NativeBattleModelLifecycleServices Services) Fixture()
    {
        BattleDefinition definition = new()
        {
            Combatants = [new() { Id = "party", IsPlayer = true, Name = "Party" }, new() { Id = "reserve", Name = "Reserve", ModelId = 77 }],
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeGlobalSoundProcess = NativeGlobalSoundProcess.FromBufferlessColdProcess()
        };
        BattleSession logical = new(definition, BattleAtbMode.TurnBased);
        BattleSession child = new(definition, BattleAtbMode.TurnBased);
        (BattleModelRoster roster, NativeBattleModelAliases aliases) = logical.ReadBattlePresentationPacketBindings();
        BattleModelOwner owner = logical.ReadPresentationModelOwner("reserve");
        NativeBattleGraphicsState graphics = NativeBattleHostedTestFixture.Graphics(roster, aliases, _ => new(0)) with { EntryReady = true, EntryLifecycle = 4 };
        NativeBattleGraphicsResource original = new([0, 0]) { TextBank = ["", "original text"] };
        NativeBattleGraphicsRules rules = new(NativeFieldRuntimeProfile.FF8EnExecutableHash, Enumerable.Repeat((sbyte)-1, 16).ToImmutableArray(), Enumerable.Repeat((sbyte)-1, 32).ToImmutableArray());
        NativeBattleHostedTestFixture.BindProcess(child, graphics, new(rules, [new("reserve", 93, original)], []));
        NativeBattleModelLifecycleServices services = logical.CaptureModelLifecycleServices(roster);
        NativeBattleHostedTestFixture.SetField(child.Presentation!, "hostedFrameServices", services);
        return (logical, child, graphics, owner, services);
    }

    private static NativeBattleGraphicsState AdvanceDescriptors(BattleSession child, NativeBattleGraphicsState graphics)
    {
        typeof(BattlePresentationProcess).GetProperty(nameof(BattlePresentationProcess.NativeGraphics))!.SetValue(child.Presentation!, graphics);
        return Assert.IsType<NativeBattleGraphicsState>(Invoke(child.Presentation!, "AdvanceNativeDescriptors", graphics));
    }

    private static object? Invoke(BattlePresentationProcess owner, string method, params object?[] arguments)
    {
        return typeof(BattlePresentationProcess).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(owner, arguments);
    }

    private static void AssertRejected(BattleSession child, string method, params object?[] arguments)
    {
        TargetInvocationException rejection = Assert.Throws<TargetInvocationException>(() => Invoke(child.Presentation!, method, arguments));
        Assert.IsType<InvalidDataException>(rejection.InnerException);
    }

}
