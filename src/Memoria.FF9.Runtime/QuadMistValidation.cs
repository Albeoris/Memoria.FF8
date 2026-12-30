using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class QuadMistMatch
{
    internal void Validate(GameProgress progress, QuadMistRules rules)
    {
        int count = progress.Cards.Count;
        if ((uint)Stage >= rules.Decks.Stages.Count || !Enum.IsDefined(Phase) || (uint)Delay > (Phase == QuadMistPhase.Battle ? BattleSteps : 30) ||
            (uint)Tutorial > 3 || Tutorial == 1 && Phase != QuadMistPhase.Select || Tutorial > 1 && Phase != QuadMistPhase.Hand ||
            Selection == null || Board == null || Pieces == null || Red == null || Transferred == null || BlockOrder == null ||
            (uint)TransferIndex >= Math.Max(1, Transferred.Length) ||
            count != progress.CardCollection.Pieces.Count || Selection.Count > 5 || Selection.Any(i => (uint)i >= count) || Selection.Distinct().Count() != Selection.Count)
        {
            throw new InvalidDataException("Invalid Tetra Master selection.");
        }
        LostCard?.Validate(rules);
        if (ReturnedCopies == null || ReturnedCopies.Count > 0 && Transferred.Length != 0 ||
            ReturnedCopies.Any(i => (uint)i >= count || Selection.Contains(i)) || ReturnedCopies.Distinct().Count() != ReturnedCopies.Count)
        {
            throw new InvalidDataException("Invalid Tetra Master copy order.");
        }
        if (Choosing)
        {
            int copies = Copies(progress.CardCollection).Length;
            if ((uint)Cursor >= rules.Decks.Cards.Count || (uint)Offset >= Math.Max(1, copies) ||
                Phase == QuadMistPhase.ConfirmDiscard && copies == 0 || Discarding && count <= 100)
            {
                throw new InvalidDataException("Invalid Tetra Master collection cursor.");
            }
        }
        if (Phase is QuadMistPhase.Select or QuadMistPhase.Confirm or QuadMistPhase.Quit)
        {
            bool confirm = Phase == QuadMistPhase.Confirm;
            if (Board.Length != 0 || Pieces.Length != 0 || Red.Length != 0 || count < 5 || confirm != (Selection.Count == 5) ||
                Phase == QuadMistPhase.Quit && (Selection.Count != 0 || rules.TournamentStages.Contains(Stage)))
            {
                throw new InvalidDataException("Invalid Tetra Master hand.");
            }
            return;
        }

        if (Board.Length != 16 || Pieces.Length != 10 || Red.Length != 10 || Board.Any(i => i is < BlockB or > 9) ||
            Board.Count(i => i < Empty) > 6 || Board.Where(i => i >= 0).Distinct().Count() != Board.Count(i => i >= 0))
        {
            throw new InvalidDataException("Invalid Tetra Master board.");
        }
        foreach (QuadMistPiece piece in Pieces)
        {
            piece.Validate(rules);
        }
        int[] blue = Hand(true);
        int[] red = Hand(false);
        int placed = 10 - blue.Length - red.Length;
        bool moving = Phase is QuadMistPhase.Transfer or QuadMistPhase.ReturnPrize;
        bool transferred = moving || Phase == QuadMistPhase.Insufficient || Discarding || Phase == QuadMistPhase.Rematch && Result != QuadMistResult.Draw;
        bool finished = transferred || Phase is QuadMistPhase.ReturnHands or QuadMistPhase.Prize or QuadMistPhase.Score or QuadMistPhase.Rematch;
        int lost = transferred && Perfect && Result == QuadMistResult.Loss ? Transferred.Length : 0;
        int expected = !transferred ? 5 : lost > 0 ? 5 - lost : 0;
        if (Math.Abs(blue.Length - red.Length) > 1 || blue.Any(i => Red[i]) || red.Any(i => !Red[i]) ||
            Selection.Count != expected || Selection.Where((index, i) => Pieces[i + lost].Id != progress.Cards[index]).Any() ||
            finished && (placed != 10 || progress.CardCollection.Result != Result))
        {
            throw new InvalidDataException("Invalid Tetra Master ownership.");
        }
        if (transferred)
        {
            bool validCount = Perfect
                ? (Transferred.Length == 5 || moving && Transferred.Length == TransferIndex + 1) && Transferred.SequenceEqual(Prizes().Take(Transferred.Length))
                : Transferred.Length == 1;
            if (Result == QuadMistResult.Draw || !validCount ||
                Transferred.Except(Prizes()).Any() || Transferred.Distinct().Count() != Transferred.Length)
            {
                throw new InvalidDataException("Invalid Tetra Master prize.");
            }
        }
        else if (Transferred.Length != 0)
        {
            throw new InvalidDataException("Unexpected Tetra Master transfer.");
        }

        bool valid = Phase switch
        {
            QuadMistPhase.Blocks => placed == 0 && Delay <= FadeSteps + BlockSteps * BlockOrder.Length &&
                BlockOrder.Order().SequenceEqual(Enumerable.Range(0, Board.Length).Where(i => Board[i] < Empty)),
            QuadMistPhase.Coin => placed == 0,
            QuadMistPhase.Hand => PlayerTurn && blue.Length >= red.Length && blue.Contains(HandSlot),
            QuadMistPhase.Place => PlayerTurn && blue.Length >= red.Length && blue.Contains(HandSlot) && (uint)Cursor < 16,
            QuadMistPhase.Opponent => !PlayerTurn && red.Length >= blue.Length && red.Length != 0 &&
                (ThinkTicks == 0 && FakeSelections == 0 || ThinkTicks is >= 15 and <= 30 && (uint)FakeSelections <= 20 && Delay <= ThinkSteps),
            QuadMistPhase.Target => (PlayerTurn ? blue.Length <= red.Length : red.Length <= blue.Length) && (uint)Origin < 16 && Board[Origin] >= 0 &&
                PlayerTurn == (Board[Origin] < 5) && Red[Board[Origin]] != PlayerTurn && (uint)Cursor < 16 && Delay <= Steps(16) && DuelTargets().Length >= 2,
            QuadMistPhase.Battle => (PlayerTurn ? blue.Length <= red.Length : red.Length <= blue.Length) && ValidDuel(),
            QuadMistPhase.ReturnHands => Result != QuadMistResult.Draw && Delay <= ReturnSteps,
            QuadMistPhase.Transfer or QuadMistPhase.ReturnPrize => Delay <= MoveSteps,
            QuadMistPhase.Prize => Result == QuadMistResult.Win && !Perfect && Prizes().Contains(Cursor),
            QuadMistPhase.Insufficient => count < 5,
            QuadMistPhase.Rematch => count >= 5 && (!rules.TournamentStages.Contains(Stage) || Result == QuadMistResult.Draw),
            _ => true
        };
        if (!valid)
        {
            throw new InvalidDataException("Invalid Tetra Master action.");
        }
    }

    private bool ValidDuel()
    {
        if ((uint)Origin >= 16 || Board[Origin] < 0 || PlayerTurn != (Board[Origin] < 5))
        {
            return false;
        }
        if (Defender == -1)
        {
            return Red[Board[Origin]] != PlayerTurn;
        }
        if ((uint)Defender >= 16 || Defender == Origin || Board[Defender] < 0)
        {
            return false;
        }
        int direction = Array.IndexOf(Directions, (Defender % 4 - Origin % 4, Defender / 4 - Origin / 4));
        if (direction < 0 || (Pieces[Board[Origin]].Arrows & 1 << direction) == 0 || (Pieces[Board[Defender]].Arrows & 1 << (direction ^ 4)) == 0)
        {
            return false;
        }
        // A promotion can change the range, and older saves have no recorded starting values.
        return (uint)AttackStart <= byte.MaxValue && (uint)DefenseStart <= byte.MaxValue &&
            (AttackStart == 0 || AttackRoll < AttackStart) && (DefenseStart == 0 || DefenseRoll < DefenseStart) &&
            (uint)AttackRoll < byte.MaxValue && (uint)DefenseRoll < byte.MaxValue && Red[Board[Origin]] == Red[Board[Defender]] &&
            Red[Board[Origin]] == (PlayerTurn != (AttackRoll > DefenseRoll));
    }
}
