using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class PartyMenu
{
    public Dictionary<int, int> CardOffsets { get; set; } = [];
    public bool ConfirmCardDiscard { get; set; }
    public bool DiscardCard { get; set; }
    public bool CardHelp { get; set; }

    private void OpenCard(Ff9Resources resources, GameProgress progress, Action<FieldSound>? sound)
    {
        // Field rewards can still lack stats. Viewing them must not grant the starter cards for a match.
        progress.CardCollection.Materialize(progress.Cards, resources.CardRules);
        CardOffsets.Clear();
        ConfirmCardDiscard = false;
        DiscardCard = false;
        CardHelp = false;
        PlayMenuSound(sound, 103);
    }

    private bool ValidateCard(GameProgress progress)
    {
        if ((uint)Cursor >= 100 || CardOffsets == null || progress.Cards.Count != progress.CardCollection.Pieces.Count)
        {
            return false;
        }
        foreach (var (id, offset) in CardOffsets)
        {
            if ((uint)id >= 100 || (uint)offset >= progress.Cards.Count(card => card == id))
            {
                return false;
            }
        }
        return ConfirmCardDiscard ? progress.Cards.Contains(Cursor) : !DiscardCard;
    }

    public int CardIndex(GameProgress progress)
    {
        int index = progress.Cards.IndexOf(Cursor);
        for (int copy = CardOffsets.GetValueOrDefault(Cursor); copy > 0 && index >= 0; copy--)
        {
            index = progress.Cards.IndexOf(Cursor, index + 1);
        }
        return index;
    }

    private void HandleCard(MenuInput input, GameProgress progress, Action<FieldSound>? sound)
    {
        if ((input.Buttons & Ff9Session.SelectButton) != 0)
        {
            CardHelp = !CardHelp;
            PlayMenuSound(sound, CardHelp ? 682 : 101);
        }
        if (ConfirmCardDiscard)
        {
            if (input.Vertical != 0 || input.Horizontal != 0)
            {
                DiscardCard = !DiscardCard;
                PlayMenuSound(sound, 103);
            }
            if (input.Cancel || input.Confirm)
            {
                PlayMenuSound(sound, !input.Cancel && DiscardCard ? 103 : 101);
                if (!input.Cancel && DiscardCard)
                {
                    progress.RemoveCardAt(CardIndex(progress));
                    int remaining = progress.Cards.Count(id => id == Cursor);
                    if (remaining <= 1)
                    {
                        CardOffsets.Remove(Cursor);
                    }
                    else
                    {
                        CardOffsets[Cursor] = Math.Min(remaining - 1, CardOffsets.GetValueOrDefault(Cursor));
                    }
                }
                ConfirmCardDiscard = false;
                DiscardCard = false;
            }
            return;
        }
        if (input.Cancel)
        {
            PlayMenuSound(sound, 101);
            CardOffsets.Clear();
            CardHelp = false;
            Cursor = 0;
            Page = PartyPage.Main;
            return;
        }

        const int columns = QuadMistMatch.Columns;
        int row = (Cursor % columns + columns + input.Vertical) % columns;
        int column = (Cursor / columns + columns + input.Horizontal) % columns;
        int next = column * columns + row;
        if (Cursor != next)
        {
            Cursor = next;
            PlayMenuSound(sound, 103);
        }
        if ((input.Buttons & 0xC00) != 0)
        {
            int count = progress.Cards.Count(id => id == Cursor);
            if (count > 1)
            {
                int step = (input.Buttons & 0x800) != 0 ? 1 : -1;
                CardOffsets[Cursor] = (CardOffsets.GetValueOrDefault(Cursor) + count + step) % count;
                PlayMenuSound(sound, 1047);
            }
        }
        if (input.Confirm)
        {
            ConfirmCardDiscard = progress.Cards.Contains(Cursor);
            PlayMenuSound(sound, ConfirmCardDiscard ? 103 : 102);
        }
    }

    public static (int Types, int Points, int Level) CardStatistics(IReadOnlyList<QuadMistPiece> cards)
    {
        Span<bool> ids = stackalloc bool[100];
        Span<bool> patterns = stackalloc bool[256];
        ids.Clear();
        patterns.Clear();
        int types = 0;
        int points = 0;
        foreach (QuadMistPiece card in cards)
        {
            if (!ids[card.Id])
            {
                ids[card.Id] = true;
                types++;
                points += 10;
            }
            if (!patterns[card.Arrows])
            {
                patterns[card.Arrows] = true;
                points += 5;
            }
            points += Math.Max(0, card.Type - 1);
        }
        ReadOnlySpan<int> levels = [0, 300, 400, 500, 600, 700, 800, 900, 1000, 1100, 1200, 1250, 1300, 1320, 1330, 1340, 1350, 1360, 1370, 1380, 1390, 1400, 1420, 1470, 1510, 1550, 1600, 1650, 1680, 1690, 1698, 1700];
        int level = 0;
        while (level + 1 < levels.Length && points >= levels[level + 1])
        {
            level++;
        }
        return (types, points, level);
    }
}
