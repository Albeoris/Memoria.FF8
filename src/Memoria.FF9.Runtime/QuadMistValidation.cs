using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class QuadMistMatch
{
    internal void Validate(GameProgress progress, QuadMistRules rules)
    {
        int count = progress.Cards.Count;
        if ((uint)Stage >= rules.Decks.Stages.Count || !Enum.IsDefined(Phase) || (uint)Delay > (Phase == QuadMistPhase.Battle ? BattleSteps : 30) ||
            (uint)Tutorial > 3 || Tutorial == 1 && Phase != QuadMistPhase.Select || Tutorial > 1 && Phase != QuadMistPhase.Hand ||
            Selection == null || Board == null || Pieces == null || Red == null || Transferred == null ||
            (uint)TransferIndex >= Math.Max(1, Transferred.Length) ||
            count != progress.CardCollection.Pieces.Count || Selection.Count > 5 || Selection.Any(i => (uint)i >= count) || Selection.Distinct().Count() != Selection.Count)
        {
            throw new InvalidDataException("Invalid Tetra Master selection.");
        }
        LostCard?.Validate(rules);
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
        bool finished = Phase is QuadMistPhase.Prize or QuadMistPhase.Score or QuadMistPhase.Transfer or QuadMistPhase.Rematch or QuadMistPhase.Insufficient || Discarding;
        bool transferred = Phase is QuadMistPhase.Transfer or QuadMistPhase.Insufficient || Discarding || Phase == QuadMistPhase.Rematch && Result != QuadMistResult.Draw;
        if (Math.Abs(blue.Length - red.Length) > 1 || blue.Any(i => Red[i]) || red.Any(i => !Red[i]) ||
            Selection.Count != (transferred ? 0 : 5) || Selection.Where((index, i) => Pieces[i].Id != progress.Cards[index]).Any() ||
            finished && (placed != 10 || progress.CardCollection.Result != Result))
        {
            throw new InvalidDataException("Invalid Tetra Master ownership.");
        }
        if (transferred)
        {
            if (Result == QuadMistResult.Draw || Transferred.Length != (Perfect ? 5 : 1) ||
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
            QuadMistPhase.Coin => placed == 0,
            QuadMistPhase.Hand => PlayerTurn && blue.Length >= red.Length && blue.Contains(HandSlot),
            QuadMistPhase.Place => PlayerTurn && blue.Length >= red.Length && blue.Contains(HandSlot) && (uint)Cursor < 16,
            QuadMistPhase.Opponent => !PlayerTurn && red.Length >= blue.Length && red.Length != 0,
            QuadMistPhase.Target => (PlayerTurn ? blue.Length <= red.Length : red.Length <= blue.Length) && (uint)Origin < 16 && Board[Origin] >= 0 && PlayerTurn == (Board[Origin] < 5) && Targets(Origin, Pieces[Board[Origin]], PlayerTurn).Duels.Contains(Cursor),
            QuadMistPhase.Battle => (PlayerTurn ? blue.Length <= red.Length : red.Length <= blue.Length) && ValidDuel(),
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
        // A winning promotion can already have changed the attack type, so the current duel range need not match the recorded roll.
        return (uint)AttackStart <= byte.MaxValue && (uint)DefenseStart <= byte.MaxValue &&
            (uint)AttackRoll < byte.MaxValue && (uint)DefenseRoll < byte.MaxValue && Red[Board[Origin]] == Red[Board[Defender]] &&
            Red[Board[Origin]] == (PlayerTurn != (AttackRoll > DefenseRoll));
    }
}
