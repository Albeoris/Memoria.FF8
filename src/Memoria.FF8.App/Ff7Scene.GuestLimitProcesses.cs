using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private int mixedSlotsChoice;

    private CrossoverGuestHostActions? InputLimitProcess => mixedCombat?.Guests.FirstOrDefault(guest => guest.ProcessActive);

    private bool ReadGuestLimitProcess()
    {
        if (InputLimitProcess is not { } guest)
        {
            return false;
        }
        guest.SetProcessButtons(sharedInput.HeldFieldButtons);
        if (guest.ProcessFailure is { } failure)
        {
            unavailableBattleCommand = new(Ff7BattleCommand.Magic, 0, 0, true, false) { DisplayName = guest.SlotsChoosing ? guest.ProcessSlotsName : guest.DuelProcess is not null ? "Duel" : guest.ShotProcess is not null ? "Shot" : "Limit", UnsupportedReason = failure };
            guest.ClearProcessFailure();
            return true;
        }
        if (guest.SlotsChoosing && semanticInput.Cancel)
        {
            (mixedCombat?.Host ?? Session?.Battle)!.CancelGuestProcessSelection(guest.ActorSlot);
            return true;
        }
        if (guest.SlotsChoosing)
        {
            if (semanticInput.MenuVertical != 0)
            {
                mixedSlotsChoice = 1 - mixedSlotsChoice;
            }
            if (semanticInput.MenuPage != 0 || semanticInput.Confirm && mixedSlotsChoice == 0)
            {
                guest.RerollProcessSlots();
            }
            else if (semanticInput.Confirm)
            {
                guest.AcceptProcessSlots();
                mixedSlotsChoice = 0;
            }
        }
        if (guest.ShotProcess is not null)
        {
            if (semanticInput.Cancel)
            {
                guest.FinishProcessShot();
            }
            else if (sharedInput.GunbladeTriggerRequested)
            {
                guest.TriggerProcessShot();
            }
        }
        return true;
    }

    private bool DrawGuestLimitProcess(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale)
    {
        if (InputLimitProcess is not { } guest)
        {
            return false;
        }
        if (guest.SlotsChoosing && guest.SlotsProcess is { } roll)
        {
            string? reason = guest.SlotsCastUnsupportedReason;
            string? status = guest.ProcessCapabilityStatus(reason);
            DrawBattleChoices(canvas, theme, layout, textScale, "SLOTS", [new($"{guest.ProcessSlotsName} ×{roll.Repetitions}"), new("Do over"), new("Cast", status ?? "", Unsupported: status is null && reason is not null)], mixedSlotsChoice + 1);
        }
        else if (guest.DuelProcess is { Phase: not BattleNativeDuelPhase.Opening, WidgetClosed: false } duel)
        {
            BattleChoiceRow[] choices = duel.WidgetRevealQ12 == 0 ? [] : guest.DuelProcessChoices.Where(choice => choice.Learned).Select(choice =>
            {
                string? reason = guest.DuelProcessChoiceUnsupportedReason(choice);
                string? status = guest.ProcessCapabilityStatus(reason);
                string controls = string.Join(" ", choice.Buttons.Select(sharedInput.NativeButtonBindingHint));
                return new BattleChoiceRow(choice.Name, status is null ? controls : $"{controls} · {status}", Unsupported: status is null && reason is not null);
            }).ToArray();
            int hundredths = NativeBattleDuelRules.DisplayHundredths(duel.RemainingTimer);
            string time = $"{hundredths / 100}.{hundredths % 100:00}";
            string caption = $"DUEL {time}";
            if (choices.Length == 0)
            {
                float captionSize = UiTheme.DefaultCaptionFontSize * layout.Scale * textScale;
                float captionHeight = theme.CaptionContentHeight(captionSize) / layout.Scale;
                UiRect timerPanel = BattleHudLayout.CommandPanel(194, 0, captionHeight);
                theme.Panel(canvas, layout.Rect(timerPanel.X, timerPanel.Y, timerPanel.Width, timerPanel.Height), caption, captionSize);
            }
            else
            {
                DrawBattleChoices(canvas, theme, layout, textScale, caption, choices, 0);
            }
        }
        else if (guest.ShotProcess is { Widget.Visible: true } shot)
        {
            int percent = Math.Clamp(100 * shot.RemainingTimer / shot.InitialTimer, 0, 100);
            DrawBattleChoices(canvas, theme, layout, textScale, $"SHOT {percent}%", [new($"{shot.RemainingAmmo} ammo"), new($"{sharedInput.NativeButtonBindingHint(8)}: Fire"), new($"{sharedInput.NativeButtonBindingHint(0x10)}: Finish")], 0);
        }
        return true;
    }
}
