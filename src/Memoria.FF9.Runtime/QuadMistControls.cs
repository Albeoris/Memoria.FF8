using System.Numerics;

namespace Memoria.FF9.Runtime;

public sealed partial class QuadMistMatch
{
    /// <summary>Chooses a single ordinary button from the visible hand and board. Never consumes random rolls.</summary>
    public int NextButton(GameProgress progress)
    {
        const int confirm = Ff9Session.ConfirmButton;
        const int right = 0x20;
        if (Delay != 0)
        {
            return 0;
        }
        if (Tutorial != 0)
        {
            return confirm;
        }
        List<QuadMistPiece> cards = progress.CardCollection.Pieces;
        switch (Phase)
        {
            case QuadMistPhase.Select:
            case QuadMistPhase.Discard:
            {
                int[] available = Enumerable.Range(0, cards.Count).Except(Selection).ToArray();
                int index = Discarding ? available.MinBy(i => cards[i].Value) : available.MaxBy(i => cards[i].Value);
                if (Cursor != cards[index].Id)
                {
                    return MoveTo(QuadMistCollection.GridIndex(cards[index].Id), Columns, QuadMistCollection.GridIndex(Cursor));
                }
                return Copies(progress.CardCollection)[Offset] == index ? confirm : 0x800;
            }
            case QuadMistPhase.Hand:
            case QuadMistPhase.Place:
            {
                int[] hand = Phase == QuadMistPhase.Hand ? Hand(true) : [HandSlot];
                var move = hand.SelectMany(card => Enumerable.Range(0, Board.Length).Where(cell => Board[cell] == Empty).Select(cell => (card, cell))).MaxBy(m => PlayerScore(m.card, m.cell));
                return Phase == QuadMistPhase.Place ? MoveTo(move.cell, 4) : HandSlot == move.card ? confirm : HandSlot < move.card ? 0x40 : 0x10;
            }
            case QuadMistPhase.Target:
            {
                QuadMistPiece card = Pieces[Board[Origin]];
                int index = Targets(Origin, card, PlayerTurn).Duels.MaxBy(cell => DuelRating(card, cell));
                return MoveTo(index, 4);
            }
            case QuadMistPhase.Prize:
                int best = Prizes().MaxBy(i => Pieces[i].Value);
                return Cursor == best ? confirm : Cursor < best ? 0x40 : 0x10;
            case QuadMistPhase.Confirm:
            case QuadMistPhase.ConfirmDiscard:
                return Yes ? confirm : right;
            case QuadMistPhase.Quit:
            case QuadMistPhase.Rematch:
                return Yes && Result != QuadMistResult.Draw ? right : confirm;
            case QuadMistPhase.Insufficient:
            case QuadMistPhase.Score:
            case QuadMistPhase.Transfer:
                return confirm;
            default:
                return 0;
        }
    }

    private void Unselect(QuadMistCollection stock, int index)
    {
        Cursor = stock.Pieces[Selection[index]].Id;
        Offset = 0;
        Selection.RemoveAt(index);
    }

    private void MoveBoardCursor(MenuInput input, Action<FieldSound>? sound)
    {
        int x = Math.Clamp(Cursor % 4 + input.Horizontal, 0, 3);
        int y = Math.Clamp(Cursor / 4 + input.Vertical, 0, 3);
        if (Cursor != y * 4 + x)
        {
            Cursor = y * 4 + x;
            Play(sound, Cue.Cursor);
        }
    }

    private int MoveTo(int target, int columns, int? gridPosition = null)
    {
        int cursor = gridPosition ?? Cursor;
        if (cursor / columns != target / columns)
        {
            return cursor < target ? 0x40 : 0x10;
        }
        if (cursor != target)
        {
            return cursor < target ? 0x20 : 0x80;
        }
        return Ff9Session.ConfirmButton;
    }

    private int PlayerScore(int card, int cell)
    {
        QuadMistPiece piece = Pieces[card];
        var (direct, duels) = Targets(cell, piece, true);
        int score = 100 * BitOperations.PopCount((uint)direct);
        foreach (int defender in duels)
        {
            score += DuelRating(piece, defender);
        }
        for (int i = 0; i < Directions.Length; i++)
        {
            int x = cell % 4 + Directions[i].X;
            int y = cell / 4 + Directions[i].Y;
            if ((uint)x < 4 && (uint)y < 4 && Board[4 * y + x] == Empty)
            {
                score += (piece.Arrows & 1 << i) != 0 ? 2 : -10;
            }
        }
        return score;
    }

    private int DuelRating(QuadMistPiece card, int cell)
    {
        var (attack, defense) = card.Duel(Pieces[Board[cell]]);
        double chance = attack <= defense ? (attack - 1.0) / (2 * defense) : 1 - (defense + 1.0) / (2 * attack);
        var (direct, duels) = Targets(cell, Pieces[Board[cell]], true);
        int combo = BitOperations.PopCount((uint)direct) + duels.Length;
        return (int)(100 * (chance * (2 + combo) - 1));
    }
}
