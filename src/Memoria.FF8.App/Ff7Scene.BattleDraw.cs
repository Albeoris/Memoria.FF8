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
    private (int Slot, int Identity)? guestDrawSource;
    private bool choosingGuestDrawMode;
    private int guestDrawMode;

    private readonly record struct GuestDrawSpell(Ff7BattleCommandOption Stock, Ff7BattleCommandOption Cast);

    private static bool IsGuestDrawCategory((Ff7BattleCommand Command, string Name) category) => category == GuestDrawCategory;

    private void ResetGuestDrawSelection()
    {
        guestDrawSource = null;
        choosingGuestDrawMode = false;
        guestDrawMode = 0;
    }

    private static Ff7BattleCommandOption GuestDrawSourceOption(Ff7BattleSession battle)
    {
        ushort targets = 0;
        foreach (Ff7BattleActorState actor in battle.Actors)
        {
            if (actor.Actor.Slot >= 4 && actor.Actor.HitPoints > 0 && (actor.Actor.Statuses & 0x4001) == 0 && (actor.Actor.Conditions & 8) != 0)
            {
                targets |= (ushort)(1 << actor.Actor.Slot);
            }
        }
        return new(GuestDrawCategory.Command, 0, targets, true, true) { Category = GuestDrawCategory.Name, DisplayName = GuestDrawCategory.Name };
    }

    private static GuestDrawSpell[] GuestDrawSpells(BattleMenuView menu, int source)
    {
        Ff7BattleCommandOption[] options = menu.OptionsFor(GuestDrawCategory);
        List<GuestDrawSpell> spells = [];
        foreach (Ff7BattleCommandOption cast in options)
        {
            if (!CrossoverGuestHostActions.IsDrawCast(cast.Argument) || CrossoverGuestHostActions.DrawSource(cast.Argument) != source)
            {
                continue;
            }
            ushort stockKey = CrossoverGuestHostActions.DrawStockAbility(CrossoverGuestHostActions.DrawMagic(cast.Argument));
            if (Array.Find(options, option => option.Argument == stockKey && (option.ValidTargets & (1 << source)) != 0) is { } stock)
            {
                spells.Add(new(stock, cast));
            }
        }
        return spells.ToArray();
    }

    private bool ReadGuestDrawSelection(Ff7BattleSession battle, int owner, int? pointerArgument, (int Slot, int Identity)? pointerTarget)
    {
        if (battleCommandPage != GuestDrawCategory)
        {
            return false;
        }
        Ff7BattleCommandOption sourceOption = GuestDrawSourceOption(battle);
        if (guestDrawSource is null)
        {
            ReadGuestDrawSource(battle, owner, sourceOption, pointerTarget);
            return true;
        }
        var source = guestDrawSource.Value;
        if (!BattleTargets(battle, sourceOption).Any(actor => BattleTargetIdentity(actor) == source))
        {
            ReturnToGuestDrawSources();
            return true;
        }
        GuestDrawSpell[] spells = GuestDrawSpells(ReadBattleMenu(battle, owner), source.Slot);
        if (spells.Length == 0)
        {
            ReturnToGuestDrawSources();
            return true;
        }
        int index = Array.FindIndex(spells, spell => spell.Stock.Argument == highlightedBattleArgument);
        if (index < 0 && choosingGuestDrawMode)
        {
            choosingGuestDrawMode = false;
            selectedBattleCommand = null;
            deferredBattleConfirmation = null;
            highlightedBattleArgument = spells[0].Stock.Argument;
            return true;
        }
        if (selectedBattleCommand is not null)
        {
            if (!semanticInput.Cancel)
            {
                return false;
            }
            selectedBattleCommand = null;
            deferredBattleConfirmation = null;
            return true;
        }
        if (semanticInput.Cancel)
        {
            if (choosingGuestDrawMode)
            {
                choosingGuestDrawMode = false;
            }
            else
            {
                ReturnToGuestDrawSources();
            }
            return true;
        }
        if (choosingGuestDrawMode)
        {
            ReadGuestDrawMode(battle, owner, source, spells[index], pointerArgument);
        }
        else
        {
            int pointer = Array.FindIndex(spells, spell => spell.Stock.Argument == pointerArgument);
            int next = pointer >= 0 ? pointer : MoveBattleChoice(Math.Max(index, 0), spells.Length, semanticInput.MenuVertical);
            highlightedBattleArgument = spells[next].Stock.Argument;
            if (next != Math.Max(index, 0))
            {
                PlayBattleCursorMoveSound();
            }
            if (pointer >= 0 || semanticInput.Confirm && (index >= 0 || spells.Length == 1 || semanticInput.MenuVertical != 0))
            {
                choosingGuestDrawMode = true;
                bool rememberedCast = PresentationPreferences.CursorMemory && battleCursor.Selection(BattleCursorActor(battle, owner), GuestDrawCategory)?.Action == spells[next].Cast.Argument;
                guestDrawMode = rememberedCast ? 1 : 0;
                PrioritizeHighlightedBattleOption(battle, owner, spells[next].Cast);
            }
        }
        return true;
    }

    private void ReadGuestDrawSource(Ff7BattleSession battle, int owner, Ff7BattleCommandOption option, (int Slot, int Identity)? pointerTarget)
    {
        if (semanticInput.Cancel)
        {
            battleCommandPage = null;
            highlightedBattleTarget = null;
            return;
        }
        List<Ff7BattleActorState> targets = BattleTargets(battle, option);
        if (targets.Count == 0)
        {
            return;
        }
        int previous = targets.FindIndex(actor => BattleTargetIdentity(actor) == highlightedBattleTarget);
        int pointer = targets.FindIndex(actor => BattleTargetIdentity(actor) == pointerTarget);
        int direction = semanticInput.MenuVertical != 0 ? semanticInput.MenuVertical : semanticInput.MenuHorizontal;
        int index = pointer >= 0 ? pointer : MoveBattleChoice(Math.Max(0, previous), targets.Count, direction);
        var target = BattleTargetIdentity(targets[index]);
        bool confirm = pointer >= 0 || semanticInput.Confirm && (highlightedBattleTarget is null || previous >= 0 || direction != 0);
        highlightedBattleTarget = target;
        if (index != Math.Max(0, previous))
        {
            PlayBattleCursorMoveSound();
        }
        if (!confirm)
        {
            return;
        }
        GuestDrawSpell[] spells = GuestDrawSpells(ReadBattleMenu(battle, owner), target.Slot);
        if (spells.Length == 0)
        {
            unavailableBattleCommand = option with { UnsupportedReason = SystemTextCatalog.Translate(localizeSystemText, "battle.ui.draw.empty.source", "Has nothing to draw.") };
            return;
        }
        guestDrawSource = target;
        BattleCursorChoice? memory = PresentationPreferences.CursorMemory ? battleCursor.Selection(BattleCursorActor(battle, owner), GuestDrawCategory) : null;
        int remembered = memory is not null && memory.DrawSource == target ? Array.FindIndex(spells, spell => spell.Stock.Argument == memory.Action || spell.Cast.Argument == memory.Action) : -1;
        highlightedBattleArgument = spells[Math.Max(0, remembered)].Stock.Argument;
    }

    private void ReadGuestDrawMode(Ff7BattleSession battle, int owner, (int Slot, int Identity) source, GuestDrawSpell spell, int? pointerArgument)
    {
        bool pointer = pointerArgument is 0 or 1;
        int next = pointer ? pointerArgument!.Value : MoveBattleChoice(guestDrawMode, 2, semanticInput.MenuVertical);
        if (next != guestDrawMode)
        {
            guestDrawMode = next;
            PlayBattleCursorMoveSound();
        }
        if (!pointer && !semanticInput.Confirm)
        {
            return;
        }
        Ff7BattleCommandOption option = guestDrawMode == 0 ? spell.Stock : spell.Cast;
        if (guestDrawMode == 1)
        {
            SelectBattleAction(battle, owner, option);
            return;
        }
        if (option.UnsupportedReason is null && battle.Submit(owner, option.Command, option.Argument, (ushort)(1 << source.Slot)))
        {
            if (PresentationPreferences.CursorMemory)
            {
                battleCursor.Remember(BattleCursorActor(battle, owner), GuestDrawCategory, new(option.Argument, source.Slot, source.Identity, false, source));
            }
            battleCommandPage = null;
            ResetGuestDrawSelection();
            return;
        }
        unavailableBattleCommand = option with { UnsupportedReason = option.UnsupportedReason ?? "The Draw source is no longer available." };
    }

    private void ReturnToGuestDrawSources()
    {
        highlightedBattleTarget = guestDrawSource;
        highlightedBattleArgument = null;
        selectedBattleCommand = null;
        deferredBattleConfirmation = null;
        ResetGuestDrawSelection();
    }

    private bool DrawGuestDrawMenu(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, Rectangle sceneBounds, Ff7BattleSession battle, int owner, BattleMenuView menu)
    {
        if (battleCommandPage != GuestDrawCategory || selectedBattleCommand is not null)
        {
            return false;
        }
        if (guestDrawSource is not { } source)
        {
            DrawBattleTargets(canvas, theme, layout, textScale, sceneBounds, battle, owner, GuestDrawSourceOption(battle), selectingDrawSource: true);
            return true;
        }
        GuestDrawSpell[] spells = GuestDrawSpells(menu, source.Slot);
        int selected = Math.Max(0, Array.FindIndex(spells, spell => spell.Stock.Argument == highlightedBattleArgument));
        if (spells.Length == 0)
        {
            return true;
        }
        if (choosingGuestDrawMode)
        {
            GuestDrawSpell spell = spells[selected];
            string stock = SystemTextCatalog.Translate(localizeSystemText, "battle.ui.draw.stock", "Stock");
            string cast = SystemTextCatalog.Translate(localizeSystemText, "battle.ui.choicelabels.cast", "Cast");
            BattleChoiceRow[] modes = [new(stock, Unsupported: spell.Stock.UnsupportedReason is not null), new(cast, Unsupported: spell.Cast.UnsupportedReason is not null)];
            DrawBattleChoices(canvas, theme, layout, textScale, CommandName(spell.Stock, owner), modes, guestDrawMode, onRow: (row, bounds) => battlePointerRows.Add((bounds, owner, GuestDrawCategory, row, null)));
        }
        else
        {
            BattleChoiceRow[] rows = spells.Select(spell => new BattleChoiceRow(CommandName(spell.Stock, owner), spell.Stock.Cost.ToString(CultureInfo.InvariantCulture), spell.Stock.UnsupportedReason is not null && spell.Cast.UnsupportedReason is not null)).ToArray();
            DrawBattleChoices(canvas, theme, layout, textScale, GuestDrawCategory.Name, rows, selected, onRow: (row, bounds) => battlePointerRows.Add((bounds, owner, GuestDrawCategory, spells[row].Stock.Argument, null)));
        }
        DrawBattleActorPointer(canvas, theme, layout, sceneBounds, battle, source.Slot);
        return true;
    }
}
