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
    Insufficient,
    Blocks,
    ReturnHands,
    ReturnPrize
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
    [System.Text.Json.Serialization.JsonInclude]
    private List<int> ReturnedCopies { get; set; } = [];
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
    public int TransferIndex { get; set; }
    public bool ShowHandName { get; set; }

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
        IEnumerable<int> slots = Enumerable.Range(0, stock.Pieces.Count);
        if (ReturnedCopies.Count != 0)
        {
            // Undo appends a copy to the picker without moving its slot in the owned collection.
            slots = slots.Except(ReturnedCopies).Concat(ReturnedCopies);
        }
        return slots.Where(i => stock.Pieces[i].Id == Cursor && !Selection.Contains(i)).ToArray();
    }

    public int[] Hand(bool player)
    {
        return Enumerable.Range(player ? 0 : 5, 5).Where(i => !Board.Contains(i)).ToArray();
    }

    public int[] Prizes()
    {
        return Enumerable.Range(Result == QuadMistResult.Win ? 5 : 0, 5).Where(i => Red[i] == (Result == QuadMistResult.Loss)).ToArray();
    }

    public bool Handle(int buttons, GameProgress progress, QuadMistRules rules, Action<FieldSound>? sound = null)
    {
        QuadMistCollection stock = progress.CardCollection;
        if (pointer is { } action)
        {
            pointer = null;
            if (buttons == 0 || action.Action != QuadMistPointerAction.Aim)
            {
                buttons = ApplyPointer(action, sound);
            }
        }
        MenuInput input = new(buttons);
        bool tournament = rules.TournamentStages.Contains(Stage);
        if (Tutorial != 0)
        {
            if (input.Confirm || input.Cancel)
            {
                Tutorial = 0;
                Play(sound, input.Cancel ? Cue.Cancel : Cue.Cursor);
            }
            return true;
        }
        if (Delay > 0)
        {
            int previousTick = DuelTick;
            Delay--;
            PlayAnimationSounds(sound, previousTick, input.Confirm);
            if (Phase == QuadMistPhase.Opponent && input.Confirm)
            {
                Play(sound, Cue.Warning);
            }
            if (Delay > 0 && (!input.Confirm || Phase is QuadMistPhase.Target or QuadMistPhase.Opponent))
            {
                return true;
            }
            if (Phase is QuadMistPhase.Target or QuadMistPhase.Transfer)
            {
                Delay = 0;
                return true;
            }
        }
        Delay = 0;
        if ((input.Vertical != 0 || input.Horizontal != 0) && Phase is QuadMistPhase.Confirm or QuadMistPhase.ConfirmDiscard or QuadMistPhase.Quit or QuadMistPhase.Rematch)
        {
            Yes = !Yes;
            Play(sound, Cue.Cursor);
        }
        switch (Phase)
        {
            case QuadMistPhase.Select:
            case QuadMistPhase.Discard:
                int id = QuadMistCollection.GridIndex(Grid(input, QuadMistCollection.GridIndex(Cursor), rules.Decks.Cards.Count, Columns));
                if (Cursor != id)
                {
                    Offset = 0;
                    Cursor = id;
                    Play(sound, Cue.Cursor);
                }
                int[] copies = Copies(stock);
                if (copies.Length > 1 && (buttons & 0xC00) != 0)
                {
                    Offset = (Offset + copies.Length + ((buttons & 0x800) != 0 ? 1 : -1)) % copies.Length;
                    Play(sound, Cue.Select);
                }
                if (input.Confirm && copies.Length != 0)
                {
                    Play(sound, Cue.Select);
                    if (Discarding)
                    {
                        Phase = QuadMistPhase.ConfirmDiscard;
                        Yes = false;
                    }
                    else
                    {
                        int selected = copies[Offset];
                        ReturnedCopies.Remove(selected);
                        Selection.Add(selected);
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
                    Play(sound, Selection.Count == 0 && tournament ? Cue.Warning : Cue.Deselect);
                    if (Selection.Count != 0)
                    {
                        Unselect(Selection.Count - 1);
                    }
                    else if (!tournament)
                    {
                        Phase = QuadMistPhase.Quit;
                        Yes = false;
                    }
                }
                else if (input.Confirm || input.Cancel)
                {
                    Play(sound, Cue.Warning);
                }
                break;
            case QuadMistPhase.Confirm:
                if (input.Cancel || input.Confirm && !Yes)
                {
                    Play(sound, Cue.Cancel);
                    Unselect(4);
                    Offset = 0;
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
                    Play(sound, Cue.Cursor);
                    return false;
                }
                if (input.Cancel || input.Confirm)
                {
                    Play(sound, Cue.Cancel);
                    Phase = QuadMistPhase.Select;
                }
                break;
            case QuadMistPhase.Blocks:
                StartCoin(sound);
                break;
            case QuadMistPhase.Coin:
                BeginTurn(stock);
                break;
            case QuadMistPhase.Hand:
                if ((buttons & 0x800) != 0)
                {
                    ShowHandName = !ShowHandName;
                    Play(sound, Cue.Cursor);
                }
                int[] hand = Hand(true);
                HandSlot = MoveInHand(hand, HandSlot, input, sound);
                if (input.Confirm)
                {
                    Play(sound, Cue.Cursor);
                    Phase = QuadMistPhase.Place;
                    if ((uint)Cursor >= Board.Length)
                    {
                        Cursor = 0;
                    }
                }
                break;
            case QuadMistPhase.Place:
                MoveBoardCursor(input, sound);
                if (input.Cancel)
                {
                    Play(sound, Cue.Cancel);
                    Phase = QuadMistPhase.Hand;
                }
                else if (input.Confirm && Board[Cursor] == Empty)
                {
                    Place(HandSlot, Cursor, stock.Random);
                    PlayPlacement(sound);
                }
                else if (input.Confirm)
                {
                    Play(sound, Cue.Warning);
                }
                break;
            case QuadMistPhase.Opponent:
                var move = OpponentMove(stock.Random, rules.Decks.Stages[Stage].Wisdom, rules.WisdomThresholds);
                Place(move.Card, move.Cell, stock.Random);
                PlayPlacement(sound);
                break;
            case QuadMistPhase.Target:
                MoveBoardCursor(input, sound);
                if (input.Confirm && DuelTargets().Contains(Cursor))
                {
                    Play(sound, Cue.CardMove);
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
                    Play(sound, Cue.CardMove);
                    if (Result == QuadMistResult.Draw)
                    {
                        Phase = QuadMistPhase.Rematch;
                        Yes = tournament;
                    }
                    else
                    {
                        Phase = QuadMistPhase.ReturnHands;
                        Delay = ReturnSteps;
                    }
                }
                break;
            case QuadMistPhase.ReturnHands:
                int[] prizes = Prizes();
                Cursor = prizes[0];
                if (Perfect || Result == QuadMistResult.Loss || prizes.Length == 1)
                {
                    Transfer(progress, rules, Cursor, sound);
                }
                else
                {
                    Play(sound, Cue.Cursor);
                    Phase = QuadMistPhase.Prize;
                }
                break;
            case QuadMistPhase.Prize:
                Cursor = MoveInHand(Prizes(), Cursor, input, sound);
                if (input.Confirm)
                {
                    Play(sound, Cue.CardMove);
                    Transfer(progress, rules, Cursor, sound);
                }
                break;
            case QuadMistPhase.Transfer:
                if (input.Confirm)
                {
                    Play(sound, Cue.CardMove);
                    Phase = QuadMistPhase.ReturnPrize;
                    Delay = MoveSteps;
                }
                break;
            case QuadMistPhase.ReturnPrize:
                if (Perfect && TransferIndex < 4)
                {
                    TransferIndex++;
                    Transfer(progress, rules, Prizes()[TransferIndex], sound);
                }
                else if (stock.Pieces.Count > 100)
                {
                    Cursor = progress.Cards.Min();
                    Offset = 0;
                    Phase = QuadMistPhase.Discard;
                }
                else
                {
                    return OfferRematch(stock, tournament, sound);
                }
                break;
            case QuadMistPhase.ConfirmDiscard:
                if (input.Cancel || input.Confirm && !Yes)
                {
                    Play(sound, Cue.Cancel);
                    Phase = QuadMistPhase.Discard;
                }
                else if (input.Confirm)
                {
                    Play(sound, Cue.Deselect);
                    progress.RemoveCardAt(Copies(stock)[Offset]);
                    if (stock.Pieces.Count <= 100)
                    {
                        return OfferRematch(stock, tournament, sound);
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
                    Play(sound, Cue.Cancel);
                    return false;
                }
                if (input.Confirm)
                {
                    Play(sound, Cue.Cursor);
                    Board = [];
                    Red = [];
                    Pieces = [];
                    Selection.Clear();
                    Transferred = [];
                    TransferIndex = 0;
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

    private static int MoveInHand(int[] choices, int current, MenuInput input, Action<FieldSound>? sound)
    {
        int next = choices[Math.Clamp(Array.IndexOf(choices, current) + input.Vertical, 0, choices.Length - 1)];
        if (next != current)
        {
            Play(sound, Cue.Cursor);
        }
        return next;
    }

    private static int Grid(MenuInput input, int cursor, int count, int columns)
    {
        int rows = (count + columns - 1) / columns;
        int y = Math.Clamp(cursor / columns + input.Vertical, 0, rows - 1);
        int width = Math.Min(columns, count - y * columns);
        return y * columns + Math.Clamp(cursor % columns + input.Horizontal, 0, width - 1);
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
        BlockOrder = new int[blocks];
        for (int i = 0; i < blocks; i++)
        {
            int cell;
            do
            {
                cell = random.Range(16);
            } while (Board[cell] != Empty);
            Board[cell] = random.Range(2) == 0 ? BlockA : BlockB;
            BlockOrder[i] = cell;
        }
        Cursor = 0;
        HandSlot = 0;
        ShowHandName = false;
        PlayerTurn = random.Range(2) == 0;
        Phase = QuadMistPhase.Blocks;
        Delay = FadeSteps + blocks * BlockSteps;
    }

    private void StartCoin(Action<FieldSound>? sound)
    {
        BlockOrder = [];
        Phase = QuadMistPhase.Coin;
        Delay = CoinDelay;
        Play(sound, Cue.Coin);
    }

    private void BeginTurn(QuadMistCollection stock)
    {
        Flipped = Combo = 0;
        Defender = -1;
        if (PlayerTurn)
        {
            int[] hand = Hand(true);
            int selected = HandSlot < 5 ? HandSlot : 0;
            HandSlot = hand.FirstOrDefault(slot => slot >= selected, hand[^1]);
            if (hand.Length >= 4 && Novice(stock))
            {
                Tutorial = 7 - hand.Length;
            }
        }
        Phase = PlayerTurn ? QuadMistPhase.Hand : QuadMistPhase.Opponent;
        if (!PlayerTurn)
        {
            ThinkTicks = 15 + stock.Random.Range(16);
            FakeSelections = Math.Max(0, stock.Random.Range(23) - 2);
            Delay = ThinkSteps;
        }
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
                ReturnedCopies.Clear();
                for (int i = 0; i < Selection.Count; i++)
                {
                    stock.Pieces[Selection[i]] = Pieces[i];
                }
                break;
        }
        Phase = QuadMistPhase.Score;
        Delay = FadeSteps;
    }

    private void Transfer(GameProgress progress, QuadMistRules rules, int prize, Action<FieldSound>? sound)
    {
        QuadMistCollection stock = progress.CardCollection;
        if (TransferIndex == 0)
        {
            for (int i = 0; i < 5; i++)
            {
                QuadMistPiece piece = Pieces[i];
                if (Result == QuadMistResult.Win && !Perfect)
                {
                    piece = piece.Improve(rules.Decks.Cards[piece.Id], stock.Random);
                }
                Pieces[i] = piece;
            }
            // A decisive match saves the hand first, followed by the remaining selection list.
            // A draw keeps the original collection slots instead.
            IEnumerable<int> reserve = Enumerable.Range(0, stock.Pieces.Count).Except(Selection).Except(ReturnedCopies).OrderBy(i => stock.Pieces[i].Id).Concat(ReturnedCopies);
            stock.Pieces = [..Pieces.Take(5), ..reserve.Select(i => stock.Pieces[i])];
            progress.Cards = stock.Pieces.Select(piece => (int)piece.Id).ToList();
            Selection = [0, 1, 2, 3, 4];
            ReturnedCopies.Clear();
        }
        // Earlier saves can have all five prizes booked while still displaying the first one.
        if (TransferIndex == Transferred.Length)
        {
            if (Result == QuadMistResult.Win)
            {
                if (Pieces[prize] == LostCard)
                {
                    LostCard = null;
                }
                progress.Cards.Insert(5 + TransferIndex, Pieces[prize].Id);
                stock.Pieces.Insert(5 + TransferIndex, Pieces[prize]);
                Selection.Clear();
            }
            else
            {
                LostCard = Pieces[prize];
                int index = Selection[Perfect ? 0 : prize];
                progress.RemoveCardAt(index);
                if (Perfect)
                {
                    Selection.RemoveAt(0);
                    for (int i = 0; i < Selection.Count; i++)
                    {
                        if (Selection[i] > index)
                        {
                            Selection[i]--;
                        }
                    }
                }
                else
                {
                    Selection.Clear();
                }
            }
            Transferred = [.. Transferred, prize];
        }
        Phase = QuadMistPhase.Transfer;
        Delay = MoveSteps;
        Play(sound, Cue.CardGet);
    }

    private bool OfferRematch(QuadMistCollection stock, bool tournament, Action<FieldSound>? sound)
    {
        Phase = stock.Pieces.Count < 5 ? QuadMistPhase.Insufficient : QuadMistPhase.Rematch;
        if (!tournament && Phase == QuadMistPhase.Insufficient)
        {
            Play(sound, Cue.Warning);
        }
        Yes = false;
        return !tournament;
    }
}
