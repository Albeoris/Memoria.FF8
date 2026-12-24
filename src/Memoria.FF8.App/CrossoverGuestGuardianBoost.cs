using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverGuestGuardianBoost(byte InitialWindow, byte Duration, bool Learned, NativeBattleUiRandomState Random, NativeBattleUiServices Ui)
{
    public NativeGuardianBoostProfile? Profile { get; init; }
    public NativeBattleGuardianBoost? Widget { get; init; }
    public byte? CommittedPercent { get; init; }
    public ushort HeldButtons { get; init; }

    public CrossoverGuestGuardianBoost Register(ushort action)
    {
        return this with { Widget = NativeBattleGuardianBoost.Register(InitialWindow, Duration, Learned, Profile) with { ActionId = action } };
    }

    public CrossoverGuestGuardianBoost Advance(uint? publicationDuration = null)
    {
        if (Widget is not { } widget)
        {
            return this;
        }
        NativeBattleUiServices ui = publicationDuration is uint duration ? Ui.QueuePublication(duration) : Ui;
        ui = ui.AdvancePublication().ApplySelect4A8C50();
        NativeBattleGuardianBoostStep step = NativeBattleGuardianBoostRules.Advance(widget, NativeBattleGuardianBoostRules.IsTimerStep(ui, Profile), (ui.Flags942 & 1) != 0, widget.PendingPress, Random, Profile);
        return this with
        {
            Ui = ui with { HeldButtons16 = HeldButtons },
            Widget = step.Unregister ? null : step.Widget with { PendingPress = false },
            Random = step.Random!,
            CommittedPercent = step.RecomputePercent ?? CommittedPercent
        };
    }
}
