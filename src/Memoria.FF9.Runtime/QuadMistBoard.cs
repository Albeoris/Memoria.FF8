using System.Numerics;

namespace Memoria.FF9.Runtime;

public sealed partial class QuadMistMatch
{
    private static readonly (int X, int Y)[] Directions = [(0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1)];

    private (int Direct, int[] Duels) Targets(int cell, QuadMistPiece card, bool player)
    {
        int direct = 0;
        List<int> duels = [];
        for (int direction = 0; direction < Directions.Length; direction++)
        {
            if ((card.Arrows & 1 << direction) == 0)
            {
                continue;
            }
            int x = cell % 4 + Directions[direction].X;
            int y = cell / 4 + Directions[direction].Y;
            if ((uint)x >= 4 || (uint)y >= 4)
            {
                continue;
            }
            int neighbor = 4 * y + x;
            int target = Board[neighbor];
            if (target < 0 || Red[target] != player)
            {
                continue;
            }
            if ((Pieces[target].Arrows & 1 << (direction ^ 4)) != 0)
            {
                duels.Add(neighbor);
            }
            else
            {
                direct |= 1 << neighbor;
            }
        }
        return (direct, duels.ToArray());
    }

    private void Place(int card, int cell, GameplayRandom random)
    {
        Board[cell] = card;
        Origin = cell;
        if (!ContinueDuels(random))
        {
            Resolve(-1, random);
        }
    }

    private bool ContinueDuels(GameplayRandom random)
    {
        int[] duels = Targets(Origin, Pieces[Board[Origin]], PlayerTurn).Duels;
        if (duels.Length == 0)
        {
            return false;
        }
        if (PlayerTurn && duels.Length > 1)
        {
            Phase = QuadMistPhase.Target;
            Cursor = duels[0];
        }
        else
        {
            Resolve(duels[0], random);
        }
        return true;
    }

    private void Resolve(int target, GameplayRandom random)
    {
        int attacker = Board[Origin];
        Defender = target;
        Flipped = Targets(Origin, Pieces[attacker], PlayerTurn).Direct;
        Combo = 0;
        if (target >= 0)
        {
            int opponent = Board[target];
            var (attack, defense) = Pieces[attacker].Duel(Pieces[opponent]);
            AttackRoll = random.Range(attack);
            DefenseRoll = random.Range(defense);
            bool won = AttackRoll > DefenseRoll;
            int winner = won ? attacker : opponent;
            int lostCell = won ? target : Origin;
            Pieces[winner] = Pieces[winner].Promote(random);

            // A duel propagates one step from the loser, regardless of counter-arrows.
            var (direct, duels) = Targets(lostCell, Pieces[Board[lostCell]], !Red[winner]);
            Combo = direct;
            foreach (int cell in duels)
            {
                Combo |= 1 << cell;
            }
            Flipped = (won ? Flipped : 0) | 1 << lostCell | Combo;
        }
        for (int cell = 0; cell < Board.Length; cell++)
        {
            if ((Flipped & 1 << cell) != 0)
            {
                int card = Board[cell];
                Red[card] = !Red[card];
            }
        }
        Phase = QuadMistPhase.Battle;
        Delay = target >= 0 ? 26 : Flipped != 0 ? 14 : 6;
    }

    private (int Card, int Cell) OpponentMove(GameplayRandom random, int wisdom, IReadOnlyList<int> thresholds)
    {
        int lead = RedScore - BlueScore;
        int directWeight = lead > 0 ? 1 : lead < 0 ? 67 : 64;
        int battleWeight = lead > 0 ? 5 : 1;
        if (random.Range(100) > thresholds[wisdom])
        {
            directWeight = 0;
            battleWeight = 0;
        }
        List<(int Card, int Cell)> best = [];
        int maximum = int.MinValue;
        foreach (int card in Hand(false))
        {
            for (int cell = 0; cell < Board.Length; cell++)
            {
                if (Board[cell] != Empty)
                {
                    continue;
                }
                var (direct, duels) = Targets(cell, Pieces[card], false);
                int score = BitOperations.PopCount((uint)direct) * directWeight;
                if (duels.Length > 0)
                {
                    var (attack, defense) = Pieces[card].Duel(Pieces[Board[duels[0]]]);
                    int rating = attack * 100 / (attack + defense);
                    score = wisdom == 3 ? rating < 60 ? rating - 100 : 145 - rating : battleWeight * rating;
                }
                if (score > maximum)
                {
                    maximum = score;
                    best.Clear();
                }
                if (score == maximum)
                {
                    best.Add((card, cell));
                }
            }
        }
        return best[random.Range(best.Count)];
    }
}
