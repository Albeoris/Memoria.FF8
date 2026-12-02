using System.Runtime.CompilerServices;

namespace Memoria.FF8.Runtime.Tests;

internal static class NativeBattleLogicalHostFixture
{
    internal static BattleSession CreateHosted(BattleDefinition definition, BattleAtbMode mode = BattleAtbMode.TurnBased, Func<BattleSession, BattleModelOwner, BattleRosterSlot, NativeBattleGraphicsBinding>? prepareModelBinding = null, byte atbSpeedMultiplier = 5, byte nativeBattleSpeed = 0)
    {
        int sceneSlot = 0;
        definition = definition with
        {
            Combatants = definition.Combatants.Select(actor => actor.IsPlayer ? actor : actor with { SceneSlot = sceneSlot++, Information246 = 0 }).ToArray(),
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
        NativeBattleGraphicsBinding[] bindings = definition.Combatants.Select(actor => new NativeBattleGraphicsBinding(actor.Id, checked((byte)(actor.IsPlayer ? actor.ModelId : actor.ModelId + 16)), model) { InitialPosition = new(0, 0, 0) }).ToArray();
        var graphics = NativeBattleHostedTestFixture.PrimitiveExecutionGraphics(NativeBattleHostedTestFixture.CreateGraphicsDefinition(bindings));
        BattleSession battle = new(definition, mode);
        battle.AttachPresentation(new(definition, graphics), prepareModelBinding);
        BattlePresentationProcess process = battle.Presentation!;
        var (roster, aliases) = battle.ReadBattlePresentationPacketBindings();
        NativeBattleGraphicsState bound = NativeBattleHostedTestFixture.Graphics(roster, aliases, _ => new(0));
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

    internal static BattleSession RestoreHosted(BattleSnapshot continuation)
    {
        BattleSession battle = BattleSession.Restore(continuation);
        battle.AttachRestoredPresentation(continuation.PresentationContinuation!.Resources, continuation);
        return battle;
    }

    internal static void StepDraw(BattleSession battle)
    {
        StepHosted(battle, prepareDraw: true);
    }

    internal static void StepHosted(BattleSession battle, bool prepareDraw = false)
    {
        BattlePresentationProcess process = battle.Presentation!;
        if (ReadInvocation(process) is { } invocation)
        {
            DeliverContacts(battle, process, invocation);
            return;
        }

        if (battle.Mode != BattleAtbMode.TurnBased)
        {
            battle.AdvanceExpandedUiAtbService(process.Graphics.UiServices!);
        }
        DispatchTurnBasedFrameCore(battle);
        if (ReadInvocation(process) is null)
        {
            PumpDescriptors(battle, process, null);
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

    private static void DeliverContacts(BattleSession battle, BattlePresentationProcess process, BattlePresentationProcess.HostedPresentationInvocation invocation)
    {
        // Supply the synthetic presentation callback from the invocation's published packet group.
        // The native descriptor pump still retires the exact invocation and issues its completion receipt.
        NativeBattleModelLifecycleServices services = battle.CaptureModelLifecycleServices(process.Graphics.ActorModels.Roster);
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
        PumpDescriptors(battle, process, invocation.Token);
    }

    private static void PumpDescriptors(BattleSession battle, BattlePresentationProcess process, long? token)
    {
        if (process.Graphics.Descriptors.Queue.IsEmpty)
        {
            return;
        }
        NativeBattleModelLifecycleServices services = battle.CaptureModelLifecycleServices(process.Graphics.ActorModels.Roster);
        HostedFrameServices(process) = services;
        try
        {
            SetNativeGraphics(process, AdvanceNativeDescriptors(process, process.Graphics));
        }
        finally
        {
            HostedFrameServices(process) = null;
        }
        ApplyExpandedHostedFrameReceipts(battle, services, token);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void DispatchTurnBasedFrameCore(BattleSession battle);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern NativeBattleGraphicsState BeginNativeActionGraphics(BattlePresentationProcess process, NativeBattleGraphicsState graphics, BattleActionHeaderReference reference);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern NativeBattleGraphicsState AdvanceNativeDescriptors(BattlePresentationProcess process, NativeBattleGraphicsState graphics);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void ApplyExpandedHostedFrameReceipts(BattleSession battle, NativeBattleModelLifecycleServices services, long? actionToken);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_NativeGraphics")]
    private static extern void SetNativeGraphics(BattlePresentationProcess process, NativeBattleGraphicsState graphics);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "hostedPresentationInvocation")]
    private static extern ref BattlePresentationProcess.HostedPresentationInvocation? ReadInvocation(BattlePresentationProcess process);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "hostedFrameServices")]
    private static extern ref NativeBattleModelLifecycleServices? HostedFrameServices(BattlePresentationProcess process);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "hostedEntryDescriptors")]
    private static extern ref Queue<BattlePresentationProcess.HostedEntryDescriptor>? EntryDescriptors(BattlePresentationProcess process);
}
