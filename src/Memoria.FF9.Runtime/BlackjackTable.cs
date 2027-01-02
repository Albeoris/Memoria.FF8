namespace Memoria.FF9.Runtime;

public enum BlackjackPhase
{
    Shuffling,
    Wager,
    Dealing,
    Player,
    Bust,
    Result,
    Leaving,
    Finished
}

public enum BlackjackMove
{
    Stand,
    Hit,
    Double,
    Split
}

public sealed class BlackjackHand
{
    private readonly List<int> cards = [];
    private bool ace;

    public IReadOnlyList<int> Cards => cards;
    public int Minimum { get; private set; }
    public int Total => ace && Minimum <= 11 ? Minimum + 10 : Minimum;
    public bool Doubled { get; internal set; }

    internal void Add(int card)
    {
        cards.Add(card);
        int rank = card / 4;
        ace |= rank == 12;
        Minimum += rank == 12 ? 1 : Math.Min(10, rank + 2);
    }
}

/// <summary>One shoe at the ending table. Neither chips nor shuffling use the campaign state.</summary>
public sealed class BlackjackTable
{
    public const int InitialChips = 1000;
    public const int DealTicks = 30;
    public const int ResultTicks = 148;
    private const int MinimumBet = 10;
    private readonly int[] shoe;
    private int index;
    private bool splitAces;

    public BlackjackPhase Phase { get; private set; }
    public int TicksLeft { get; private set; }
    public long Chips { get; private set; }
    public long Wager { get; private set; } = MinimumBet;
    public BlackjackHand Dealer { get; private set; } = new();
    public BlackjackHand Player { get; private set; } = new();
    public BlackjackHand? Split { get; private set; }
    public BlackjackHand Active { get; private set; }
    public BlackjackHand? Receiving { get; private set; }
    public bool Revealed { get; private set; }
    public bool Opening { get; private set; }
    public int Outcome { get; private set; }
    public int? ShuffleCard => Phase == BlackjackPhase.Shuffling ? shoe[(78 - TicksLeft) * 4] : null;
    public bool CanDouble => Phase == BlackjackPhase.Player && Active.Cards.Count == 2 && Chips >= Wager * 2;
    public bool CanSplit => CanDouble && Split == null && Active.Cards[0] / 4 == Active.Cards[1] / 4;

    public BlackjackTable(long chips = InitialChips) : this(chips, Shuffle())
    {
    }

    internal BlackjackTable(long chips, int[] shoe)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(chips, MinimumBet);
        if (shoe.Length != 6 * 52 || shoe.Any(card => (uint)card >= 52))
        {
            throw new ArgumentException("Expected six decks of playing cards.", nameof(shoe));
        }
        this.shoe = shoe;
        Chips = chips;
        Active = Player;
        Wait(BlackjackPhase.Shuffling, 78);
    }

    private static int[] Shuffle()
    {
        Random random = new();
        int[] cards = Enumerable.Range(0, 6 * 52).Select(i => i % 52).ToArray();
        for (int pass = 0; pass < 5; pass++)
        {
            for (int i = 0; i < cards.Length; i++)
            {
                int next = i + random.Next(1, 10000) * 2 % (cards.Length - i);
                (cards[i], cards[next]) = (cards[next], cards[i]);
            }
        }
        return cards;
    }

    public void AdjustWager(int direction)
    {
        if (Phase == BlackjackPhase.Wager)
        {
            Wager = Math.Clamp(Wager + MinimumBet * Math.Sign(direction), MinimumBet, Math.Min(Chips, 1000));
        }
    }

    public void Deal()
    {
        if (Phase == BlackjackPhase.Wager)
        {
            Opening = true;
            Draw(Player);
        }
    }

    public void Play(BlackjackMove move)
    {
        if (Phase != BlackjackPhase.Player)
        {
            return;
        }
        switch (move)
        {
            case BlackjackMove.Stand:
                EndTurn();
                break;
            case BlackjackMove.Hit:
                Draw(Active);
                break;
            case BlackjackMove.Double when CanDouble:
                Active.Doubled = true;
                Draw(Active);
                break;
            case BlackjackMove.Split when CanSplit:
                Split = new BlackjackHand();
                Split.Add(Player.Cards[1]);
                splitAces = Split.Minimum == 1;
                Player = new BlackjackHand();
                Player.Add(Active.Cards[0]);
                Active = Player;
                Draw(Player);
                break;
        }
    }

    public void Tick()
    {
        if (TicksLeft == 0 || --TicksLeft > 0)
        {
            return;
        }
        switch (Phase)
        {
            case BlackjackPhase.Shuffling:
                Phase = BlackjackPhase.Wager;
                break;
            case BlackjackPhase.Dealing:
                BlackjackHand hand = Receiving!;
                Receiving = null;
                hand.Add(shoe[index++]);
                AfterDraw(hand);
                break;
            case BlackjackPhase.Bust:
                EndTurn();
                break;
            case BlackjackPhase.Result:
                if (Split != null && Active == Player)
                {
                    Active = Split;
                    Settle();
                }
                else if (index >= 249)
                {
                    Wait(BlackjackPhase.Leaving, 60);
                }
                else
                {
                    Dealer = new BlackjackHand();
                    Active = Player = new BlackjackHand();
                    Split = null;
                    splitAces = Revealed = false;
                    Wager = Math.Min(Wager, Chips);
                    Phase = BlackjackPhase.Wager;
                }
                break;
            case BlackjackPhase.Leaving:
                Phase = BlackjackPhase.Finished;
                break;
        }
    }

    private void Wait(BlackjackPhase phase, int ticks)
    {
        Phase = phase;
        TicksLeft = ticks;
    }

    private void Draw(BlackjackHand hand)
    {
        Receiving = hand;
        Wait(BlackjackPhase.Dealing, DealTicks);
    }

    private void AfterDraw(BlackjackHand hand)
    {
        if (Opening)
        {
            if (Dealer.Cards.Count < 2)
            {
                Draw(hand == Dealer ? Player : Dealer);
                return;
            }
            Opening = false;
            if (Dealer.Total == 21 || Player.Total == 21)
            {
                Settle();
                return;
            }
        }
        else if (hand.Total > 21)
        {
            Wait(BlackjackPhase.Bust, 10);
            return;
        }
        else if (hand == Dealer || Active.Total == 21 || Active.Doubled || splitAces)
        {
            EndTurn();
            return;
        }
        Phase = BlackjackPhase.Player;
    }

    private void EndTurn()
    {
        if (Split != null && Active == Player)
        {
            Active = Split;
            Draw(Split);
            return;
        }

        Revealed = true;
        // A bust of the last hand goes directly to settlement, including after a split.
        if (Active.Total <= 21 && Dealer.Total < 17)
        {
            Draw(Dealer);
            return;
        }
        Active = Player;
        Settle();
    }

    private void Settle()
    {
        Revealed = true;
        Outcome = Active.Total > 21 ? -1 : Dealer.Total > 21 ? 1 : Active.Total.CompareTo(Dealer.Total);
        Chips += Outcome * Wager * (Active.Doubled ? 2 : 1);
        if (Outcome > 0 && Split == null && Active.Total == 21 && Active.Cards.Count == 2)
        {
            Chips += Wager / 2;
        }
        if (Chips < MinimumBet)
        {
            Chips = InitialChips;
            Wait(BlackjackPhase.Leaving, 60);
            return;
        }
        Wait(BlackjackPhase.Result, ResultTicks);
    }
}
