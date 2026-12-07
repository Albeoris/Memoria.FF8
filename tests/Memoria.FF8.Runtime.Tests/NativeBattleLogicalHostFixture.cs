using System.Runtime.CompilerServices;

namespace Memoria.FF8.Runtime.Tests;

internal static class NativeBattleLogicalHostFixture
{
    internal static BattleSession CreateHosted(BattleDefinition definition, BattleAtbMode mode = BattleAtbMode.TurnBased, Func<BattleSession, BattleModelOwner, BattleRosterSlot, NativeBattleGraphicsBinding>? prepareModelBinding = null, byte atbSpeedMultiplier = 5, byte nativeBattleSpeed = 0, bool preserveSceneSlots = false)
    {
        int sceneSlot = 0;
        definition = definition with
        {
            Combatants = definition.Combatants.Select(actor => actor.IsPlayer ? actor : actor with { SceneSlot = preserveSceneSlots ? actor.SceneSlot : sceneSlot++, Information246 = 0 }).ToArray(),
            NativeClockRules = new(atbSpeedMultiplier),
            NativeBattleSpeed = nativeBattleSpeed,
            NativeMessageSpeed = definition.NativeMessageSpeed ?? 1,
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeFieldBattleRules = definition.NativeFieldBattleRules ?? 0,
            NativeSavedOptions = definition.NativeSavedOptions ?? 0x00020001,
            NativeKnownMagic = definition.NativeKnownMagic ?? new(NativeInputConfiguration.OriginalInitHash, [0, 0]),
            StageId = 0,
            NativeStageSource = new(0, [], [], new("stage", [])) { PhysicalSource = new(1, 0, []) },
            NativeStageCameraBank = new([]),
            NativeEntryWaveFile = new(0, "entry", []),
            NativeMusicProcess = new(new(1, null, null, null, 0, null), 0, null),
            NativeGlobalSoundProcess = NativeGlobalSoundProcess.FromBufferlessColdProcess(),
            NativeGlobalRandom = new(123),
            NativeRetainedMemory = definition.NativeRetainedMemory ?? NativeBattleRetainedMemory.FromColdProcess()
        };
        NativeBattleGraphicsResource model = new([0, 0]) { AnimationFrames = [1], ModelLoadSources = [new(0, false, 0, 1, "body", [])] };
        NativeBattleGraphicsBinding[] bindings = definition.Combatants.Where(actor => actor.InitialActive).Select(actor => new NativeBattleGraphicsBinding(actor.Id, checked((byte)(actor.IsPlayer ? actor.ModelId : actor.ModelId + 16)), model) { InitialPosition = new(0, 0, 0) }).ToArray();
        var graphics = NativeBattleHostedTestFixture.PrimitiveExecutionGraphics(NativeBattleHostedTestFixture.CreateGraphicsDefinition(bindings));
        BattleSession battle = new(definition, mode);
        battle.AttachPresentation(new(definition, graphics), prepareModelBinding);
        BattlePresentationProcess process = battle.Presentation!;
        var (roster, aliases) = battle.ReadBattlePresentationPacketBindings();
        NativeBattleGraphicsState bound = NativeBattleHostedTestFixture.Graphics(roster, aliases, owner => preserveSceneSlots && owner is BattleEnemyActorModel enemy
            ? new NativeBattleGraphicsModel(2) { ModelId4 = checked((byte)(battle.Combatants.Single(actor => actor.Id == enemy.Actor.ActorId).ModelId + 16)), Flags2 = 0, Flags8 = 0, Kind5 = 0, Phase6 = 0, ResourceFlags44 = 0x41, SequenceState = new() }
            : preserveSceneSlots ? new NativeBattleGraphicsModel(0) { Flags8 = 0, ResourceFlags44 = 0x40 } : new NativeBattleGraphicsModel(0));
        SetNativeGraphics(process, process.Graphics with
        {
            ActorModels = bound.ActorModels,
            NativeBindings = bound.NativeBindings,
            Descriptors = NativeBattleDescriptorState.Clear(),
            EntryReady = true,
            EntryLifecycle = 4,
            UiServices = NativeBattleUiServices.Initialize()
        });
        EntryDescriptors(process)!.Clear();
        battle.ActivateExpandedHostedClock();
        return battle;
    }

    internal static BattleSession RestoreHosted(BattleSnapshot continuation, Func<BattleSession, BattleModelOwner, BattleRosterSlot, NativeBattleGraphicsBinding>? prepareModelBinding = null)
    {
        BattleSession battle = BattleSession.Restore(continuation);
        battle.AttachRestoredPresentation(continuation.PresentationContinuation!.Resources, continuation, prepareModelBinding);
        return battle;
    }

    internal static void StepDraw(BattleSession battle)
    {
        StepHosted(battle, prepareDraw: true);
    }

    internal static void StepHosted(BattleSession battle, bool prepareDraw = false, bool advanceClock = true, bool advanceModelCallbacks = false)
    {
        BattlePresentationProcess process = battle.Presentation!;
        if (ReadInvocation(process) is { } invocation)
        {
            DeliverContacts(battle, process, invocation, advanceModelCallbacks);
            return;
        }

        if (advanceClock && battle.Mode != BattleAtbMode.TurnBased)
        {
            battle.AdvanceExpandedUiAtbService(process.Graphics.UiServices!);
        }
        DispatchTurnBasedFrameCore(battle);
        if (ReadInvocation(process) is null)
        {
            PumpDescriptors(battle, process, null, advanceModelCallbacks);
        }
        if (prepareDraw && battle.ActiveAction is { Ability: BattleAbility.Draw, Phase: BattleActionPhase.Windup })
        {
            DispatchTurnBasedFrameCore(battle);
        }
        if (ReadInvocation(process) is { } started)
        {
            SetNativeGraphics(process, BeginNativeActionGraphics(process, process.Graphics, started.Header));
        }
    }

    private static void DeliverContacts(BattleSession battle, BattlePresentationProcess process, BattlePresentationProcess.HostedPresentationInvocation invocation, bool advanceModelCallbacks)
    {
        // Supply the synthetic presentation callback from the invocation's published packet group.
        // The native descriptor pump still retires the exact invocation and issues its completion receipt.
        NativeBattleModelLifecycleServices services = CaptureHostedModelLifecycleServices(battle, process.HostedPlannedModelRoster, HostedModelRegistry(process));
        NativeBattleActionPacketsState packets = process.NativeActionPackets;
        int headers = packets.ReadHeader(invocation.Header).ReadRepeatModeMinusOne() + 1;
        for (int index = 0; index < headers; index++)
        {
            foreach (NativeBattleContactPacket packet in packets.ReadHeaderContacts(invocation.Header.Advance(index)))
            {
                services.EmitContact(packet, invocation: invocation);
            }
        }
        ApplyExpandedHostedFrameReceipts(battle, services, invocation.Token);

        NativeBattleDescriptorState descriptors = process.Graphics.Descriptors;
        NativeBattleDescriptorPacket pending = descriptors.Packets[invocation.DescriptorSlot];
        Assert.Equal((ushort)104, pending.Command);
        Assert.Equal(invocation.DescriptorSerial, pending.Serial);
        Assert.Equal(invocation.Header, pending.Header);
        descriptors = descriptors.Advance(
            (state, slot) =>
            {
                Assert.Equal(invocation.DescriptorSlot, slot);
                return new(state, 8);
            },
            (_, _) => throw new InvalidOperationException("Fixture should start at its pending action descriptor."));
        SetNativeGraphics(process, process.Graphics with { Descriptors = descriptors.SetPacketState(invocation.DescriptorSlot, 255) });
        PumpDescriptors(battle, process, invocation.Token, advanceModelCallbacks);
    }

    private static void PumpDescriptors(BattleSession battle, BattlePresentationProcess process, long? token, bool advanceModelCallbacks)
    {
        if (process.Graphics.Descriptors.Queue.IsEmpty)
        {
            return;
        }
        NativeBattleModelLifecycleServices services = CaptureHostedModelLifecycleServices(battle, process.HostedPlannedModelRoster, HostedModelRegistry(process));
        HostedFrameServices(process) = services;
        try
        {
            if (advanceModelCallbacks)
            {
                PumpNativeFileIo482590(process);
            }
            NativeBattleGraphicsState advanced = AdvanceNativeDescriptors(process, process.Graphics);
            if (advanceModelCallbacks)
            {
                advanced = AdvanceFixtureModelCallbacks(advanced, services);
                if (process.NativeEffectMemory is { Textures: { } textures } memory)
                {
                    NativeBattleHostedTestFixture.SetProperty(process, nameof(BattlePresentationProcess.NativeEffectMemory), BattlePresentationProcess.DrainNativeTextureUploads(memory, textures, process.NativeFileStaging));
                }
            }
            SetNativeGraphics(process, advanced);
        }
        finally
        {
            HostedFrameServices(process) = null;
        }
        ApplyExpandedHostedFrameReceipts(battle, services, token);
    }

    private static NativeBattleGraphicsState AdvanceFixtureModelCallbacks(NativeBattleGraphicsState graphics, NativeBattleModelLifecycleServices services)
    {
        BattleActorModels models = graphics.ActorModels;
        foreach (BattleModelOwner owner in models.Owners)
        {
            NativeBattleGraphicsModel model = models.Get(owner);
            if (model.EffectCounter97 == 2 && model.OriginalResourceRow104 is not null && model.ResourceFlags44 is ushort flags)
            {
                // This headless fixture supplies the idle standing pose after the real model-load completion.
                model = model with { Flags0 = (ushort)(model.Flags0 & ~1), ResourceFlags44 = (ushort)(flags | 0x40) };
            }
            NativeBattleGraphicsRemoval removal = NativeBattleGraphicsModels.AdvanceRemoval(model, graphicsFrozen: false, soundBusy: false, cameraTaskMask: 0, new(0, 0, 1, 0));
            models = models.Set(owner, removal.Model);
            if (removal.ReleaseParticipant)
            {
                services.Emit(new NativeBattleModelParticipantReleased(owner, services.Facts[owner].ActorId));
            }
        }
        return graphics with { ActorModels = models, Effects = graphics.Effects.Advance(models, _ => new(0, 0)).State };
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void DispatchTurnBasedFrameCore(BattleSession battle);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern NativeBattleModelLifecycleServices CaptureHostedModelLifecycleServices(BattleSession battle, BattleModelRoster roster, BattlePresentationProcess.HostedModelRegistry? registry);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern NativeBattleGraphicsState BeginNativeActionGraphics(BattlePresentationProcess process, NativeBattleGraphicsState graphics, BattleActionHeaderReference reference);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern NativeBattleGraphicsState AdvanceNativeDescriptors(BattlePresentationProcess process, NativeBattleGraphicsState graphics);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void PumpNativeFileIo482590(BattlePresentationProcess process);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void ApplyExpandedHostedFrameReceipts(BattleSession battle, NativeBattleModelLifecycleServices services, long? actionToken);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_NativeGraphics")]
    private static extern void SetNativeGraphics(BattlePresentationProcess process, NativeBattleGraphicsState graphics);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "hostedPresentationInvocation")]
    private static extern ref BattlePresentationProcess.HostedPresentationInvocation? ReadInvocation(BattlePresentationProcess process);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "hostedFrameServices")]
    private static extern ref NativeBattleModelLifecycleServices? HostedFrameServices(BattlePresentationProcess process);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "hostedModelRegistry")]
    private static extern ref BattlePresentationProcess.HostedModelRegistry? HostedModelRegistry(BattlePresentationProcess process);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "hostedEntryDescriptors")]
    private static extern ref Queue<BattlePresentationProcess.HostedEntryDescriptor>? EntryDescriptors(BattlePresentationProcess process);
}
