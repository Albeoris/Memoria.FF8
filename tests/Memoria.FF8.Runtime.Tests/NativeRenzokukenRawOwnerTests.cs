using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using static Memoria.FF8.Runtime.BattlePresentationProcess;
using static Memoria.FF8.Runtime.BattleSession;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeRenzokukenRawOwnerTests
{
    private static readonly BattleTargetRequest Target = new(new BattleTargetSelection.Explicit([new BattleEnemyActorReference("enemy")]), BattleTargetEligibility.SavedStatus, false, BattleTargetReplacement.None);
    private static readonly BattleNativeRenzokukenBlock Block = new(1, [10, 10, 10], NativeBattleRenzokukenRules.Timeline([10, 10, 10]));

    [Fact]
    public void Raw_widget_publishes_input_from_native_pose_clock()
    {
        BattleNativeRenzokukenInputState input = new() { Phase = 4, PoseClock = 16, SubframeClock = 2 };
        BattleSession battle = Fixture(160, input);
        BattlePresentationProcess process = battle.Presentation!;
        var widget = new NativeBattleTriggerWidget(battle.ReadPresentationModelOwner("party"), Block, input, true, false, 0, 0, 4, -1) { SourceMagicId = 160 };
        SetNativeGraphics(process, process.Graphics with { TriggerWidget = widget, UiServices = process.Graphics.UiServices! with { Frame33 = true } });

        BeginHostedRenzokukenUi(process, EncounterModelLoadOwnershipTests.CaptureAllocationFrame(battle).Renzokuken);
        AdvanceNativeTriggerWidget(process);
        DrainHostedRenzokukenUi(process, battle.ApplyExpandedHostedRenzokukenWidgetSteps);

        BattleNativeRenzokukenState projected = battle.GetNativeRenzokuken("party")!;
        Assert.Equal(process.TriggerWidget!.Input, projected.Input);
        Assert.Equal(20, projected.Input.PoseClock);
        Assert.Equal(0, projected.Input.SubframeClock);
        Assert.Equal(5, projected.PoseFrames);
        Assert.Equal(0, battle.Frame);
        Assert.Empty(battle.Events);
    }

    [Fact]
    public void Closing_physical_widget_does_not_own_a_new_Renzokuken_process_or_its_input()
    {
        BattleSession battle = Fixture(159, new());
        BattlePresentationProcess process = battle.Presentation!;
        BattleNativeRenzokukenState before = battle.GetNativeRenzokuken("party")!;
        var widget = new NativeBattleTriggerWidget(battle.ReadPresentationModelOwner("party"), Block, new() { Phase = 8, ContactIndex = 3 }, true, false, 8, 0, 4, -1) { SourceMagicId = 160 };
        SetNativeGraphics(process, process.Graphics with { TriggerWidget = widget });
        HostedRenzokukenFrame frame = Assert.IsType<HostedRenzokukenFrame>(EncounterModelLoadOwnershipTests.CaptureAllocationFrame(battle).Renzokuken);

        Assert.Throws<InvalidDataException>(() => battle.ApplyExpandedHostedRenzokukenWidgetSteps([new(frame, widget, null, false, 1, 0)], 1));

        Assert.Same(before, battle.GetNativeRenzokuken("party"));
        Assert.False(battle.CanTriggerNativeRenzokuken);
        Assert.False(battle.NativeRenzokukenBarVisible);
        Assert.False(battle.NativeRenzokukenTriggerWindowOpen);
        Assert.False(battle.TriggerNativeRenzokuken());
        Assert.Same(widget, process.TriggerWidget);
    }

    [Fact]
    public void Raw_pending_contact_allows_exactly_one_input_ahead_of_committed_receipts()
    {
        BattleSession battle = Fixture(160, new() { ContactIndex = 1, Phase = 4 });
        BattlePresentationProcess process = battle.Presentation!;
        var receipt = new NativeBattleTriggerReceipt(battle.ReadPresentationModelOwner("party"), 1, 3, 25, 32);
        NativeBattleGraphicsState graphics = process.Graphics with { PendingTrigger = receipt };
        SetNativeGraphics(process, graphics);

        ValidateNativeRenzokukenOwners(battle, Event(battle), process.PendingTrigger);
        Assert.Throws<InvalidDataException>(() => ValidateNativeRenzokukenOwners(battle, Event(battle), receipt with { ContactIndex = 2 }));

        SetNativeGraphics(process, graphics with { PendingTrigger = null });
        Assert.Throws<InvalidDataException>(() => ValidateNativeRenzokukenOwners(battle, Event(battle), process.PendingTrigger));
    }

    private static BattleSession Fixture(ushort magic, BattleNativeRenzokukenInputState input)
    {
        BattleSession battle = CreateHosted(new()
        {
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true },
                new() { Id = "enemy", Name = "Enemy", NativeRenzokukenMagicIds = [159, 159, 160, 159, 159, 159, 159] }
            ],
            LimitProgress = new(new string('0', 64), 0, 0, 0, 0, [0, 0, 0, 0, 0, 0, 0, 0]) { Options978 = 0 }
        });
        BattlePresentationProcess process = battle.Presentation!;
        var owner = Assert.IsAssignableFrom<BattlePartyModelOwner>(battle.ReadPresentationModelOwner("party"));
        var header = new NativeBattleActionHeaderPreparation(owner, 5, 21, -1, 65533, magic, null);
        var contact = new NativeBattleContactPacket(new(battle.ReadPresentationModelOwner("enemy"), 0, 0, 0, 0, 0, 0), null);
        PreparedHostedDispatch prepared = process.PrepareHostedDispatch([new(header, [contact])], dispatchAppended: true);
        long token = process.PublishHostedAction(prepared);
        BattleActionPresentation action = new("party", "enemy", BattleActionPhase.Recovery, Target, BattleAbility.LimitBreak, 65533) { NativeQueuedCommand = 5, NativeRenzokuken = new(1) };
        SetActiveAction(battle, action);
        Event(battle) = new(action, action, 0x47DE70, null, CompletionOwner: owner) { Renzokuken = new(owner, "party", magic, null) };
        Operations(battle) = new([new ExpandedHostedInvocation(action, header, [new("enemy", contact)], null, ExpandedHostedContactDisposition.RequiredImpacts) { HeaderReference = Assert.Single(prepared.AppendedHeaders) }], Next: 1, Current: 0);
        ActionToken(battle) = token;
        TimedAction(battle) = new(action, 0);
        Processes(battle).Add("party", new(magic, Target, null, input));
        LimitLevels(battle).Add("party", 1);
        return battle;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_ActiveAction")]
    private static extern void SetActiveAction(BattleSession battle, BattleActionPresentation action);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_NativeGraphics")]
    private static extern void SetNativeGraphics(BattlePresentationProcess process, NativeBattleGraphicsState graphics);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void BeginHostedRenzokukenUi(BattlePresentationProcess process, HostedRenzokukenFrame? frame);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void AdvanceNativeTriggerWidget(BattlePresentationProcess process);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void DrainHostedRenzokukenUi(BattlePresentationProcess process, Action<ImmutableArray<NativeBattleRenzokukenWidgetStepped>, long> publish);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void ValidateNativeRenzokukenOwners(BattleSession battle, ExpandedHostedEvent? hostedEvent, NativeBattleTriggerReceipt? trigger);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "nativeRenzokukenProcesses")]
    private static extern ref Dictionary<string, BattleNativeRenzokukenState> Processes(BattleSession battle);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "nativeLimitLevels")]
    private static extern ref Dictionary<string, byte> LimitLevels(BattleSession battle);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "expandedHostedEvent")]
    private static extern ref ExpandedHostedEvent? Event(BattleSession battle);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "expandedOperationCursor")]
    private static extern ref ExpandedOperationCursor Operations(BattleSession battle);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "expandedHostedActionToken")]
    private static extern ref long? ActionToken(BattleSession battle);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "nativeTimedAction")]
    private static extern ref NativeBattleTimedAction? TimedAction(BattleSession battle);
}
