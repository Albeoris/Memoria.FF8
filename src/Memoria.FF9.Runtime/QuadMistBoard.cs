using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF9.Runtime;

public sealed partial class QuadMistMatch
{
    // Card effects run at 90 ticks per second. Advance from the saved simulation delay,
    // so skipped presentation frames and restored games use the same rolls.
    public const int TicksPerStep = 90 / Ff9Session.FieldTicksPerSecond;
    public const int ImpactTick = 35;
    public const int FlashTick = 120;
    public const int ComboTick = 150;
    public const int CountdownStart = ImpactTick + 32;
    public const int CountdownEnd = ImpactTick + 55;
    public const int NumbersEnd = CountdownEnd + 45;
    public int AttackStart { get; set; }
    public int DefenseStart { get; set; }

    [JsonIgnore]
    public int Loser => Defender < 0 ? -1 : AttackRoll > DefenseRoll ? Defender : Origin;

    [JsonIgnore]
    public int DirectFlips => Defender < 0 ? Flipped : Flipped & ~Combo & ~(1 << Loser);

    [JsonIgnore]
    public int DirectTick => Defender < 0 ? 0 : Combo != 0 ? ComboTick + 30 : FlashTick + 12;

    private int BattleSteps => Defender < 0 ? Flipped != 0 ? 14 : 6 : Math.Max(NumbersEnd, DirectTick + (DirectFlips == 0 ? 0 : 28) + TicksPerStep - 1) / TicksPerStep;

    [JsonIgnore]
    public int DuelTick => (BattleSteps - Delay) * TicksPerStep;

    public int CardPoints(bool attacker)
    {
        int start = attacker ? AttackStart : DefenseStart;
        int roll = attacker ? AttackRoll : DefenseRoll;
        if (start == 0)
        {
            // Saves made before the starting values were recorded already contain the outcome.
            return roll;
        }
        int tick = Math.Clamp(DuelTick, CountdownStart, CountdownEnd) - CountdownStart;
        return start - (start - roll) * tick / (CountdownEnd - CountdownStart);
    }

    public int FlipTick(int cell)
    {
        if (cell == Loser)
        {
            return FlashTick;
        }
        return (Combo & 1 << cell) != 0 ? ComboTick : DirectTick;
    }

    public bool DisplayRed(int cell)
    {
        bool pending = Phase == QuadMistPhase.Battle && (Flipped & 1 << cell) != 0 && DuelTick < FlipTick(cell) + 9;
        return Red[Board[cell]] != pending;
    }

    public int[] DuelTargets()
    {
        return Targets(Origin, Pieces[Board[Origin]], PlayerTurn).Duels;
    }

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
        if (!ContinueDuels(random, initial: true))
        {
            Resolve(-1, random);
        }
    }

    private bool ContinueDuels(GameplayRandom random, bool initial = false)
    {
        int[] duels = Targets(Origin, Pieces[Board[Origin]], PlayerTurn).Duels;
        if (duels.Length == 0)
        {
            return false;
        }
        if ((PlayerTurn || !initial) && duels.Length > 1)
        {
            Phase = QuadMistPhase.Target;
            Delay = Steps(16);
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
            AttackStart = attack;
            DefenseStart = defense;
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
        Delay = BattleSteps;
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
        List<(int Card, int Cell, int Score)> placements = [];
        int maximum = int.MinValue;
        int tied = 0;
        foreach (int card in Hand(false))
        {
            for (int index = 0; index < Board.Length; index++)
            {
                // The AI visits columns first, including its second pass over tied scores.
                int cell = index % 4 * 4 + index / 4;
                if (Board[cell] != Empty)
                {
                    continue;
                }
                var (direct, duels) = Targets(cell, Pieces[card], false);
                int score = BitOperations.PopCount((uint)direct) * directWeight;
                if (duels.Length > 0)
                {
                    var (attack, defense) = Pieces[card].Duel(Pieces[Board[duels[0]]]);
                    // The evaluation uses the initial values but rolls both sides of each potential battle.
                    random.Range(attack);
                    random.Range(defense);
                    int rating = attack * 100 / (attack + defense);
                    score = wisdom == 3 ? rating < 60 ? rating - 100 : 145 - rating : battleWeight * rating;
                }
                if (score > maximum)
                {
                    maximum = score;
                    tied = 0;
                }
                if (score == maximum)
                {
                    tied++;
                }
                placements.Add((card, cell, score));
            }
        }
        (int Card, int Cell, int Score) best = placements[0];
        foreach (var placement in placements.Skip(1))
        {
            if (placement.Score > best.Score || placement.Score == best.Score && random.Range(1000) < 1000 / tied)
            {
                best = placement;
            }
        }
        return (best.Card, best.Cell);
    }
}
