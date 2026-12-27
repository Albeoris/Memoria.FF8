using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>4BA560's single registered widget6; contact timing and post-contact close states remain distinct.</summary>
public sealed record NativeBattleTriggerWidget([property: JsonConverter(typeof(BattleModelOwnerConverter))] BattleModelOwner Actor, [property: JsonRequired] BattleNativeRenzokukenBlock Block, [property: JsonRequired] BattleNativeRenzokukenInputState Input, [property: JsonRequired] bool Visible, [property: JsonRequired] bool PendingTrigger, [property: JsonRequired] byte ClosingPhase, [property: JsonRequired] short ClosingRemaining, [property: JsonRequired] sbyte PreviousMenu957, [property: JsonRequired] sbyte? PreviousMenu955)
{
    public byte? SourceSequence { get; init; }
    public int? SourceAbOffset { get; init; }
    public ushort? SourceMagicId { get; init; }
    public byte TriggerFlashRemaining { get; init; }
    public ushort TriggeredContacts { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeGunbladeTriggerPlan? TriggerPlan { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LastGaugeOffset { get; init; }

    public void Validate(BattleModelRoster roster)
    {
        ArgumentNullException.ThrowIfNull(roster);
        if (Actor is null || !roster.Contains(Actor) || Block is null || Block.Timeline is null || Block.Segments.IsDefaultOrEmpty || Input is null || Block.Timeline.InputThresholds.IsDefaultOrEmpty || Input.ContactIndex > Block.Timeline.InputThresholds.Length || Input.SubframeClock is < 0 or > 3 || Input.PoseClock < 0 || Input.PoseClock % 4 != 0 || Input.Phase is not (0 or 1 or 2 or 3 or 4 or 6 or 8) || ClosingPhase is not (0 or 8 or 10 or 12 or 13) || ClosingRemaining is < 0 or > 23 || TriggerFlashRemaining > 31 || (ClosingPhase == 0) == (Input.Phase == 8) || (SourceSequence is null) != (SourceAbOffset is null) || SourceAbOffset < 0)
        {
            throw new InvalidDataException("Native trigger widget lacks its parsed AB timeline or retained callback state.");
        }
        BattleNativeRenzokukenTimeline timeline = NativeBattleRenzokukenRules.Timeline(Block.Segments);
        TriggerPlan?.Validate(timeline.InputThresholds.Length);
        if (timeline.TotalPoseFrames != Block.Timeline.TotalPoseFrames || !timeline.InputThresholds.SequenceEqual(Block.Timeline.InputThresholds))
        {
            throw new InvalidDataException("Native trigger timeline differs from its original AB segment bytes.");
        }
    }

    public static NativeBattleTriggerWidget Register(BattleModelOwner actor, BattleNativeRenzokukenBlock block, ushort options, NativeBattleUiServices ui, BattleModelRoster roster)
    {
        ArgumentNullException.ThrowIfNull(roster);
        if (actor is null || !roster.Contains(actor))
        {
            throw new InvalidDataException("Trigger registration requires a bound model owner.");
        }
        bool visible = block.ShowBar != 0 && (options & 0x8001) == 0;
        //4BA6C0 case0 only registers phase1; it does not read the retained widgetBYTE33.
        BattleNativeRenzokukenInputStep initial = NativeBattleRenzokukenRules.AdvanceInput(block.Timeline, new(), false, false, (options & 1) != 0, null);
        return new(actor, block, initial.State, visible, false, 0, 0, ui.Menu957, ui.Menu955);
    }
}

public sealed record NativeBattleTriggerWidgetStep(NativeBattleTriggerWidget Widget, BattleNativeRenzokukenContact? Contact, NativeBattleUiRandomState? Random, bool BeginClose, bool Unregistered)
{
    public bool PlayTriggerSound { get; init; }
    public byte? VibrationPattern { get; init; }
    public byte? AdditionalVibrationPattern { get; init; }
}
public sealed record NativeBattleTriggerReceipt([property: JsonConverter(typeof(BattleModelOwnerConverter))] BattleModelOwner Actor, [property: JsonRequired] short ContactIndex, [property: JsonRequired] short TotalContacts, [property: JsonRequired] short Timing, [property: JsonRequired] short WordD96)
{
    public void Validate(BattleModelRoster roster)
    {
        ArgumentNullException.ThrowIfNull(roster);
        if (Actor is null || !roster.Contains(Actor) || ContactIndex < 1 || ContactIndex > TotalContacts || TotalContacts > 16 || Timing != 0 && Timing != 1 && Timing < 20 || WordD96 != 32)
        {
            throw new InvalidDataException("Saved485130 receipt differs from4BA6C0's signed WORD inputs and separate argument32.");
        }
    }
}

public readonly record struct BattleNativeRenzokukenGaugeBar(int X, bool NearTriggerZone);

public sealed record BattleNativeRenzokukenGauge(int ContactIndex, int TotalContacts, bool TriggerWindowOpen, byte TriggerFlashRemaining, ImmutableArray<BattleNativeRenzokukenGaugeBar> Bars)
{
    public bool ShowTriggerPrompt { get; init; } = TriggerWindowOpen;
}

public static class NativeBattleTriggerWidgetRules
{
    public static bool IsTriggerWindowOpen(NativeBattleTriggerWidget widget)
    {
        BattleNativeRenzokukenInputState input = widget.Input;
        return widget.ClosingPhase == 0 && !widget.PendingTrigger && input.TriggerTiming == 0 && input.Phase is 3 or 4 or 6 &&
            NativeGunbladeAttack.TriggerSucceeded(NativeBattleRenzokukenRules.ManualTriggerTiming(TriggerOffset(widget), widget.TriggerPlan?.Windows[input.ContactIndex]));
    }

    public static BattleNativeRenzokukenGauge? ReadGauge(NativeBattleTriggerWidget? widget, bool canPress)
    {
        if (widget is not { Visible: true, Input.Phase: >= 2 })
        {
            return null;
        }

        BattleNativeRenzokukenInputState input = widget.Input;
        ImmutableArray<short> thresholds = widget.Block.Timeline.InputThresholds;
        var bars = ImmutableArray.CreateBuilder<BattleNativeRenzokukenGaugeBar>();
        for (int index = 0; index < thresholds.Length; index++)
        {
            if ((widget.TriggeredContacts & (1 << index)) != 0 || index == input.ContactIndex && NativeGunbladeAttack.TriggerSucceeded(input.TriggerTiming))
            {
                continue;
            }
            int distance = input.PoseClock + input.SubframeClock - thresholds[index];
            int step = widget.TriggerPlan is { } plan ? plan.Windows[index].GaugeStep(distance + plan.BarLead) : 16 - distance;
            int x = 88 + 4 * step;
            if (x + 64 > 15 && x < 305)
            {
                bars.Add(new(x, step < 8));
            }
        }
        bool triggerOpen = canPress && IsTriggerWindowOpen(widget);
        bool showPrompt = triggerOpen;
        if (widget.TriggerPlan is { } timing)
        {
            // The prompt uses the elapsed counter sampled before the last UI clock increment.
            showPrompt = false;
            if (canPress && input.Phase == 6 && widget.LastGaugeOffset is int previous)
            {
                NativeGunbladeWindow window = timing.Windows[input.ContactIndex];
                int displayed = previous + timing.BarLead;
                showPrompt = displayed + timing.PromptLead >= window.Start && displayed <= window.End;
            }
        }
        return new(Math.Min(input.ContactIndex + 1, thresholds.Length), thresholds.Length, triggerOpen, widget.TriggerFlashRemaining, bars.ToImmutable()) { ShowTriggerPrompt = showPrompt };
    }

    public static bool ShouldAssist(NativeBattleTriggerWidget widget, ushort options, BattleGunbladeMode mode)
    {
        if (mode != BattleGunbladeMode.Automatic || (options & 1) != 0 || widget is not { ClosingPhase: 0, Input: { TriggerTiming: 0, Phase: 4 or 6 } })
        {
            return false;
        }
        NativeGunbladeWindow? window = widget.TriggerPlan?.Windows[widget.Input.ContactIndex];
        int assistedOffset = window is null ? 20 : Math.Max(window.Start, window.Shift + 20);
        return TriggerOffset(widget) == assistedOffset;
    }

    private static int TriggerOffset(NativeBattleTriggerWidget widget)
    {
        return widget.Input.PoseClock + widget.Input.SubframeClock - widget.Block.Timeline.InputThresholds[widget.Input.ContactIndex];
    }

    /// <summary>One actual4B9C80 service invocation, with BYTE33 supplied by4A8E30 rather than an elapsed-time adapter.</summary>
    public static NativeBattleTriggerWidgetStep Advance(NativeBattleTriggerWidget widget, bool frame33, bool automatic, NativeBattleUiRandomState? random, BattleModelRoster roster, bool assistedPress = false)
    {
        widget.Validate(roster);
        byte previousFlash = widget.TriggerFlashRemaining;
        if (widget.TriggerFlashRemaining > 0)
        {
            widget = widget with { TriggerFlashRemaining = (byte)(widget.TriggerFlashRemaining - 1) };
        }
        BattleNativeRenzokukenContact? contact = null;
        bool beginClose = false;
        bool unregistered = false;
        bool playTriggerSound = false;
        byte? vibrationPattern = null;
        byte? additionalVibrationPattern = null;
        if (widget.ClosingPhase == 0)
        {
            NativeGunbladeWindow? window = widget.TriggerPlan?.Windows[widget.Input.ContactIndex];
            int offset = TriggerOffset(widget);
            BattleNativeRenzokukenInputStep input = NativeBattleRenzokukenRules.AdvanceInput(widget.Block.Timeline, widget.Input, frame33, widget.PendingTrigger || assistedPress, automatic, random, window);
            random = input.Random;
            contact = input.Contact;
            playTriggerSound = input.PlayTriggerSound;
            vibrationPattern = input.VibrationPattern;
            if (window is not null && widget.Input.TriggerTiming == 0)
            {
                // A rejected native success restores the pre-callback flash. An upgraded Auto miss keeps its first vibration.
                if (automatic && widget.Block.ShowBar != 0 && vibrationPattern == 2 && window.Contains(offset))
                {
                    input = input with { State = input.State with { TriggerTiming = NativeBattleRenzokukenRules.ManualTriggerTiming(offset, window) } };
                    additionalVibrationPattern = 3;
                    widget = widget with { TriggerFlashRemaining = 31 };
                }
                else if (automatic && widget.Block.ShowBar != 0 && vibrationPattern == 3 && !window.Contains(offset))
                {
                    input = input with { State = input.State with { TriggerTiming = 1 } };
                    vibrationPattern = null;
                    playTriggerSound = false;
                    widget = widget with { TriggerFlashRemaining = previousFlash };
                }
                else if (!automatic && input.State.TriggerTiming == 1 && offset - window.Shift >= 15)
                {
                    widget = widget with { TriggerFlashRemaining = previousFlash };
                }
            }
            ushort triggeredContacts = widget.TriggeredContacts;
            if (NativeGunbladeAttack.TriggerSucceeded(contact?.TriggerTiming ?? input.State.TriggerTiming))
            {
                triggeredContacts = (ushort)(triggeredContacts | (1 << widget.Input.ContactIndex));
            }
            widget = widget with { Input = input.State, PendingTrigger = false, ClosingPhase = input.State.Phase == 8 ? (byte)8 : (byte)0, TriggeredContacts = triggeredContacts, LastGaugeOffset = window is not null && input.State.Phase == 6 ? offset : null };
            if (!automatic && input.PlayTriggerSound)
            {
                widget = widget with { TriggerFlashRemaining = 31 };
            }
        }
        else if (widget.ClosingPhase == 8)
        {
            BattleNativeRenzokukenInputState input = widget.Input;
            input = frame33 ? input with { PoseClock = unchecked((short)(input.PoseClock + 4)), SubframeClock = 0 } : input with { SubframeClock = (short)Math.Min(3, input.SubframeClock + 1) };
            widget = widget with { Input = input };
        }
        if (widget.ClosingPhase == 8 && widget.Input.PoseClock >= 4 * widget.Block.Timeline.TotalPoseFrames)
        {
            //4BA6C0 case9 enters case10's first decrement in the same callback.
            widget = widget with { ClosingPhase = 10, ClosingRemaining = 23 };
        }
        else if (widget.ClosingPhase == 10)
        {
            short remaining = (short)(widget.ClosingRemaining - 1);
            if (remaining <= 0)
            {
                widget = widget with { ClosingPhase = 12, ClosingRemaining = 0 };
                beginClose = true;
            }
            else
            {
                widget = widget with { ClosingRemaining = remaining };
            }
        }
        else if (widget.ClosingPhase == 12 && frame33)
        {
            widget = widget with { ClosingPhase = 13 };
            unregistered = true;
        }
        return new(widget, contact, random, beginClose, unregistered) { PlayTriggerSound = playTriggerSound, VibrationPattern = vibrationPattern, AdditionalVibrationPattern = additionalVibrationPattern };
    }
}
