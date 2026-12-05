using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private static readonly (Ff7BattleCommand Command, string Name) GuestLimitCategory = (Ff7BattleCommand.Limit, "Limit");
    private const int GuestLimitRevealPointer = -1;
    private bool guestLimitCommandSelected;
    private bool guestLimitPointerSelected;
    private bool suppressGuestLimitUntilRightReleased;
    private float guestLimitCommandReveal;
    private BattleLimitFamily? guestLimitFamily;

    private void ResetGuestLimitMenu()
    {
        guestLimitCommandSelected = false;
        guestLimitPointerSelected = false;
        suppressGuestLimitUntilRightReleased = false;
        guestLimitCommandReveal = 0;
        guestLimitFamily = null;
    }

    private void UpdateGuestLimitReveal(TimeSpan elapsed)
    {
        guestLimitCommandReveal = BattleLimitMenu.AdvanceReveal(guestLimitCommandReveal, guestLimitCommandSelected, elapsed);
    }

    private static bool GuestLimitAvailable(BattleMenuView menu)
    {
        return menu.Groups.FirstOrDefault().Category.Command == Ff7BattleCommand.Attack &&
            menu.LimitFamilies.Any(family => family.Options.Any(option => option.UnsupportedReason is null && (option.ValidTargets != 0 || option.CapabilityPending)));
    }

    private static string GuestLimitLabel(BattleMenuView menu)
    {
        return menu.LimitFamilies.Length == 1 ? menu.LimitFamilies[0].Name : GuestLimitCategory.Name;
    }

    private void OpenGuestLimit(Ff7BattleSession battle, int owner, BattleMenuView menu)
    {
        battleCommandPage = GuestLimitCategory;
        highlightedBattleArgument = null;
        guestLimitFamily = null;
        if (menu.LimitFamilies.Length == 1)
        {
            OpenGuestLimitFamily(battle, owner, menu.LimitFamilies[0]);
        }
    }

    private void OpenGuestLimitFamily(Ff7BattleSession battle, int owner, (BattleLimitFamily Family, string Name, Ff7BattleCommandOption[] Options) family)
    {
        guestLimitFamily = family.Family;
        highlightedBattleArgument = family.Options.FirstOrDefault()?.Argument;
        if (family.Options.FirstOrDefault() is { } first)
        {
            if (family.Family is BattleLimitFamily.Renzokuken or BattleLimitFamily.Duel)
            {
                SelectBattleAction(battle, owner, first);
            }
            else
            {
                PrioritizeHighlightedBattleOption(battle, owner, first);
            }
        }
    }

    private bool ReadGuestLimitSelection(Ff7BattleSession battle, int owner, (Ff7BattleCommand Command, string Name)? pointerCategory, int? pointerArgument, (int Slot, int Identity)? target)
    {
        if (mixedCombat?.GuestAt(owner) is null)
        {
            return false;
        }
        BattleMenuView menu = ReadBattleMenu(battle, owner);
        if (battleCommandPage is null && selectedBattleCommand is null)
        {
            ushort held = sharedInput.HeldFieldButtons;
            suppressGuestLimitUntilRightReleased &= BattleLimitMenu.RightHeld(held);
            bool pointed = pointerCategory == GuestLimitCategory && pointerArgument == GuestLimitRevealPointer;
            if (pointed)
            {
                guestLimitPointerSelected = !guestLimitPointerSelected;
            }
            else if (semanticInput.MenuVertical != 0 || semanticInput.Cancel || pointerCategory is { Command: not Ff7BattleCommand.Attack })
            {
                guestLimitPointerSelected = false;
            }
            int root = Array.FindIndex(menu.Groups, group => group.Category == highlightedBattleCategory);
            bool select = semanticInput.MenuVertical == 0 && BattleLimitMenu.DirectionAllowsReveal(held) && (BattleLimitMenu.RightHeld(held) || semanticInput.MenuHorizontal > 0 || guestLimitPointerSelected);
            bool next = BattleLimitMenu.SelectsLimit(select, Math.Max(0, root), GuestLimitAvailable(menu), suppressGuestLimitUntilRightReleased);
            if (next != guestLimitCommandSelected)
            {
                guestLimitCommandSelected = next;
                PlayBattleCursorMoveSound();
            }
            return pointed;
        }
        if (battleCommandPage != GuestLimitCategory)
        {
            return false;
        }

        if (semanticInput.Cancel && selectedBattleCommand is { } direct && (direct.Command == Ff7BattleCommand.Limit || guestLimitFamily == BattleLimitFamily.Duel))
        {
            deferredBattleConfirmation = null;
            selectedBattleCommand = null;
            highlightedBattleTarget = null;
            if (menu.LimitFamilies.Length > 1)
            {
                guestLimitFamily = null;
                highlightedBattleArgument = null;
            }
            else
            {
                battleCommandPage = null;
            }
            return true;
        }
        if (selectedBattleCommand is not null)
        {
            return false;
        }
        if (semanticInput.Cancel)
        {
            if (guestLimitFamily is not null && menu.LimitFamilies.Length > 1)
            {
                guestLimitFamily = null;
                highlightedBattleArgument = null;
            }
            else
            {
                battleCommandPage = null;
            }
            return true;
        }

        bool pointedInPage = pointerCategory == GuestLimitCategory && target is null;
        if (guestLimitFamily is null)
        {
            var families = menu.LimitFamilies;
            if (families.Length == 0)
            {
                battleCommandPage = null;
                return true;
            }
            int previous = Math.Max(0, Array.FindIndex(families, family => (int)family.Family == highlightedBattleArgument));
            int pointer = pointedInPage ? Array.FindIndex(families, family => (int)family.Family == pointerArgument) : -1;
            int index = pointer >= 0 ? pointer : MoveBattleChoice(previous, families.Length, semanticInput.MenuVertical);
            if (previous != index)
            {
                PlayBattleCursorMoveSound();
            }
            var selected = families[index];
            highlightedBattleArgument = (int)selected.Family;
            if (pointer >= 0 || semanticInput.Confirm)
            {
                if (selected.Options.Any(option => option.UnsupportedReason is null))
                {
                    OpenGuestLimitFamily(battle, owner, selected);
                }
                else
                {
                    PlayGuestScanUnavailableSound();
                }
            }
            return true;
        }

        Ff7BattleCommandOption[] options = menu.OptionsFor(GuestLimitCategory, guestLimitFamily);
        if (options.Length == 0)
        {
            guestLimitFamily = null;
            highlightedBattleArgument = null;
            return true;
        }
        int previousAction = Math.Max(0, Array.FindIndex(options, option => option.Argument == highlightedBattleArgument));
        int pointerAction = pointedInPage ? Array.FindIndex(options, option => option.Argument == pointerArgument) : -1;
        int selectedAction = pointerAction >= 0 ? pointerAction : MoveBattleChoice(previousAction, options.Length, semanticInput.MenuVertical);
        Ff7BattleCommandOption action = options[selectedAction];
        if (highlightedBattleArgument != action.Argument)
        {
            highlightedBattleArgument = action.Argument;
            PrioritizeHighlightedBattleOption(battle, owner, action);
            PlayBattleCursorMoveSound();
        }
        if (pointerAction >= 0 || semanticInput.Confirm)
        {
            SelectBattleAction(battle, owner, action);
        }
        return true;
    }

    private bool DrawGuestLimitMenu(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, int owner, BattleMenuView menu)
    {
        if (battleCommandPage != GuestLimitCategory || menu.Guest is null)
        {
            return false;
        }
        string limit = SystemTextCatalog.Translate(localizeSystemText, "battle.ui.choicelabels.limit", "Limit");
        if (guestLimitFamily is { } family)
        {
            var chosen = menu.LimitFamilies.FirstOrDefault(entry => entry.Family == family);
            Ff7BattleCommandOption[] options = chosen.Options ?? [];
            BattleChoiceRow[] rows = options.Select(option => new BattleChoiceRow(CommandName(option, owner), Unsupported: option.UnsupportedReason is not null)).ToArray();
            int selected = Math.Max(0, Array.FindIndex(options, option => option.Argument == highlightedBattleArgument));
            DrawBattleChoices(canvas, theme, layout, textScale, chosen.Name ?? limit, rows, selected, onRow: (row, bounds) => battlePointerRows.Add((bounds, owner, GuestLimitCategory, options[row].Argument, null)), guestPages: true);
        }
        else
        {
            var families = menu.LimitFamilies;
            BattleChoiceRow[] rows = families.Select(entry => new BattleChoiceRow(entry.Name, Unsupported: entry.Options.All(option => option.UnsupportedReason is not null))).ToArray();
            int selected = Math.Max(0, Array.FindIndex(families, entry => (int)entry.Family == highlightedBattleArgument));
            DrawBattleChoices(canvas, theme, layout, textScale, limit, rows, selected, onRow: (row, bounds) => battlePointerRows.Add((bounds, owner, GuestLimitCategory, (int)families[row].Family, null)), guestPages: true);
        }
        return true;
    }
}
