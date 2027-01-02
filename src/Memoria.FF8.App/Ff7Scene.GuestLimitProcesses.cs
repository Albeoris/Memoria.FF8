using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private string GuestLimitText(string id, string original, params object?[] arguments)
    {
        string text = SystemTextCatalog.Translate(localizeSystemText, id, original, systemTextLanguage?.Invoke());
        return arguments.Length == 0 ? text : SystemTextCatalog.Format(text, original, arguments);
    }

    private int mixedSlotsChoice;
    private SlotsCardController? guestSlotsCards;
    private Guid guestSlotsDealId;
    private UiRect guestSlotsBounds;

    private CrossoverGuestHostActions? InputLimitProcess => mixedCombat?.Guests.FirstOrDefault(guest => guest.OwnsProcessInput);

    private bool ReadGuestLimitProcess(TimeSpan elapsed, bool mouseHeld, bool mouseClicked)
    {
        CrossoverGuestHostActions? caster = mixedCombat?.ActiveGuest;
        ushort boostButtons = InputLimitProcess is null ? sharedInput.HeldFieldButtons : (ushort)0;
        bool boostInput = (boostButtons & 0x100) != 0 && caster?.GuardianBoostWidget is { Enabled: true };
        caster?.SetGuardianBoostButtons(boostButtons, boostInput && sharedInput.GuardianBoostRequested);
        if (boostInput)
        {
            return true;
        }
        if (InputLimitProcess is not { } guest)
        {
            mixedSlotsChoice = 0;
            guestSlotsCards = null;
            return false;
        }
        guest.SetProcessButtons(guest.DuelProcess is null ? sharedInput.HeldFieldButtons : sharedInput.HeldDuelButtons);
        if (guest.ProcessFailure is { } failure)
        {
            unavailableBattleCommand = new(Ff7BattleCommand.Magic, 0, 0, true, false) { DisplayName = guest.SlotsChoosing ? guest.ProcessSlotsName : guest.DuelProcess is not null ? GuestLimitText("ff7.guest-limit.duel", "Duel") : guest.ShotProcess is not null ? GuestLimitText("ff7.guest-limit.shot", "Shot") : GuestLimitText("ff7.menu.limit", "Limit"), UnsupportedReason = failure };
            guest.ClearProcessFailure();
            if (guest.SlotsDeal is not null)
            {
                (mixedCombat?.Host ?? Session?.Battle)!.CancelGuestProcessSelection(guest.ActorSlot, restoreReadyTurn: false);
                guestSlotsCards = null;
            }
            return true;
        }
        if (guest.SlotsDeal is { } deal)
        {
            ReadGuestSlotsCards(guest, deal, elapsed, mouseHeld, mouseClicked);
            return true;
        }
        guestSlotsCards = null;
        if (guest.SlotsChoosing && semanticInput.Cancel)
        {
            (mixedCombat?.Host ?? Session?.Battle)!.CancelGuestProcessSelection(guest.ActorSlot);
            mixedSlotsChoice = 0;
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

    private bool DrawGuestGuardianBoost(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale)
    {
        if ((sharedInput.HeldFieldButtons & 0x100) == 0 || mixedCombat?.ActiveGuest?.GuardianBoostWidget is not { Enabled: true } boost)
        {
            return false;
        }
        string instruction = boost.Phase != 4 ? GuestLimitText("ff7.guest-limit.wait", "Wait") : boost.Window == 0 ? GuestLimitText("ff7.guest-limit.stop", "Stop") : GuestLimitText("ff7.guest-limit.press", "Press {0}", sharedInput.NativeButtonBindingHint(0x80));
        UiRect panel = DrawBattleChoices(canvas, theme, layout, textScale, GuestLimitText("ff7.guest-limit.boost", "GF BOOST {0}%", boost.DisplayPercent), [new(instruction)], 0);
        if (boost.CrossOpacity != 0)
        {
            float size = 28 * layout.Scale;
            canvas.Text("X", size, new UiRect(panel.Right - size, panel.Bottom - size - 4 * layout.Scale, size, size), new UiColor(255, 96, 96, boost.CrossOpacity), UiAlignment.Center, UiTextFlow.SingleLine);
        }
        return true;
    }

    private void ReadGuestSlotsCards(CrossoverGuestHostActions guest, BattleNativeSlotsDeal deal, TimeSpan elapsed, bool mouseHeld, bool mouseClicked)
    {
        if (guestSlotsCards is null || guestSlotsDealId != deal.Id)
        {
            guestSlotsDealId = deal.Id;
            guestSlotsCards = new(deal.Candidates.Length, deal.RevealMask, deal.SelectedIndex);
            guestSlotsCards.Begin();
        }
        SlotsCardController cards = guestSlotsCards;
        cards.Advance(elapsed, (sharedInput.HeldControlButtons & 0x40) != 0, mouseHeld);
        if (cards.Finished)
        {
            guest.SubmitSlotsCard(deal.Id);
            return;
        }
        if (semanticInput.MenuHorizontal != 0)
        {
            cards.Navigate(semanticInput.MenuHorizontal < 0 ? MenuInput.Left : MenuInput.Right);
        }
        if (semanticInput.MenuVertical != 0)
        {
            cards.Navigate(semanticInput.MenuVertical < 0 ? MenuInput.Up : MenuInput.Down);
        }
        int pointer = -1;
        for (int index = 0; index < cards.Count; index++)
        {
            if (SlotsCardView.CardBounds(guestSlotsBounds, index, cards.Spread).Contains(pointerState.X, pointerState.Y))
            {
                pointer = index;
                break;
            }
        }
        cards.Hover(pointerState.X, pointerState.Y, pointer);
        bool click = mouseClicked && pointer >= 0;
        int selected = click ? pointer : cards.FocusIndex;
        if ((click || semanticInput.Confirm) && cards.CanConfirm(click) && guest.SelectSlotsCard(deal.Id, selected))
        {
            cards.Select(selected);
        }
    }

    private bool DrawGuestLimitProcess(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale)
    {
        if (InputLimitProcess is not { } guest)
        {
            return false;
        }
        if (guest.SlotsDeal is { } deal)
        {
            guestSlotsBounds = layout.Bounds;
            if (guestSlotsCards is { } cards && guestSlotsDealId == deal.Id && !cards.Finished)
            {
                SlotsCardView.Draw(canvas, theme, layout.Bounds, cards, index => guest.SlotsCardLabel(deal.Candidates[index]), index => deal.Candidates[index].Repetitions, textScale, GuestLimitText("ff7.guest-limit.navigate", "Navigate"), sharedInput.NativeButtonBindingHint(0x40));
            }
        }
        else if (guest.SlotsChoosing && guest.SlotsProcess is { } roll)
        {
            string? reason = guest.SlotsCastUnsupportedReason;
            string? status = guest.ProcessCapabilityStatus(reason);
            DrawBattleChoices(canvas, theme, layout, textScale, GuestLimitText("ff7.guest-limit.slots", "SLOTS"), [new($"{guest.ProcessSlotsName} ×{roll.Repetitions}"), new(GuestLimitText("ff7.guest-limit.reroll", "Do over")), new(GuestLimitText("ff7.guest-limit.cast", "Cast"), status ?? "", Unsupported: status is null && reason is not null)], mixedSlotsChoice + 1);
        }
        else if (guest.DuelProcess is { Phase: not BattleNativeDuelPhase.Opening, WidgetClosed: false } duel)
        {
            BattleChoiceRow[] choices = duel.WidgetRevealQ12 == 0 ? [] : guest.DuelProcessChoices.Where(choice => choice.Learned).Select(choice =>
            {
                string? reason = guest.DuelProcessChoiceUnsupportedReason(choice);
                string? status = guest.ProcessCapabilityStatus(reason);
                string controls = string.Join(" ", choice.Buttons.Select(sharedInput.DuelButtonBindingHint));
                return new BattleChoiceRow(choice.Name, status is null ? controls : $"{controls} · {status}", Unsupported: status is null && reason is not null);
            }).ToArray();
            int hundredths = NativeBattleDuelRules.DisplayHundredths(duel.RemainingTimer);
            string time = $"{hundredths / 100}.{hundredths % 100:00}";
            string caption = GuestLimitText("ff7.guest-limit.duel.time", "DUEL {0}", time);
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
            DrawBattleChoices(canvas, theme, layout, textScale, GuestLimitText("ff7.guest-limit.shot.time", "SHOT {0}%", percent), [new(GuestLimitText("ff7.guest-limit.ammo", "{0} ammo", shot.RemainingAmmo)), new(sharedInput.NativeButtonBindingHint(8) + ": " + GuestLimitText("ff7.guest-limit.fire", "Fire")), new(sharedInput.NativeButtonBindingHint(0x10) + ": " + GuestLimitText("ff7.guest-limit.finish", "Finish"))], 0);
        }
        return true;
    }
}
