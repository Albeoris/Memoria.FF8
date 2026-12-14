using System.Runtime.CompilerServices;
using static Memoria.FF8.Runtime.BattlePresentationProcess;
using static Memoria.FF8.Runtime.BattleSession;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeLimitGraphicsCallbackTests
{
    private static readonly BattleTargetRequest Target = new(new BattleTargetSelection.Explicit([new BattleEnemyActorReference("enemy")]), BattleTargetEligibility.SavedStatus, false, BattleTargetReplacement.None);

    [Theory]
    [InlineData("Shot")]
    [InlineData("Duel")]
    [InlineData("Renzokuken")]
    public void Timed_input_between_effects_prevents_automatic_combat_time_fast_forward(string limit)
    {
        BattleSession session = Fixture();
        Assert.True(CanAutomaticallyAdvanceTurn(session));

        switch (limit)
        {
            case "Shot":
                Shots(session).Add("party", new(0, Target, 800, 800, 2, BattleNativeShotPhase.Ready));
                break;
            case "Duel":
                Duels(session).Add("party", new(0, Target, 800, 800, BattleNativeDuelPhase.Ready));
                break;
            case "Renzokuken":
                Renzokuken(session).Add("party", new(160, Target, null, new()));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(limit));
        }

        Assert.Null(session.ActiveAction);
        Assert.Empty(session.QueuedActions);
        Assert.False(CanAutomaticallyAdvanceTurn(session));
        Assert.Equal(0, session.Frame);
    }

    [Theory]
    [InlineData(0x48D1A0u, BattleNativeShotPhase.Opening)]
    [InlineData(0x4AD7C0u, BattleNativeShotPhase.AwaitingEffect)]
    public void Shot_descriptor_readiness_preserves_its_running_timer_and_ammunition(uint callback, BattleNativeShotPhase phase)
    {
        BattleSession session = Fixture();
        bool opening = phase == BattleNativeShotPhase.Opening;
        short timer = opening ? (short)160 : (short)139;
        BattleNativeShotState before = new(0, Target, 160, timer, 9, phase)
        {
            Widget = opening ? null : new(timer, 7, 0, 0, false)
        };

        PublishShotReadiness(session, callback, before);

        BattleNativeShotState armed = Shots(session)["party"];
        Assert.Equal(phase, armed.Phase);
        Assert.Equal((short)(opening ? timer - 1 : timer), armed.RemainingTimer);
        Assert.Equal(before.RemainingAmmo, armed.RemainingAmmo);
        Assert.Equal(!opening, armed.Widget!.Rearmed);
        PollShotUntilReady(session);

        BattleNativeShotState ready = Shots(session)["party"];
        Assert.Equal(BattleNativeShotPhase.Ready, ready.Phase);
        Assert.InRange(ready.RemainingTimer, (short)(timer - 8), timer);
        Assert.Equal(before.RemainingAmmo, ready.RemainingAmmo);
        Assert.Equal(0, session.Frame);
        Assert.Empty(session.Events);
    }

    [Fact]
    public void A_late_Shot_readiness_callback_cannot_reopen_its_ending_widget()
    {
        BattleSession session = Fixture();
        BattleNativeShotState ending = new(0, Target, 160, -1, 0, BattleNativeShotPhase.Ending)
        {
            Widget = new(-1, 9, 0, 0, false),
            Ui = new(BattleTimedInputUiPhase.Closing)
        };

        PublishShotReadiness(session, 0x4AD7C0, ending);

        BattleNativeShotState after = Shots(session)["party"];
        Assert.Equal(ending with { Widget = ending.Widget!.Rearm() }, after);
        Assert.True(after.Widget!.Closing);
        Assert.Empty(session.QueuedActions);
    }

    [Theory]
    [InlineData(0x48E5A0u, BattleNativeDuelPhase.Opening)]
    [InlineData(0x48E5E0u, BattleNativeDuelPhase.AwaitingEffect)]
    public void Duel_descriptor_refresh_clears_the_input_ring_without_restarting_its_timer(uint callback, BattleNativeDuelPhase phase)
    {
        BattleSession session = Fixture();
        BattleModelOwner owner = session.ReadPresentationModelOwner("party");
        HostedDuelPoll poll = new(owner, "party", callback);
        BattleNativeDuelState before = new(2, Target, 400, 279, phase)
        {
            Selection1D28DEF = 254,
            InputRing = [1, 2, 3, 4, 5, 6, 7, 8],
            InputCursor = 5,
            AutomaticCountdown = 30,
            PreviousButtons = 8,
            PendingPulse = 4
        };
        Duels(session).Add("party", before);
        BattleActionPresentation action = new("party", "enemy", BattleActionPhase.Recovery, Target, BattleAbility.LimitBreak, 0);
        SetActiveAction(session, action);
        Event(session) = new(action, action, 0x47DE70, null, CompletionOwner: owner) { DuelPoll = poll };

        NativeBattleModelLifecycleServices frame = PumpReadiness(session, new HostedDispatchControl.DuelReadiness(poll));
        var receipt = Assert.IsType<NativeBattleDuelReadinessReached>(Assert.Single(frame.ReadOrderedReceipts()));
        Assert.Same(poll, receipt.Frame.Poll);
        Assert.Same(before, receipt.Frame.Widget);
        ApplyExpandedHostedDuelReadiness(session, frame, receipt);

        BattleNativeDuelState after = Duels(session)["party"];
        Assert.Equal(BattleNativeDuelPhase.Ready, after.Phase);
        Assert.All(after.InputRing, value => Assert.Equal((ushort)0, value));
        Assert.Equal(0, after.InputCursor);
        Assert.Equal((ushort)0, after.PendingPulse);
        Assert.Equal(before with { Phase = after.Phase, InputRing = after.InputRing, InputCursor = after.InputCursor, PendingPulse = after.PendingPulse, Ui = after.Ui }, after);
    }

    [Fact]
    public void Raw_action_acknowledgment_cannot_substitute_for_the_Shot_or_Duel_readiness_descriptor()
    {
        BattleSession session = Fixture();
        BattleNativeShotState shot = new(0, Target, 160, 139, 9, BattleNativeShotPhase.AwaitingEffect);
        BattleNativeDuelState duel = new(2, Target, 400, 279, BattleNativeDuelPhase.AwaitingEffect) { InputRing = [1, 2, 3, 4, 5, 6, 7, 8] };
        Shots(session).Add("party", shot);
        Duels(session).Add("party", duel);
        BattleActionPresentation presentation = new("party", "enemy", BattleActionPhase.Recovery, Target, BattleAbility.LimitBreak, 0);

        Assert.True(CompleteNativeShotAction(session, presentation with { NativeLimitCallback = NativeLimitCallback.ShotEffect }));
        Assert.True(CompleteNativeDuelAction(session, presentation with { NativeLimitCallback = NativeLimitCallback.DuelEffect }));

        Assert.Equal(shot, Shots(session)["party"]);
        Assert.Equal(duel, Duels(session)["party"]);
    }

    private static BattleSession Fixture()
    {
        return CreateHosted(new() { Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true }, new() { Id = "enemy", Name = "Enemy" }] });
    }

    private static void PublishShotReadiness(BattleSession session, uint callback, BattleNativeShotState state)
    {
        const long token = 1;
        byte command = callback == 0x48D1A0 ? (byte)14 : (byte)237;
        NativeLimitCallback limit = command == 14 ? NativeLimitCallback.ShotOpening : NativeLimitCallback.ShotEffect;
        BattleNativeAction native = new(command, 0, -1, -1) { MagicId = 0, AttackType = 0, Power = 0, HitCount = 1, TargetFlags = null, AttackFlags = 3, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = [] };
        BattleModelOwner owner = session.ReadPresentationModelOwner("party");
        BattleActionPresentation action = new("party", "enemy", BattleActionPhase.Recovery, Target, BattleAbility.LimitBreak, 0) { NativeQueuedCommand = command, NativeAction = native, NativeLimitCallback = limit };
        Shots(session).Add("party", state);
        SetActiveAction(session, action);
        Event(session) = new(action, action, callback, null, CompletionOwner: owner);
        Operations(session) = new([new ExpandedHostedInvocation(action, new(owner, command, 0, -1, 0, 0, null), [], null, ExpandedHostedContactDisposition.ContextOnly)], Next: 1, Current: 0);
        ActionToken(session) = token;
        if (command == 237)
        {
            BattlePresentationProcess process = session.Presentation!;
            SetNativeGraphics(process, SetNativeShotWindow(process, process.Graphics, true));
        }

        NativeBattleModelLifecycleServices frame = PumpReadiness(session, new HostedDispatchControl.ShotReadiness(callback));
        var receipts = frame.ReadOrderedReceipts();
        Assert.Equal(2, receipts.Length);
        var readiness = Assert.IsType<NativeBattleShotReadinessReached>(receipts[0]);
        Assert.Equal(callback, readiness.Shot.Callback);
        Assert.Same(state, readiness.Shot.State);
        ApplyExpandedHostedShotReadiness(session, frame, readiness, token);
        Assert.True(Event(session)!.LogicallyComplete);
        Assert.Null(Event(session)!.CompletionToken);
        Assert.Throws<InvalidDataException>(() => ApplyExpandedHostedShotReadiness(session, frame, readiness, token));
        Assert.Same(state, Shots(session)["party"]);
        ApplyNativeShotWidgetUpdate(session, Assert.IsType<NativeBattleShotWidgetUpdated>(receipts[1]));
    }

    private static void PollShotUntilReady(BattleSession session)
    {
        BattlePresentationProcess process = session.Presentation!;
        for (int poll = 0; poll < 8 && Shots(session)["party"].Phase != BattleNativeShotPhase.Ready; poll++)
        {
            NativeBattleGraphicsState graphics = process.Graphics;
            SetNativeGraphics(process, graphics with { UiServices = graphics.UiServices! with { Frame33 = true } });
            AdvanceNativeShotWindow(process, update => ApplyNativeShotWidgetUpdate(session, update));
        }
    }

    private static NativeBattleModelLifecycleServices PumpReadiness(BattleSession session, HostedDispatchControl control)
    {
        BattlePresentationProcess process = session.Presentation!;
        PreparedHostedDispatch prepared = process.PrepareHostedDispatch([], controls: new([control], []));
        process.ValidatePreparedHostedDispatch(prepared);
        process.CommitHostedDispatch(prepared);
        NativeBattleModelLifecycleServices frame = EncounterModelLoadOwnershipTests.CaptureAllocationFrame(session);
        HostedFrameServices(process) = frame;
        try
        {
            SetNativeGraphics(process, AdvanceNativeDescriptors(process, process.Graphics));
        }
        finally
        {
            HostedFrameServices(process) = null;
        }
        Assert.True(process.IsControlPrefixRetired);
        Assert.Empty(process.Graphics.Descriptors.Queue);
        return frame;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_CanAutomaticallyAdvanceTurn")]
    private static extern bool CanAutomaticallyAdvanceTurn(BattleSession session);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_ActiveAction")]
    private static extern void SetActiveAction(BattleSession session, BattleActionPresentation action);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_NativeGraphics")]
    private static extern void SetNativeGraphics(BattlePresentationProcess process, NativeBattleGraphicsState graphics);

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod)]
    private static extern NativeBattleGraphicsState SetNativeShotWindow(BattlePresentationProcess process, NativeBattleGraphicsState graphics, bool registered);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern NativeBattleGraphicsState AdvanceNativeDescriptors(BattlePresentationProcess process, NativeBattleGraphicsState graphics);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void AdvanceNativeShotWindow(BattlePresentationProcess process, Action<NativeBattleShotWidgetUpdated> publish);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void ApplyExpandedHostedShotReadiness(BattleSession session, NativeBattleModelLifecycleServices frame, NativeBattleShotReadinessReached readiness, long? actionToken);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void ApplyNativeShotWidgetUpdate(BattleSession session, NativeBattleShotWidgetUpdated update);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void ApplyExpandedHostedDuelReadiness(BattleSession session, NativeBattleModelLifecycleServices frame, NativeBattleDuelReadinessReached readiness);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern bool CompleteNativeShotAction(BattleSession session, BattleActionPresentation action);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern bool CompleteNativeDuelAction(BattleSession session, BattleActionPresentation action);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "nativeShotProcesses")]
    private static extern ref Dictionary<string, BattleNativeShotState> Shots(BattleSession session);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "nativeDuelProcesses")]
    private static extern ref Dictionary<string, BattleNativeDuelState> Duels(BattleSession session);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "nativeRenzokukenProcesses")]
    private static extern ref Dictionary<string, BattleNativeRenzokukenState> Renzokuken(BattleSession session);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "expandedHostedEvent")]
    private static extern ref ExpandedHostedEvent? Event(BattleSession session);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "expandedOperationCursor")]
    private static extern ref ExpandedOperationCursor Operations(BattleSession session);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "expandedHostedActionToken")]
    private static extern ref long? ActionToken(BattleSession session);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "hostedFrameServices")]
    private static extern ref NativeBattleModelLifecycleServices? HostedFrameServices(BattlePresentationProcess process);
}
