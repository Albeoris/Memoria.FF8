using System.Globalization;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private static readonly (Ff7BattleCommand Command, string Name) GuestDrawCategory = (Ff7BattleCommand.Magic, "Draw");
    private bool guestDrawCast;

    private readonly record struct GuestDrawChoice(byte Magic, int Source, Ff7BattleCommandOption Option);

    private static bool IsGuestDrawCategory((Ff7BattleCommand Command, string Name) category) => category == GuestDrawCategory;

    private static GuestDrawChoice[] ReadGuestDrawChoices(Ff7BattleSession battle, BattleMenuView menu, bool cast)
    {
        Dictionary<byte, (GuestDrawChoice Choice, int Score)> choices = [];
        foreach (Ff7BattleCommandOption option in menu.OptionsFor(GuestDrawCategory))
        {
            bool available = option.UnsupportedReason is null && (option.ValidTargets != 0 || option.CapabilityPending);
            if (!available || (cast ? !CrossoverGuestHostActions.IsDrawCast(option.Argument) : !CrossoverGuestHostActions.IsDrawStock(option.Argument)))
            {
                continue;
            }

            byte magic = CrossoverGuestHostActions.DrawMagic(option.Argument);
            int sources = cast ? 1 << CrossoverGuestHostActions.DrawSource(option.Argument) : option.ValidTargets;
            foreach (Ff7BattleActorState actor in battle.Actors)
            {
                int slot = actor.Actor.Slot;
                if ((sources & (1 << slot)) == 0 || !CrossoverGuestHostActions.IsAvailableDrawSource(actor.Actor))
                {
                    continue;
                }

                int score = menu.Guest?.DrawSourceScore(slot, magic, cast) ?? 1;
                if (score > 0 && (!choices.TryGetValue(magic, out var current) || score > current.Score))
                {
                    choices[magic] = (new(magic, slot, option), score);
                }
            }
        }
        return choices.Values.Select(entry => entry.Choice).OrderBy(choice => choice.Magic).ToArray();
    }

    private void OpenGuestDraw(Ff7BattleSession battle, int owner, BattleMenuView menu)
    {
        GuestDrawChoice[] stock = menu.DrawChoices(battle, cast: false);
        GuestDrawChoice[] cast = menu.DrawChoices(battle, cast: true);
        if (stock.Length == 0 && cast.Length == 0)
        {
            RejectEmptyGuestDraw();
            return;
        }

        battleCommandPage = GuestDrawCategory;
        displayedGuestSmartPreview = null;
        guestDrawCast = stock.Length == 0;
        GuestDrawChoice[] choices = guestDrawCast ? cast : stock;
        BattleCursorChoice? memory = PresentationPreferences.CursorMemory ? battleCursor.Selection(BattleCursorActor(battle, owner), GuestDrawCategory) : null;
        int previous = memory is null ? -1 : Array.FindIndex(choices, choice => choice.Magic == CrossoverGuestHostActions.DrawMagic((ushort)memory.Action));
        HighlightGuestDrawChoice(battle, owner, choices[Math.Max(0, previous)]);
    }

    private void RejectEmptyGuestDraw()
    {
        string reason = SystemTextCatalog.Translate(localizeSystemText, "battle.ui.confirmdrawselection.no.drawable.entries.remain", "No drawable entries remain.");
        unavailableBattleCommand = new(GuestDrawCategory.Command, 0, 0, true, true) { DisplayName = GuestDrawCategory.Name, UnsupportedReason = reason };
    }

    private void HighlightGuestDrawChoice(Ff7BattleSession battle, int owner, GuestDrawChoice choice)
    {
        highlightedBattleArgument = choice.Magic;
        if (guestDrawCast)
        {
            PrioritizeHighlightedBattleOption(battle, owner, choice.Option);
        }
    }

    private bool ReadGuestDrawSelection(Ff7BattleSession battle, int owner, int? pointerArgument, bool mouseClicked)
    {
        if (battleCommandPage != GuestDrawCategory)
        {
            return false;
        }
        if (semanticInput.Cancel)
        {
            if (selectedBattleCommand is null)
            {
                battleCommandPage = null;
            }
            selectedBattleCommand = null;
            deferredBattleConfirmation = null;
            highlightedBattleTarget = null;
            return true;
        }

        BattleMenuView menu = ReadBattleMenu(battle, owner);
        GuestDrawChoice[] choices = menu.DrawChoices(battle, guestDrawCast);
        bool pageChanged = choices.Length == 0;
        if (pageChanged)
        {
            choices = menu.DrawChoices(battle, !guestDrawCast);
            if (choices.Length == 0)
            {
                selectedBattleCommand = null;
                deferredBattleConfirmation = null;
                battleCommandPage = null;
                RejectEmptyGuestDraw();
                return true;
            }
            guestDrawCast = !guestDrawCast;
        }

        int previous = Array.FindIndex(choices, choice => choice.Magic == highlightedBattleArgument);
        if (previous < 0 || pageChanged)
        {
            selectedBattleCommand = null;
            deferredBattleConfirmation = null;
            HighlightGuestDrawChoice(battle, owner, choices[Math.Max(0, previous)]);
            return true;
        }
        if (selectedBattleCommand is { } cast)
        {
            Ff7BattleCommandOption current = choices[previous].Option;
            if (cast.Argument == current.Argument)
            {
                return false;
            }
            selectedBattleCommand = current;
            deferredBattleConfirmation = null;
            PrioritizeHighlightedBattleOption(battle, owner, current, highlightedBattleTarget);
            return true;
        }

        BattleDrawLayout grid = BattleDrawLayout.Calculate(choices.Length);
        int pageDirection = (mouseClicked ? pointerArgument : null) switch { PreviousGuestBattlePagePointer => -1, NextGuestBattlePagePointer => 1, _ => semanticInput.MenuPage };
        int next = Array.FindIndex(choices, choice => choice.Magic == pointerArgument);
        bool pointer = next >= 0;
        if (!pointer)
        {
            next = previous;
            if (pageDirection == 0 && semanticInput.MenuHorizontal != 0)
            {
                next = grid.MoveHorizontal(previous, Math.Sign(semanticInput.MenuHorizontal));
                if (next < 0)
                {
                    pageDirection = semanticInput.MenuHorizontal;
                    next = previous;
                }
            }
            else if (pageDirection == 0 && semanticInput.MenuVertical != 0)
            {
                next = grid.MoveVertical(previous, Math.Sign(semanticInput.MenuVertical));
            }
        }

        if (pageDirection != 0 && (pageDirection > 0) != guestDrawCast && menu.DrawChoices(battle, !guestDrawCast) is { Length: > 0 } other)
        {
            guestDrawCast = !guestDrawCast;
            int sameSpell = Array.FindIndex(other, choice => choice.Magic == choices[previous].Magic);
            HighlightGuestDrawChoice(battle, owner, other[Math.Max(0, sameSpell)]);
            PlayBattleCursorMoveSound();
            return true;
        }
        if (next != previous)
        {
            HighlightGuestDrawChoice(battle, owner, choices[next]);
            PlayBattleCursorMoveSound();
        }
        if (!(pointer && mouseClicked) && !semanticInput.Confirm)
        {
            return true;
        }

        GuestDrawChoice selected = choices[next];
        if (guestDrawCast)
        {
            SelectBattleAction(battle, owner, selected.Option);
        }
        else if (battle.Submit(owner, selected.Option.Command, selected.Option.Argument, (ushort)(1 << selected.Source)))
        {
            if (PresentationPreferences.CursorMemory)
            {
                int identity = battle.Actors.Single(actor => actor.Actor.Slot == selected.Source).Identity;
                battleCursor.Remember(BattleCursorActor(battle, owner), GuestDrawCategory, new(selected.Option.Argument, selected.Source, identity, false));
            }
            battleCommandPage = null;
        }
        else
        {
            RejectEmptyGuestDraw();
        }
        return true;
    }

    private bool DrawGuestDrawMenu(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, Rectangle sceneBounds, Ff7BattleSession battle, int owner, BattleMenuView menu)
    {
        if (battleCommandPage != GuestDrawCategory || selectedBattleCommand is not null)
        {
            return false;
        }
        GuestDrawChoice[] choices = menu.DrawChoices(battle, guestDrawCast);
        if (choices.Length == 0)
        {
            return true;
        }

        int selected = Math.Max(0, Array.FindIndex(choices, choice => choice.Magic == highlightedBattleArgument));
        string caption = guestDrawCast ? SystemTextCatalog.Translate(localizeSystemText, "battle.ui.choicelabels.cast", "Cast") : menu.Groups.First(group => group.Category == GuestDrawCategory).Name;
        BattleChoiceRow[] rows = choices.Select(choice => new BattleChoiceRow(menu.Guest?.DrawSpellName(choice.Magic) ?? CommandName(choice.Option, owner), guestDrawCast ? "" : choice.Option.Cost.ToString(CultureInfo.InvariantCulture))).ToArray();
        UiRect panel = DrawBattleChoices(canvas, theme, layout, textScale, caption, rows, selected, magic: true,
            onRow: (row, bounds) => battlePointerRows.Add((bounds, owner, GuestDrawCategory, choices[row].Magic, null)),
            captionColor: guestDrawCast ? new UiColor(255, 255, 0) : null);
        if (menu.DrawChoices(battle, !guestDrawCast).Length != 0)
        {
            float scale = layout.Scale;
            UiRect arrow = new(guestDrawCast ? panel.X - 24 * scale : panel.Right, panel.Y + (panel.Height - 28 * scale) / 2, 24 * scale, 28 * scale);
            canvas.Image(new UiImageSource(UiImageKind.Icon, 6, (battle.Tick & 2) != 0 ? 0 : 5, FlipHorizontal: guestDrawCast), arrow);
            battlePointerRows.Add((arrow, owner, GuestDrawCategory, guestDrawCast ? PreviousGuestBattlePagePointer : NextGuestBattlePagePointer, null));
        }
        DrawBattleActorPointer(canvas, theme, layout, sceneBounds, battle, choices[selected].Source);
        return true;
    }
}
