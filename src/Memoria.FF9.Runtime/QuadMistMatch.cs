using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public enum QuadMistPhase
{
    Select,
    Confirm,
    Quit,
    Coin,
    Hand,
    Place,
    Opponent,
    Target,
    Battle,
    Score,
    Prize,
    Transfer,
    Discard,
    ConfirmDiscard,
    Rematch,
    Insufficient
}

/// <summary>Board slots reference the ten dealt pieces. Ownership can change without changing the piece or its original hand.</summary>
public sealed partial class QuadMistMatch
{
    public const int Columns = 10;
    public const int Empty = -1;
    public const int BlockA = -2;
    public const int BlockB = -3;
    public int Stage { get; set; }
    public int Tutorial { get; set; }
    public QuadMistPhase Phase { get; set; }
    public List<int> Selection { get; set; } = [];
    public QuadMistPiece[] Pieces { get; set; } = [];
    public int[] Board { get; set; } = [];
    public bool[] Red { get; set; } = [];
    public int Cursor { get; set; }
    public int Offset { get; set; }
    public int HandSlot { get; set; }
    public bool PlayerTurn { get; set; }
    public bool Yes { get; set; }
    public int Delay { get; set; }
    public int Origin { get; set; }
    public int Defender { get; set; } = -1;
    public int AttackRoll { get; set; }
    public int DefenseRoll { get; set; }
    public int Flipped { get; set; }
    public int Combo { get; set; }
    public QuadMistPiece? LostCard { get; set; }
    public int[] Transferred { get; set; } = [];

    public bool Discarding => Phase is QuadMistPhase.Discard or QuadMistPhase.ConfirmDiscard;
    public bool Choosing => Phase is QuadMistPhase.Select or QuadMistPhase.Confirm or QuadMistPhase.Quit || Discarding;
    public int BlueScore => Board.Count(i => i >= 0 && !Red[i]);
    public int RedScore => Board.Count(i => i >= 0 && Red[i]);
    public bool Perfect => BlueScore == 10 || RedScore == 10;
    public QuadMistResult Result => BlueScore > RedScore ? QuadMistResult.Win : BlueScore < RedScore ? QuadMistResult.Loss : QuadMistResult.Draw;

    public static QuadMistMatch Open(GameProgress progress, QuadMistRules rules, int stage)
    {
        if ((uint)stage >= rules.Decks.Stages.Count)
        {
            throw new InvalidDataException($"Unknown Tetra Master opponent {stage}.");
        }
        QuadMistCollection stock = progress.CardCollection;
        stock.Prepare(progress.Cards, rules);
        stock.Result = QuadMistResult.Loss;
        return new QuadMistMatch { Stage = stage, Cursor = progress.Cards.Min(), Tutorial = Novice(stock) ? 1 : 0 };
    }

    private static bool Novice(QuadMistCollection stock) => stock.Wins == 0 && stock.Losses == 0 && stock.Draws == 0;

    public int[] Copies(QuadMistCollection stock)
    {
        return Enumerable.Range(0, stock.Pieces.Count).Where(i => stock.Pieces[i].Id == Cursor && !Selection.Contains(i)).ToArray();
    }

    public int[] Hand(bool player)
    {
        return Enumerable.Range(player ? 0 : 5, 5).Where(i => !Board.Contains(i)).ToArray();
    }

    public int[] Prizes()
    {
        return Enumerable.Range(Result == QuadMistResult.Win ? 5 : 0, 5).Where(i => Red[i] == (Result == QuadMistResult.Loss)).ToArray();
    }

    public bool Handle(int buttons, GameProgress progress, QuadMistRules rules)
    {
        MenuInput input = new(buttons);
        QuadMistCollection stock = progress.CardCollection;
        bool tournament = rules.TournamentStages.Contains(Stage);
        if (Tutorial != 0)
        {
            if (input.Confirm || input.Cancel)
            {
                Tutorial = 0;
            }
            return true;
        }
        if (Delay > 0 && --Delay > 0 && !input.Confirm)
        {
            return true;
        }
        Delay = 0;
        if ((input.Vertical != 0 || input.Horizontal != 0) && Phase is QuadMistPhase.Confirm or QuadMistPhase.ConfirmDiscard or QuadMistPhase.Quit or QuadMistPhase.Rematch)
        {
            Yes = !Yes;
        }
        switch (Phase)
        {
            case QuadMistPhase.Select:
            case QuadMistPhase.Discard:
                int id = Grid(input, Cursor, rules.Decks.Cards.Count, Columns);
                if (Cursor != id)
                {
                    Offset = 0;
                    Cursor = id;
                }
                int[] copies = Copies(stock);
                if (copies.Length != 0 && (buttons & 0xC00) != 0)
                {
                    Offset = (Offset + copies.Length + ((buttons & 0x800) != 0 ? 1 : -1)) % copies.Length;
                }
                if (input.Confirm && copies.Length != 0)
                {
                    if (Discarding)
                    {
                        Phase = QuadMistPhase.ConfirmDiscard;
                        Yes = false;
                    }
                    else
                    {
                        Selection.Add(copies[Offset]);
                        Offset = 0;
                        if (Selection.Count == 5)
                        {
                            Phase = QuadMistPhase.Confirm;
                            Yes = true;
                        }
                    }
                }
                else if (input.Cancel && !Discarding)
                {
                    if (Selection.Count != 0)
                    {
                        Cursor = progress.Cards[Selection[^1]];
                        Offset = 0;
                        Selection.RemoveAt(Selection.Count - 1);
                    }
                    else if (!tournament)
                    {
                        Phase = QuadMistPhase.Quit;
                        Yes = false;
                    }
                }
                break;
            case QuadMistPhase.Confirm:
                if (input.Cancel || input.Confirm && !Yes)
                {
                    Selection.RemoveAt(4);
                    Phase = QuadMistPhase.Select;
                }
                else if (input.Confirm)
                {
                    Start(stock, rules);
                }
                break;
            case QuadMistPhase.Quit:
                if (input.Confirm && Yes)
                {
                    return false;
                }
                if (input.Cancel || input.Confirm)
                {
                    Phase = QuadMistPhase.Select;
                }
                break;
            case QuadMistPhase.Coin:
                BeginTurn(stock);
                break;
            case QuadMistPhase.Hand:
                int[] hand = Hand(true);
                HandSlot = Cycle(hand, HandSlot, input);
                if (input.Confirm)
                {
                    Phase = QuadMistPhase.Place;
                    Cursor = Array.IndexOf(Board, Empty);
                }
                break;
            case QuadMistPhase.Place:
                Cursor = Grid(input, Cursor, 16, 4);
                if (input.Cancel)
                {
                    Phase = QuadMistPhase.Hand;
                }
                else if (input.Confirm && Board[Cursor] == Empty)
                {
                    Place(HandSlot, Cursor, stock.Random);
                }
                break;
            case QuadMistPhase.Opponent:
                var move = OpponentMove(stock.Random, rules.Decks.Stages[Stage].Wisdom, rules.WisdomThresholds);
                Place(move.Card, move.Cell, stock.Random);
                break;
            case QuadMistPhase.Target:
                Cursor = Cycle(Targets(Origin, Pieces[Board[Origin]], PlayerTurn).Duels, Cursor, input);
                if (input.Confirm)
                {
                    Resolve(Cursor, stock.Random);
                }
                break;
            case QuadMistPhase.Battle:
                if (Defender >= 0 && AttackRoll > DefenseRoll && ContinueDuels(stock.Random))
                {
                    break;
                }
                if (BlueScore + RedScore == 10)
                {
                    Finish(stock);
                }
                else
                {
                    PlayerTurn = !PlayerTurn;
                    BeginTurn(stock);
                }
                break;
            case QuadMistPhase.Score:
                if (input.Confirm)
                {
                    if (Result == QuadMistResult.Draw)
                    {
                        Phase = QuadMistPhase.Rematch;
                        Yes = tournament;
                    }
                    else if (Perfect || Result == QuadMistResult.Loss || Prizes().Length == 1)
                    {
                        int[] prizes = Prizes();
                        Transfer(progress, rules, Perfect ? prizes : [prizes[0]]);
                    }
                    else
                    {
                        Phase = QuadMistPhase.Prize;
                        Cursor = Prizes()[0];
                    }
                }
                break;
            case QuadMistPhase.Prize:
                Cursor = Cycle(Prizes(), Cursor, input);
                if (input.Confirm)
                {
                    Transfer(progress, rules, [Cursor]);
                }
                break;
            case QuadMistPhase.Transfer:
                if (input.Confirm)
                {
                    if (stock.Pieces.Count > 100)
                    {
                        Cursor = progress.Cards.Min();
                        Offset = 0;
                        Phase = QuadMistPhase.Discard;
                    }
                    else
                    {
                        return OfferRematch(stock, tournament);
                    }
                }
                break;
            case QuadMistPhase.ConfirmDiscard:
                if (input.Cancel || input.Confirm && !Yes)
                {
                    Phase = QuadMistPhase.Discard;
                }
                else if (input.Confirm)
                {
                    progress.RemoveCardAt(Copies(stock)[Offset]);
                    if (stock.Pieces.Count <= 100)
                    {
                        return OfferRematch(stock, tournament);
                    }
                    Offset = 0;
                    Phase = QuadMistPhase.Discard;
                }
                break;
            case QuadMistPhase.Insufficient:
                return !input.Confirm && !input.Cancel;
            case QuadMistPhase.Rematch:
                if (!tournament && (input.Cancel || input.Confirm && !Yes))
                {
                    return false;
                }
                if (input.Confirm)
                {
                    Board = [];
                    Red = [];
                    Pieces = [];
                    Selection.Clear();
                    Transferred = [];
                    stock.Result = QuadMistResult.Loss;
                    Cursor = progress.Cards.Min();
                    Offset = 0;
                    Phase = QuadMistPhase.Select;
                }
                break;
            default:
                throw new InvalidDataException($"Unsupported Tetra Master phase {Phase}.");
        }
        return true;
    }

    private static int Cycle(int[] choices, int current, MenuInput input)
    {
        int step = input.Vertical != 0 ? input.Vertical : input.Horizontal;
        return choices[(Array.IndexOf(choices, current) + choices.Length + step) % choices.Length];
    }

    private static int Grid(MenuInput input, int cursor, int count, int columns)
    {
        int rows = (count + columns - 1) / columns;
        int y = (cursor / columns + input.Vertical + rows) % rows;
        int width = Math.Min(columns, count - y * columns);
        return y * columns + (Math.Min(cursor % columns, width - 1) + input.Horizontal + width) % width;
    }

    private void Start(QuadMistCollection stock, QuadMistRules rules)
    {
        GameplayRandom random = stock.Random;
        int roll = random.Range(100);
        int blocks = roll switch
        {
            < 3 => 0,
            < 7 => 1,
            < 12 => 2,
            < 17 => 3,
            < 27 => 4,
            < 97 => 5,
            _ => 6
        };
        Pieces = new QuadMistPiece[10];
        Red = new bool[10];
        for (int i = 0; i < 5; i++)
        {
            Pieces[i] = stock.Pieces[Selection[i]];
            int id = rules.OpponentCard(Stage, (byte)random.Byte());
            Pieces[i + 5] = QuadMistPiece.Deal(rules, id, random);
            Red[i + 5] = true;
        }
        if (LostCard is { } lost)
        {
            Pieces[5 + random.Range(4)] = lost;
        }
        Board = Enumerable.Repeat(Empty, 16).ToArray();
        for (int i = 0; i < blocks; i++)
        {
            int cell;
            do
            {
                cell = random.Range(16);
            } while (Board[cell] != Empty);
            Board[cell] = random.Range(2) == 0 ? BlockA : BlockB;
        }
        PlayerTurn = random.Range(2) == 0;
        Phase = QuadMistPhase.Coin;
        Delay = 30;
    }

    private void BeginTurn(QuadMistCollection stock)
    {
        Flipped = Combo = 0;
        Defender = -1;
        int[] hand = Hand(PlayerTurn);
        HandSlot = hand[0];
        if (PlayerTurn && hand.Length >= 4 && Novice(stock))
        {
            Tutorial = 7 - hand.Length;
        }
        Phase = PlayerTurn ? QuadMistPhase.Hand : QuadMistPhase.Opponent;
        Delay = PlayerTurn ? 0 : 16;
    }

    private void Finish(QuadMistCollection stock)
    {
        stock.Result = Result;
        switch (Result)
        {
            case QuadMistResult.Win:
                stock.Wins++;
                break;
            case QuadMistResult.Loss:
                stock.Losses++;
                break;
            case QuadMistResult.Draw:
                stock.Draws++;
                break;
        }
        Phase = QuadMistPhase.Score;
    }

    private void Transfer(GameProgress progress, QuadMistRules rules, int[] prizes)
    {
        QuadMistCollection stock = progress.CardCollection;
        for (int i = 0; i < 5; i++)
        {
            QuadMistPiece piece = Pieces[i];
            if (Result == QuadMistResult.Win)
            {
                piece = piece.Improve(rules.Decks.Cards[piece.Id], stock.Random);
            }
            stock.Pieces[Selection[i]] = piece;
        }
        if (Result == QuadMistResult.Win)
        {
            foreach (int i in prizes)
            {
                if (Pieces[i] == LostCard)
                {
                    LostCard = null;
                }
                progress.Cards.Add(Pieces[i].Id);
                stock.Pieces.Add(Pieces[i]);
            }
        }
        else
        {
            LostCard = Pieces[prizes[^1]];
            foreach (int index in prizes.Select(i => Selection[i]).OrderDescending())
            {
                progress.RemoveCardAt(index);
            }
        }
        Transferred = prizes;
        Selection.Clear();
        Phase = QuadMistPhase.Transfer;
    }

    private bool OfferRematch(QuadMistCollection stock, bool tournament)
    {
        Phase = stock.Pieces.Count < 5 ? QuadMistPhase.Insufficient : QuadMistPhase.Rematch;
        Yes = false;
        return !tournament;
    }
}
