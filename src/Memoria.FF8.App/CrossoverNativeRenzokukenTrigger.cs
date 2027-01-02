using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverNativeRenzokukenTrigger(NativeBattleUiServices Ui, ushort Options, NativeBattleUiRandomState? Random)
{
    public NativeBattleTriggerWidget? Widget { get; init; }
    public NativeBattleTriggerReceipt? Pending { get; init; }
    public int Consumed { get; init; }
    public bool PendingSound { get; init; }
    public BattleGunbladeMode GunbladeMode { get; init; }
    public bool TriggerWindowOpen => AcceptsManualTrigger && Widget is { } widget && NativeBattleTriggerWidgetRules.IsTriggerWindowOpen(widget);
    public BattleNativeRenzokukenGauge? Gauge => NativeBattleTriggerWidgetRules.ReadGauge(Widget, AcceptsManualTrigger);
    private bool AcceptsManualTrigger => GunbladeMode == BattleGunbladeMode.Manual && (Options & 1) == 0;

    public CrossoverNativeRenzokukenTrigger Register(BattleModelOwner owner, BattleModelRoster roster, NativeBattleGraphicsModel source, NativeBattleSequenceCue cue)
    {
        if (cue is not { Kind: NativeBattleSequenceCueKind.TriggerWindow, TriggerWindow: { } block } || source.ResourceMagicId is not (141 or 160 or 259 or 332 or 333))
        {
            throw new InvalidDataException("Renzokuken requires one original replacement AB widget and its source options.");
        }
        CrossoverNativeRenzokukenTrigger active = Register(owner, roster, block);
        return active with { Widget = active.Widget! with { SourceSequence = checked((byte)cue.First), SourceAbOffset = cue.Second, SourceMagicId = source.ResourceMagicId } };
    }

    public CrossoverNativeRenzokukenTrigger Register(BattleModelOwner owner, BattleModelRoster roster, BattleNativeRenzokukenBlock block)
    {
        if (Widget is not null || Pending is not null || Consumed != 0 || (Options & 1) != 0 && Random is null)
        {
            throw new InvalidDataException("Renzokuken requires one original replacement AB widget and its source options.");
        }
        NativeBattleTriggerWidget registered = NativeBattleTriggerWidget.Register(owner, block, Options, Ui, roster);
        NativeBattleUiServices ui = registered.Visible ? Ui.SetFlags(0x1800) with { Menu957 = 6, Menu955 = -2 } : Ui.SetFlags(0, 0x1800);
        return this with { Widget = registered, Ui = ui };
    }

    public CrossoverNativeRenzokukenTrigger Press()
    {
        return AcceptsManualTrigger && Widget is { ClosingPhase: 0, Input.TriggerTiming: 0 } widget ? this with { Widget = widget with { PendingTrigger = true } } : this;
    }

    public (CrossoverNativeRenzokukenTrigger State, NativeBattleTriggerReceipt? Receipt) BeforeGraphics(BattleModelRoster roster, Action<byte>? requestVibration = null)
    {
        CrossoverNativeRenzokukenTrigger state = this;
        for (int service = 0; service < 3; service++)
        {
            state = state.AdvanceUi(roster, requestVibration);
        }
        if (state.Pending is not { } timing)
        {
            return (state, null);
        }
        timing.Validate(roster);
        if (timing.ContactIndex != state.Consumed + 1)
        {
            throw new InvalidDataException("Renzokuken received a duplicate or unordered original trigger receipt.");
        }
        return (state with { Pending = null, Consumed = state.Consumed + 1 }, timing);
    }

    public (CrossoverNativeRenzokukenTrigger State, bool Sound) AfterGraphics(BattleModelRoster roster, uint duration, Action<byte>? requestVibration = null)
    {
        return ((this with { Ui = Ui.QueuePublication(duration), PendingSound = false }).AdvanceUi(roster, requestVibration), PendingSound);
    }

    private CrossoverNativeRenzokukenTrigger AdvanceUi(BattleModelRoster roster, Action<byte>? requestVibration)
    {
        NativeBattleUiServices ui = Ui.AdvancePublication();
        if (Widget is not { } active)
        {
            return this with { Ui = ui };
        }
        NativeBattleTriggerWidgetStep step = NativeBattleTriggerWidgetRules.Advance(active, ui.Frame33 == true, (Options & 1) != 0, Random, roster, assistedPress: NativeBattleTriggerWidgetRules.ShouldAssist(active, Options, GunbladeMode));
        if (step.VibrationPattern is byte pattern)
        {
            requestVibration?.Invoke(pattern);
        }
        NativeBattleTriggerReceipt? pending = Pending;
        if (step.Contact is { } contact)
        {
            if (pending is not null)
            {
                throw new InvalidDataException("Renzokuken overwrote an unconsumed original trigger receipt.");
            }
            pending = new(active.Actor, contact.Index, contact.Total, contact.TriggerTiming, 32);
        }
        if (step.Unregistered && active.Visible)
        {
            ui = ui.SetFlags(0, 0x1800) with { Menu957 = active.PreviousMenu957, Menu955 = active.PreviousMenu955 };
        }
        return this with { Ui = ui, Widget = step.Unregistered ? null : step.Widget, Random = step.Random, Pending = pending, PendingSound = PendingSound || step.PlayTriggerSound };
    }
}
