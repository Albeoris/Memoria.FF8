namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private NativeBattleGuardianBoost? nativeGuardianBoost;

    private bool PressGuardianBoostWidget()
    {
        if (nativeGuardianBoost is not { Enabled: true, Phase: 4, PendingPress: false } boost)
        {
            return false;
        }
        nativeGuardianBoost = boost with { PendingPress = true };
        return boost.Window != 0;
    }

    private NativeBattleGraphicsState RegisterNativeGuardianBoost(NativeBattleGraphicsState graphics, NativeBattleActionHeaderSlot header)
    {
        NativeBattleGuardianBoost widget = CreateNativeGuardianBoost(header);
        if (HasBattleEntry)
        {
            BindHostedGuardianBoostWidget(header.Action);
        }
        nativeGuardianBoost = widget;
        //4B9AD0 overwrites the single callback6 registration, including an earlier trigger callback.
        return graphics with { TriggerWidget = null };
    }

    private NativeBattleGuardianBoost CreateNativeGuardianBoost(NativeBattleActionHeaderSlot header)
    {
        ushort actionId = header.Action;
        if (actionId is < 64 or >= 64 + NativeCharacterVitals.MaximumGuardianForceCount)
        {
            throw new InvalidDataException("Boost requires a valid GF action.");
        }
        if (!resources.GuardianBoost.TryGetValue(actionId, out var profile))
        {
            throw new NotSupportedException("Native56DCE0 requires its authenticated GF kernel and learned Boost state.");
        }
        if (nativeBattleUiRandom is null)
        {
            throw new NotSupportedException("Native GF Boost requires its actual4A7080 battle UI random owner.");
        }
        BattleNativeAction attack = header.PresentationData?.SummonEffect is { } effect && profile.GuardianSummon is { } summon
            ? summon.Attacks.First(candidate => candidate.SummonEffect == effect)
            : profile.NativeAction!;
        (byte delay, byte duration) = GuardianEffectRules.BoostTiming(attack);
        NativeBattleGuardianBoost widget = NativeBattleGuardianBoost.Register(delay, duration, profile.NativeGuardianBoostAvailable!.Value, resources.GuardianBoostProfile) with { ActionId = actionId };
        if (attack.SummonEffect is { Kind: not GuardianEffectKind.Native } && Cadence == NativeBattleFrameCadence.Data30)
        {
            // The independent animation advances twice per logic step. Keep the same closing frame.
            widget = widget with { Remaining = (short)(widget.Remaining / 2) };
        }
        return widget;
    }

    private void AdvanceNativeGuardianBoost()
    {
        NativeBattleGuardianBoost? widget = HasBattleEntry ? HostedGuardianBoost : nativeGuardianBoost;
        if (widget is null || NativeGraphics?.UiServices is not { } ui)
        {
            return;
        }
        bool step = NativeBattleGuardianBoostRules.IsTimerStep(ui, Cadence, resources.GuardianBoostProfile);
        AdvanceNativeGuardianBoostWidget(step, (ui.Flags942 & 1) != 0);
    }

    private void AdvanceNativeGuardianBoostWidget(bool frame, bool inputEnabled)
    {
        NativeBattleGuardianBoost widget = nativeGuardianBoost ?? throw new InvalidOperationException("Native Boost callback has no registered widget owner.");
        NativeBattleGuardianBoostStep step = NativeBattleGuardianBoostRules.Advance(widget, frame, inputEnabled, widget.PendingPress, nativeBattleUiRandom, resources.GuardianBoostProfile);
        if (HasBattleEntry && step.RecomputePercent is byte hostedPercent)
        {
            PublishHostedGuardianBoostRequest(hostedPercent);
        }
        nativeBattleUiRandom = step.Random;
        nativeGuardianBoost = step.Unregister ? null : step.Widget with { PendingPress = false };
    }
}
