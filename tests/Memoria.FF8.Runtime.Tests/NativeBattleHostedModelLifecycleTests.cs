using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Reflection;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleHostedModelLifecycleTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly BattlePartyActorModel LeadAlly = new(new("ally-0"));
    private static readonly BattlePartyActorModel FourthAlly = new(new("ally-3"));
    private static readonly BattlePartyActorModel MissingAlly = new(new("ally-4"));
    private static readonly BattlePartyActorModel LastAlly = new(new("ally-10"));
    private static readonly BattleEnemyActorModel FifthEnemy = new(new("enemy-4"));
    private static readonly BattleEnemyActorModel LastEnemy = new(new("enemy-13"));
    private static readonly BattleEnemyActorModel ForeignEnemy = new(new("wrong-enemy"));
    private static readonly NativeBattlePoseSource StandingPose = CreatePose([2]);
    private static readonly NativeBattleGraphicsResource PartySequence = new([1, 0, 4, 0, 0x91, 0, 17, 0xA0, 0, 0xA1]) { AnimationFrames = [2], TextBank = ["Party text"], PoseSource = StandingPose };
    private static readonly NativeBattleGraphicsResource EnemySequence = new([1, 0, 4, 0, 0xB8, 12, 4, 0x91, 0, 19, 0x9D, 0xA0, 0, 0xA1]) { AnimationFrames = [2], TextBank = ["Original enemy text"], PoseSource = StandingPose };

    [Fact]
    public void Hosted_aa_uses_current_header_participants_across_every_physical_occurrence()
    {
        NativeBattleModelSequenceContact source = new(new(2), LeadAlly, LeadAlly);
        NativeBattleContactPacket first = new(new(FifthEnemy, 0, 0, 0, 0, 23, 0), null) { Occurrence = new(4) };
        NativeBattleContactPacket second = new(new(LastEnemy, 0, 0, 8, 0, 51, 0) { CoverSource = LastAlly },
            new(FourthAlly, 0, 0, 8, 0, 5, 0) { CoverSource = MissingAlly }) { Occurrence = new(5) };

        Assert.True(source.OwnsContacts([first, second]));
        Assert.True((source with { Owner = FifthEnemy }).OwnsContacts([first, second]));
        Assert.True((source with { Owner = LastEnemy }).OwnsContacts([first, second]));
        Assert.True((source with { Owner = FourthAlly }).OwnsContacts([first, second]));
        Assert.True((source with { Owner = LastAlly }).OwnsContacts([first, second]));
        Assert.True((source with { Owner = MissingAlly }).OwnsContacts([first, second]));
        Assert.True((source with { Owner = ForeignEnemy, ReflectedCaster = ForeignEnemy }).OwnsContacts([first, second]));
        Assert.False((source with { Owner = ForeignEnemy }).OwnsContacts([first, second]));
        Assert.False((source with { Owner = LastEnemy }).OwnsContacts([first]));
        Assert.False((source with { Owner = LastAlly }).OwnsContacts([first]));
    }

    [Fact]
    public void Hosted_ordinary_aa_waits_for_the_exact_descriptor_to_select_the_action_sequence()
    {
        BattleActionHeaderReference header = new(0);
        var (queued, packetSlot) = NativeBattleDescriptorState.Clear().Enqueue(104, 0, NativeBattleEffectParameterWindow.HeaderBase);
        var (descriptors, taskSlot) = queued.AppendTask(NativeBattleDescriptorTaskKind.Action104, packetSlot);
        byte serial = descriptors.Packets[packetSlot].Serial;
        BattlePresentationProcess.HostedPresentationInvocation action = new(1, packetSlot, serial, header);
        NativeBattleActionGraphicsState ordinary = new(header, new BattleRetainedModelReference.CanonicalOwner(FifthEnemy), new(0), BattleRetainedModelSelection.Empty, BattleRetainedModelSelection.Empty, null, null, 0, null, 0x50BB00);
        NativeBattleGraphicsState graphics = Graphics(Session(expanded: true)) with { ActionGraphics = ordinary, Descriptors = descriptors };

        Assert.True(BattlePresentationProcess.IsOrdinaryActionSequencePending(graphics, action, header));
        Assert.False(BattlePresentationProcess.IsOrdinaryActionSequencePending(graphics, action with { DescriptorSerial = unchecked((byte)(serial + 1)) }, header));
        Assert.False(BattlePresentationProcess.IsOrdinaryActionSequencePending(graphics, action, header.Advance(1)));
        Assert.False(BattlePresentationProcess.IsOrdinaryActionSequencePending(graphics with { ActionGraphics = ordinary with { Callback = 0x50A9A0 } }, action, header));

        NativeBattleDescriptorTask task = descriptors.Tasks[taskSlot];
        NativeBattleDescriptorState selected = descriptors with { Tasks = descriptors.Tasks.SetItem(taskSlot, task with { Payload = task.Payload.SetItem(1, 3) }) };
        Assert.False(BattlePresentationProcess.IsOrdinaryActionSequencePending(graphics with { Descriptors = selected }, action, header));
    }

    [Fact]
    public void Bomb_director_and_source_sequence_share_one_logical_contact_in_the_current_frame()
    {
        NativeBattleContactPacket bomb = new(new(FifthEnemy, 0, 0, 0, 0, 0, 0), null) { Occurrence = new(4) };
        NativeBattleContactPacket other = bomb with { Occurrence = new(5) };
        NativeBattleModelLifecycleServices services = new([]);
        services.EmitContact(bomb, origin: NativeBattleContactOrigin.BombGlowDirector);
        services.EmitContact(other, origin: NativeBattleContactOrigin.SourceModelSequence);
        services.EmitContact(bomb with { }, origin: NativeBattleContactOrigin.SourceModelSequence);
        Assert.Equal(new[] { 4, 5 }, services.ReadOrderedReceipts().OfType<NativeBattlePresentationContactReceived>().Select(receipt => receipt.Packet.Occurrence!.Value.Ordinal));

        services.EmitContact(bomb, origin: NativeBattleContactOrigin.SourceModelSequence);
        Assert.Equal(3, services.ReadOrderedReceipts().Length);
        NativeBattleModelLifecycleServices next = new([]);
        next.EmitContact(bomb, origin: NativeBattleContactOrigin.SourceModelSequence);
        Assert.Equal(bomb, Assert.IsType<NativeBattlePresentationContactReceived>(Assert.Single(next.ReadOrderedReceipts())).Packet);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Paired_model_sequences_share_only_the_same_physical_header_occurrence(bool companionFirst)
    {
        NativeBattleModelSequenceContact source = new(new(2), FifthEnemy, FifthEnemy);
        NativeBattleModelSequenceContact companion = source with { Owner = LastEnemy };
        NativeBattleContactPacket packet = new(new(FifthEnemy, 0, 0, 0, 0, 23, 0), null) { Occurrence = new(4) };
        NativeBattleContactPacket independent = packet with { Occurrence = new(5) };
        NativeBattleModelLifecycleServices services = new([]);
        var (first, second) = companionFirst ? (companion, source) : (source, companion);

        services.EmitContact(packet, sequenceContact: first);
        services.EmitContact(independent, sequenceContact: first);
        services.EmitContact(packet with { }, sequenceContact: second);
        services.EmitContact(independent with { }, sequenceContact: second);

        Assert.Equal(new[] { 4, 5 }, services.ReadOrderedReceipts().OfType<NativeBattlePresentationContactReceived>().Select(receipt => receipt.Packet.Occurrence!.Value.Ordinal));
        services.EmitContact(packet, sequenceContact: second);
        Assert.Equal(3, services.ReadOrderedReceipts().Length);

        NativeBattleModelLifecycleServices nextFrame = new([]);
        nextFrame.EmitContact(packet, sequenceContact: second);
        Assert.Same(packet, Assert.IsType<NativeBattlePresentationContactReceived>(Assert.Single(nextFrame.ReadOrderedReceipts())).Packet);
    }

    [Fact]
    public void Duplicate_contact_guard_still_receives_unmatched_model_sequence_deliveries()
    {
        NativeBattleModelSequenceContact source = new(new(2), FifthEnemy, FifthEnemy);
        NativeBattleModelSequenceContact companion = source with { Owner = LastEnemy };
        NativeBattleContactPacket packet = new(new(FifthEnemy, 0, 0, 0, 0, 23, 0), null) { Occurrence = new(4) };

        AssertBothPublish(source, source, packet);
        AssertBothPublish(source, companion with { Header = new(3) }, packet);
        AssertBothPublish(companion, companion with { Owner = ForeignEnemy }, packet);
        AssertBothPublish(source, companion with { HeaderSource = ForeignEnemy }, packet);
        AssertBothPublish(source, companion, packet with { Primary = packet.Primary with { Amount6 = 24 } });
        AssertBothPublish(source, null, packet);

        void AssertBothPublish(NativeBattleModelSequenceContact first, NativeBattleModelSequenceContact? second, NativeBattleContactPacket secondPacket)
        {
            NativeBattleModelLifecycleServices services = new([]);
            services.EmitContact(packet, sequenceContact: first);
            services.EmitContact(secondPacket, sequenceContact: second);
            Assert.Equal(2, services.ReadOrderedReceipts().Length);
        }
    }

    [Fact]
    public void Shared_loop_visits_extended_bound_rows_and_emits_ordered_receipts_without_mutating_actors()
    {
        BattleSession session = Session(expanded: true);
        BattleModelRoster roster = session.ReadBattlePresentationRoster();
        NativeBattleGraphicsState graphics = Graphics(session);
        graphics = graphics with
        {
            ActorModels = graphics.ActorModels.Set(FourthAlly, Sequenced(0)).Set(LastAlly, Sequenced(0)).Set(FifthEnemy, Removing()).Set(LastEnemy, Sequenced(20))
        };
        NativeBattleModelLifecycleServices services = session.CaptureModelLifecycleServices(roster);
        var before = ObserveActors(session);
        var logicalIndex = (Dictionary<string, BattleCombatant>)typeof(BattleSession).GetField("byId", PrivateInstance)!.GetValue(session)!;
        logicalIndex.Clear();

        NativeBattleGraphicsState advanced = Advance(session, graphics, services);

        Assert.Equal(before, ObserveActors(session));
        Assert.Equal(1, advanced.ActorModels.Get(FourthAlly).SequenceFrame);
        Assert.Equal(1, advanced.ActorModels.Get(LastAlly).SequenceFrame);
        Assert.Equal(0, advanced.ActorModels.Get(FifthEnemy).Flags0);
        Assert.Equal(1, advanced.ActorModels.Get(LastEnemy).SequenceFrame);
        Assert.Collection(services.ReadReceipts(),
            item => Assert.Equal(new NativeBattleModelTextPublished(FourthAlly, "ally-3", "Party text", 17, null), item),
            item => Assert.Equal(new NativeBattleModelTextPublished(LastAlly, "ally-10", "Party text", 17, null), item),
            item => Assert.Equal(new NativeBattleModelParticipantReleased(FifthEnemy, "enemy-4"), item),
            item => Assert.Equal(new NativeBattleModelTextPublished(LastEnemy, "enemy-13", "Original enemy text", 19, BattleTextIdentity.Enemy(43, 0)), item),
            item => Assert.Equal(new NativeBattleModelParticipantSuspended(LastEnemy, "enemy-13", 1), item));
        NativeBattlePresentationSoundCommitted sound = Assert.Single(services.ReadOrderedReceipts().OfType<NativeBattlePresentationSoundCommitted>());
        Assert.Equal("enemy-13", sound.ActorId);
        Assert.Equal(12u, sound.Sound.Sound);
        Assert.NotNull(sound.Sequence);
        Assert.Empty(session.Events);
    }

    [Fact]
    public void Sparse_roster_visits_only_bound_owners()
    {
        BattleSession session = Session(expanded: true, sparse: true);
        BattleModelRoster roster = session.ReadBattlePresentationRoster();
        NativeBattleGraphicsState graphics = Graphics(session);
        graphics = graphics with { ActorModels = graphics.ActorModels.Set(LastAlly, Sequenced(0)) };
        NativeBattleModelLifecycleServices services = session.CaptureModelLifecycleServices(roster);

        NativeBattleGraphicsState advanced = Advance(session, graphics, services);

        Assert.False(services.Facts.ContainsKey(MissingAlly));
        Assert.False(advanced.ActorModels.Contains(MissingAlly));
        Assert.Equal("ally-10", Assert.Single(services.ReadReceipts()).ActorId);
    }

    [Fact]
    public void Shared_loop_parses_AB_and_emits_the_registered_process_widget_without_changing_logical_state()
    {
        NativeBattleGraphicsResource ab = new([1, 0, 4, 0, 0xAB, 1, 0, 0xA0, 1, 0xA1, 0xA0, 0, 0xA1]) { AnimationFrames = [15, 9], PoseSource = CreatePose([15, 9]) };
        BattleSession session = Session(expanded: true, fourthAllyResource: ab);
        BattleModelRoster roster = session.ReadBattlePresentationRoster();
        NativeBattleGraphicsState graphics = Graphics(session);
        graphics = graphics with { ActorModels = graphics.ActorModels.Set(FourthAlly, Sequenced(0)), UiServices = NativeBattleUiServices.Initialize() };
        NativeBattleModelLifecycleServices services = session.CaptureModelLifecycleServices(roster);
        var before = ObserveActors(session);
        NativeBattleGraphicsState originalGraphics = session.Presentation!.Graphics;
        MethodInfo captureLimits = typeof(BattleSession).GetMethod("CaptureNativeLimits", PrivateInstance)!;
        string limits = NativeBattleTestSnapshots.Json((BattleNativeLimitState[])captureLimits.Invoke(session, null)!);

        NativeBattleGraphicsState advanced = Advance(session, graphics, services);

        NativeBattleTriggerWidget widget = Assert.IsType<NativeBattleTriggerWidget>(advanced.TriggerWidget);
        Assert.Equal(FourthAlly, widget.Actor);
        Assert.Equal((byte?)1, widget.SourceSequence);
        Assert.Equal(0, widget.SourceAbOffset);
        Assert.True(widget.Visible);
        Assert.Equal((sbyte)6, advanced.UiServices!.Menu957);
        Assert.Equal(new NativeBattleModelTriggerRegistered(FourthAlly, "ally-3", widget), Assert.Single(services.ReadReceipts()));
        Assert.Equal(before, ObserveActors(session));
        Assert.Equal(limits, NativeBattleTestSnapshots.Json((BattleNativeLimitState[])captureLimits.Invoke(session, null)!));
        Assert.Same(originalGraphics, session.Presentation.Graphics);
        Assert.Empty(session.Events);
    }

    [Fact]
    public void Countdown_timer_selection_uses_signed_facts_captured_from_the_current_allocation()
    {
        BattleSession session = Session(expanded: true);
        BattleCombatant actor = session.Combatants.Single(actor => actor.Id == "ally-3");
        actor.NativeStatusTimers[12] = -1111;
        actor.NativeStatusTimers[10] = -23;
        NativeBattleModelLifecycleServices services = session.CaptureModelLifecycleServices(session.ReadBattlePresentationRoster());
        actor.NativeStatusTimers[12] = 290;
        MethodInfo timers = typeof(BattlePresentationProcess).GetMethod("ReadModelCountdownTimers", PrivateInstance)!;

        var (doom, petrify) = ((short, short))timers.Invoke(session.Presentation!, [Graphics(session), FourthAlly, services.Facts[FourthAlly]])!;

        Assert.Equal((short)-1111, doom);
        Assert.Equal((short)-23, petrify);
        var glyphs = NativeBattleStatusCountdowns.Layout50A410(0x82000, 10, 20, 30, 0, doom, petrify);
        Assert.Equal(2, glyphs.Length);
        Assert.All(glyphs, item => Assert.Equal(new byte[] { 0x18, 0 }, item.Glyphs));
    }

    [Theory]
    [InlineData("missing facts")]
    [InlineData("wrong fact identity")]
    [InlineData("unplanned model")]
    [InlineData("wrong late identity")]
    [InlineData("wrong late side")]
    [InlineData("extra hole facts")]
    public void Malformed_hosted_bank_fails_before_any_model_side_effect(string malformed)
    {
        BattleSession session = Session(expanded: true, sparse: true);
        BattleModelRoster roster = session.ReadBattlePresentationRoster();
        NativeBattleGraphicsState graphics = Graphics(session);
        graphics = graphics with { ActorModels = graphics.ActorModels.Set(LeadAlly, Sequenced(0)) };
        NativeBattleModelLifecycleServices services = session.CaptureModelLifecycleServices(roster);
        switch (malformed)
        {
            case "missing facts":
                services = new(services.Facts.Remove(LastEnemy));
                break;
            case "wrong fact identity":
                services = new(services.Facts.SetItem(LastEnemy, services.Facts[LastEnemy] with { ActorId = "wrong" }));
                break;
            case "unplanned model":
                graphics = graphics with { ActorModels = graphics.ActorModels.Add(ForeignEnemy, new(0)) };
                break;
            case "wrong late identity":
                graphics = graphics with { ActorModels = graphics.ActorModels.ReplaceOwner(LastEnemy, ForeignEnemy, new(0)) };
                break;
            case "wrong late side":
                services = new(services.Facts.SetItem(LastEnemy, services.Facts[LastEnemy] with { IsParty = true }));
                break;
            case "extra hole facts":
                services = new(services.Facts.Add(MissingAlly, new("ally-4", true, 0, 0, 0)));
                break;
        }
        NativeBattleEffectMemory memory = session.Presentation!.Memory;
        var actors = ObserveActors(session);

        TargetInvocationException error = Assert.Throws<TargetInvocationException>(() => Advance(session, graphics, services));

        Assert.IsType<InvalidDataException>(error.InnerException);
        Assert.Same(memory, session.Presentation?.Memory);
        Assert.Equal(actors, ObserveActors(session));
        Assert.Empty(session.Events);
        if (services is not null)
        {
            Assert.Empty(services.ReadReceipts());
        }
    }

    private static BattleSession Session(bool expanded, NativeBattleGraphicsResource? fourthAllyResource = null, bool sparse = false)
    {
        BattleDefinition definition = new()
        {
            Combatants = Enumerable.Range(0, expanded ? 11 : 1).Select(index => new BattleCombatantDefinition { Id = $"ally-{index}", Name = "Ally", IsPlayer = true })
                .Concat(Enumerable.Range(0, expanded ? 14 : 1).Select(index => new BattleCombatantDefinition { Id = $"enemy-{index}", Name = "Enemy", ModelId = 30 + index })).ToArray(),
            NativeGlobalSoundProcess = NativeGlobalSoundProcess.FromBufferlessColdProcess(),
            LimitProgress = new(new string('0', 64), 0, 0, 0, 0, [0, 0, 0, 0, 0, 0, 0, 0]) { Options978 = 0 }
        };
        BattleSession session = new(definition, BattleAtbMode.TurnBased);
        if (sparse)
        {
            session.Combatants.Single(actor => actor.Id == MissingAlly.Actor.ActorId).BindRosterSlot(null, bindNative: false);
        }
        NativeBattleGraphicsRules rules = new(NativeFieldRuntimeProfile.FF8EnExecutableHash, [], []) { SummonColors = NativeBattleGteColorInterpolation.CodeConstants45F270 };
        ImmutableArray<NativeBattleGraphicsBinding> bindings = definition.Combatants.Select(actor => new NativeBattleGraphicsBinding(actor.Id, actor.IsPlayer ? (byte)0 : (byte)20, actor.IsPlayer ? (actor.Id == FourthAlly.Actor.ActorId ? fourthAllyResource : null) ?? PartySequence : EnemySequence)).ToImmutableArray();
        NativeBattleHostedTestFixture.BindProcess(session, Graphics(session), new(rules, bindings, []));
        if (expanded)
        {
            BindPresentationResources(session, session.ReadBattlePresentationRoster(), fourthAllyResource);
        }
        NativeBattleHostedTestFixture.SetProperty(session.Presentation!, nameof(BattlePresentationProcess.NativeEffectMemory), NativeBattleEffectMemory.FromColdProcess() with { ModelColorOverrides = NativeBattleModelColorOverrides.FromColdProcess() });
        NativeBattleHostedTestFixture.SetProperty(session.Presentation!, nameof(BattlePresentationProcess.NativeStage), NativeBattleStageState.FromColdProcess());
        return session;
    }

    private static void BindPresentationResources(BattleSession session, BattleModelRoster roster, NativeBattleGraphicsResource? extendedPartyResource = null, NativeBattleGraphicsResource? partyResource = null)
    {
        Dictionary<BattleModelOwner, NativeBattleEffectModelBinding> presentationBindings = roster.Owners.ToDictionary(owner => owner, owner =>
        {
            bool ally = owner.Side == BattleSide.Allies;
            NativeBattleGraphicsResource resource = ally ? (owner == FourthAlly ? extendedPartyResource : null) ?? partyResource ?? PartySequence : EnemySequence;
            return new NativeBattleEffectModelBinding(owner, new(0), resource);
        });
        NativeBattleHostedTestFixture.SetField(session.Presentation!, "presentationNativeTargets", presentationBindings);
    }

    private static NativeBattleGraphicsState Graphics(BattleSession session)
    {
        var (roster, aliases) = session.ReadBattlePresentationPacketBindings();
        return NativeBattleHostedTestFixture.Graphics(roster, aliases, _ => new(0), BattleContactTaskStorageContract.ExpandableArena);
    }

    private static NativeBattleGraphicsModel Sequenced(byte modelId)
    {
        return new(2)
        {
            Flags2 = 4,
            Flags8 = 0,
            ModelId4 = modelId,
            ResourceFlags44 = 1,
            Sequence = 1,
            SequenceState = new(),
            ScaleVectorAddress48 = 0,
            Transform = new(default, default, 0, 0, 4096),
            HasLinkedModelRing140 = false,
            Rotation12 = 0,
            Rotation14 = 0,
            Rotation16 = 0
        };
    }

    private static NativeBattleGraphicsModel Removing()
    {
        return new(2)
        {
            ModelId4 = 143,
            Flags2 = 0,
            Flags8 = 0,
            Kind5 = 5,
            Phase6 = 0,
            ResourceFlags44 = 1,
            Transform = new(default, default, 0, 0, 4096)
        };
    }

    private static (uint Flags, ushort Status, int Hp)[] ObserveActors(BattleSession session) => session.Combatants.Select(actor => (actor.NativeCombatantFlags, actor.NativeStatus0, actor.CurrentHp)).ToArray();

    private static NativeBattleGraphicsState Advance(BattleSession session, NativeBattleGraphicsState graphics, NativeBattleModelLifecycleServices services)
    {
        BattlePresentationProcess process = session.Presentation!;
        typeof(NativeBattleModelLifecycleServices).GetMethod("Validate", PrivateInstance)!.Invoke(services, [process.HostedPlannedModelRoster, graphics]);
        NativeBattleHostedTestFixture.SetField(process, "hostedFrameServices", services);
        try
        {
            return (NativeBattleGraphicsState)typeof(BattlePresentationProcess).GetMethod("AdvanceNativeLoadedModels", PrivateInstance)!.Invoke(process, [graphics, 0u, services])!;
        }
        finally
        {
            NativeBattleHostedTestFixture.SetField(process, "hostedFrameServices", null);
        }
    }

    private static NativeBattlePoseSource CreatePose(int[] animationSizes)
    {
        byte[] skeleton = new byte[64];
        skeleton[0] = 1;
        BinaryPrimitives.WriteInt16LittleEndian(skeleton.AsSpan(2), 4096);
        BinaryPrimitives.WriteInt16LittleEndian(skeleton.AsSpan(16), -1);
        NativeBattleDecodedPose neutral = new(default, [new(default, new(1024, 1024, 1024))], false);
        ImmutableArray<ImmutableArray<NativeBattleDecodedPose>> animations = [.. animationSizes.Select(frames => Enumerable.Repeat(neutral, frames).ToImmutableArray())];
        return new(skeleton.ToImmutableArray(), NativeBattleAnimationEncoder.Encode(animations));
    }

    private static void Set(BattleSession session, string property, object value) => typeof(BattlePresentationProcess).GetProperty(property)!.SetValue(session.Presentation!, value);
}
