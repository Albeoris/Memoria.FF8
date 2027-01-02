using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private static readonly (Ff7BattleCommand Command, string Name) GuestMagicCategory = (Ff7BattleCommand.Magic, "Magic");
    private const int PreviousGuestCastCountPointer = -3;
    private const int NextGuestCastCountPointer = -4;
    private BattleMagicSection guestMagicSection;

    private BattleMagicSection CurrentGuestMagicSection(BattleMenuView menu)
    {
        BattleMagicSection[] sections = menu.MagicSections;
        return sections.Contains(guestMagicSection) ? guestMagicSection : sections.FirstOrDefault();
    }

    private void OpenGuestMagic(Ff7BattleSession battle, int owner, BattleMenuView menu)
    {
        battleCommandPage = GuestMagicCategory;
        highlightedBattleArgument = null;
        battleMagicCastCount = 1;
        battleMagicCastCountSelected = false;
        BattleCursorChoice? memory = PresentationPreferences.CursorMemory ? battleCursor.Selection(BattleCursorActor(battle, owner), GuestMagicCategory) : null;
        Ff7BattleCommandOption? remembered = menu.OptionsFor(GuestMagicCategory).FirstOrDefault(option => option.Argument == memory?.Action && option.UnsupportedReason is null);
        if (remembered is not null)
        {
            guestMagicSection = BattleMagicMenu.Classify(menu.Guest!.SpellDefinition(checked((byte)remembered.Argument)));
        }
        HighlightGuestMagic(battle, owner, remembered ?? menu.MagicOptions(CurrentGuestMagicSection(menu)).FirstOrDefault());
    }

    private void HighlightGuestMagic(Ff7BattleSession battle, int owner, Ff7BattleCommandOption? choice)
    {
        highlightedBattleArgument = choice?.Argument;
        if (choice is not null)
        {
            PrioritizeHighlightedBattleOption(battle, owner, choice);
        }
    }

    private bool ReadGuestMagicSelection(Ff7BattleSession battle, int owner, int? pointerArgument, bool mouseClicked)
    {
        if (battleCommandPage != GuestMagicCategory || mixedCombat?.GuestAt(owner) is not { } guest || selectedBattleCommand is not null)
        {
            return false;
        }
        if (semanticInput.Cancel)
        {
            battleCommandPage = null;
            return true;
        }

        BattleMenuView menu = ReadBattleMenu(battle, owner);
        BattleMagicSection[] sections = menu.MagicSections;
        BattleMagicSection section = CurrentGuestMagicSection(menu);
        Ff7BattleCommandOption[] actions = menu.MagicOptions(section);
        if (actions.Length == 0)
        {
            return true;
        }

        int previous = Math.Max(0, Array.FindIndex(actions, option => option.Argument == highlightedBattleArgument));
        int pointer = Array.FindIndex(actions, option => option.Argument == pointerArgument);
        int page = pointerArgument switch { PreviousGuestBattlePagePointer => -1, NextGuestBattlePagePointer => 1, _ => sharedInput.UiCharacterPage };
        int casts = pointerArgument switch { PreviousGuestCastCountPointer => -1, NextGuestCastCountPointer => 1, _ => semanticInput.MenuPage };
        int selected = pointer >= 0 ? pointer : BattleMagicMenu.MoveChoice(previous, actions.Length, semanticInput.MenuHorizontal, semanticInput.MenuVertical);
        if (selected < 0 && page == 0)
        {
            page = semanticInput.MenuHorizontal;
        }
        if (page != 0)
        {
            int index = Array.IndexOf(sections, section);
            int next = BattleMagicMenu.AdjacentSection(index, sections.Length, page);
            if (next != index)
            {
                guestMagicSection = sections[next];
                HighlightGuestMagic(battle, owner, menu.MagicOptions(guestMagicSection)[0]);
                PlayBattleCursorMoveSound();
            }
            return true;
        }
        Ff7BattleCommandOption choice = actions[Math.Max(0, selected)];
        if (casts != 0)
        {
            ChangeGuestMagicCastCount(battle, owner, choice, casts);
            return true;
        }
        if (sharedInput.UiDetailRequested || semanticInput.CardChallenge)
        {
            ReadGuestMagicRecovery(battle, owner, menu, guest);
            return true;
        }
        if (highlightedBattleArgument != choice.Argument)
        {
            HighlightGuestMagic(battle, owner, choice);
            PlayBattleCursorMoveSound();
        }
        if (pointer >= 0 && mouseClicked || semanticInput.Confirm)
        {
            SelectBattleAction(battle, owner, choice);
        }
        return true;
    }

    private void ReadGuestMagicRecovery(Ff7BattleSession battle, int owner, BattleMenuView menu, CrossoverGuestHostActions guest)
    {
        Ff7BattleCommandOption[] options = menu.MagicOptions(BattleMagicSection.Recovery);
        if (guest.PreviewMagicRecovery(options) is not { } recovery)
        {
            PlayGuestScanUnavailableSound();
            return;
        }
        Ff7BattleCommandOption action = options.Single(option => option.Argument == recovery.ActionId);
        bool confirm = highlightedBattleArgument == action.Argument;
        guestMagicSection = BattleMagicSection.Recovery;
        HighlightGuestMagic(battle, owner, action);
        if (confirm)
        {
            SelectBattleAction(battle, owner, action);
            Ff7BattleActorState target = battle.Actors.Single(actor => actor.Actor.Slot == recovery.Target);
            highlightedBattleTarget = BattleTargetIdentity(target);
            PrioritizeHighlightedBattleOption(battle, owner, action, highlightedBattleTarget);
        }
        else
        {
            PlayBattleCursorMoveSound();
        }
    }

    private bool DrawGuestMagicMenu(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, Rectangle sceneBounds, Ff7BattleSession battle, int owner, BattleMenuView menu)
    {
        if (battleCommandPage != GuestMagicCategory || menu.Guest is null)
        {
            return false;
        }
        BattleMagicSection section = CurrentGuestMagicSection(menu);
        Ff7BattleCommandOption[] options = menu.MagicOptions(section);
        int index = Math.Max(0, Array.FindIndex(options, option => option.Argument == highlightedBattleArgument));
        var scans = ShowFullMagicScanHints ? ReadKnownScanTargets(battle, battle.Actors) : null;
        string? cost = menu.Guest.BloodMagicEquipped ? $"-{BattleBloodMagic.Cost(checked((int)battle.Actors.Single(actor => actor.Actor.Slot == owner).Actor.MaxHitPoints))} HP" : null;
        BattleChoiceRow[] rows = options.Select(option => new BattleChoiceRow(CommandName(option, owner), option.CapabilityPending ? "Checking…" : cost ?? BattleCommandValue(option, guest: true), option.UnsupportedReason is not null,
            scans is { Count: > 0 } ? Ff7MagicHintTone(BattleResistanceProfile(battle, owner, option), option.ValidTargets, scans) : BattleResistanceTone.Normal)).ToArray();
        string caption = BattleMagicMenu.Caption(section, (key, fallback) => SystemTextCatalog.Translate(localizeSystemText, key, fallback));
        UiRect panel = DrawBattleChoices(canvas, theme, layout, textScale, caption, rows, index, magic: true, onRow: (row, bounds) => battlePointerRows.Add((bounds, owner, GuestMagicCategory, options[row].Argument, null)), guestPages: true);
        if (options.Length == 0)
        {
            return true;
        }
        Ff7BattleCommandOption choice = options[index];
        if (scans is { Count: > 0 })
        {
            DrawFf7MagicModelHints(canvas, theme, layout, textScale, sceneBounds, panel, BattleResistanceProfile(battle, owner, choice), choice.ValidTargets, scans);
        }
        BattleMagicSection[] sections = menu.MagicSections;
        int sectionIndex = Array.IndexOf(sections, section);
        float scale = layout.Scale;
        if (sectionIndex > 0)
        {
            DrawButton("‹", new(panel.X - 24 * scale, panel.Y, 24 * scale, 28 * scale), PreviousGuestBattlePagePointer);
        }
        if (sectionIndex < sections.Length - 1)
        {
            DrawButton("›", new(panel.Right, panel.Y, 24 * scale, 28 * scale), NextGuestBattlePagePointer);
        }
        IReadOnlyList<int> counts = battle.GuestMagicCastCounts(owner, choice.Argument);
        if (counts.Count > 1)
        {
            int count = BattleMagicMenu.ResolveCastCount(counts, battleMagicCastCount, battleMagicCastCountSelected);
            DrawButton($"×{count} ‹", new(panel.X + 8 * scale, panel.Y - 28 * scale, 60 * scale, 28 * scale), PreviousGuestCastCountPointer);
            DrawButton("›", new(panel.X + 68 * scale, panel.Y - 28 * scale, 24 * scale, 28 * scale), NextGuestCastCountPointer);
        }
        return true;

        void DrawButton(string label, UiRect bounds, int action)
        {
            theme.Panel(canvas, bounds);
            canvas.AlignedText(label, 20 * scale * textScale, bounds, theme.Foreground, UiAlignment.Center);
            battlePointerRows.Add((bounds, owner, GuestMagicCategory, action, null));
        }
    }
}
