namespace Memoria.FF8.Runtime;

/// <summary>Native 1DCD766 values consumed by 534BC0 and 535320.</summary>
public enum TripleTriadTradeRule
{
    One = 1,
    Diff = 2,
    Direct = 3,
    All = 4
}

public sealed record TripleTriadTradeResult(NativeCardInventory Inventory, IReadOnlyList<int> GainedCardIds, IReadOnlyList<int> LostCardIds, IReadOnlyList<int> OverflowCardIds)
{
    public bool TookOpponentInstance { get; init; }
}

/// <summary>Atomic equivalent of native deck withdrawal (537380) and final acquisition (535AE0).</summary>
public static class TripleTriadTrade
{
    public static int DifferenceForWinner(int playerScore, int handSize, TripleTriadOutcome outcome)
    {
        return outcome switch
        {
            TripleTriadOutcome.PlayerWin => Math.Max(0, 2 * (playerScore - handSize)),
            TripleTriadOutcome.OpponentWin => Math.Max(0, 2 * (handSize - playerScore)),
            _ => 0
        };
    }

    /// <param name="finalOwners">Owners indexed by original side * hand size + original hand slot. Player is 0, opponent is 1; include the unplayed card.</param>
    /// <param name="rewardParticipants">Whether each original instance belongs to the final reward pool. Cards outside the pool cannot change inventory ownership.</param>
    /// <param name="selectedLosingHandSlots">For One, Diff and All, the distinct slots in the losing original hand which the winner takes, including after Sudden Death.</param>
    public static TripleTriadTradeResult Settle(NativeCardInventory inventory, IReadOnlyList<int> playerHand, IReadOnlyList<int> opponentHand, IReadOnlyList<int> finalOwners, TripleTriadTradeRule rule, int opponentOwner, IReadOnlyList<bool> rewardParticipants, IReadOnlyList<int>? selectedLosingHandSlots = null, int? protectedCommonCardMaximumId = null, int? forfeitingPlayer = null)
    {
        return SettleAfterSuddenDeath(inventory, playerHand, opponentHand, playerHand, opponentHand, finalOwners, rule, opponentOwner, rewardParticipants, selectedLosingHandSlots, protectedCommonCardMaximumId, forfeitingPlayer);
    }

    /// <summary>Sudden Death redistributes play instances; One/Diff/All still trade the original selection, while Direct uses final ownership. Ownership and participation masks always use original instance order.</summary>
    public static TripleTriadTradeResult SettleAfterSuddenDeath(NativeCardInventory inventory, IReadOnlyList<int> originalPlayerHand, IReadOnlyList<int> originalOpponentHand, IReadOnlyList<int> playerHand, IReadOnlyList<int> opponentHand, IReadOnlyList<int> finalOwners, TripleTriadTradeRule rule, int opponentOwner, IReadOnlyList<bool> rewardParticipants, IReadOnlyList<int>? selectedLosingHandSlots = null, int? protectedCommonCardMaximumId = null, int? forfeitingPlayer = null)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(playerHand);
        ArgumentNullException.ThrowIfNull(opponentHand);
        ArgumentNullException.ThrowIfNull(finalOwners);
        ArgumentNullException.ThrowIfNull(rewardParticipants);
        ArgumentNullException.ThrowIfNull(originalPlayerHand);
        ArgumentNullException.ThrowIfNull(originalOpponentHand);
        inventory.Validate();
        if (!Enum.IsDefined(rule) || (uint)opponentOwner > byte.MaxValue || opponentOwner == 0xF0 || forfeitingPlayer is < 0 or > 1)
        {
            throw new ArgumentException("Settlement requires a native trade rule and a non-player NPC ownership byte.");
        }
        int handSize = originalPlayerHand.Count;
        if (handSize < 1 || originalOpponentHand.Count != handSize || playerHand.Count != handSize || opponentHand.Count != handSize || finalOwners.Count != handSize * 2 || rewardParticipants.Count != handSize * 2 || finalOwners.Any(owner => owner is not (0 or 1)))
        {
            throw new ArgumentException("Settlement requires two equally sized original hands and every final owner.");
        }
        int[] cards = playerHand.Concat(opponentHand).ToArray();
        if (!cards.Order().SequenceEqual(originalPlayerHand.Concat(originalOpponentHand).Order()))
        {
            throw new ArgumentException("Sudden Death must preserve exactly the original card instances.");
        }
        if (cards.Any(card => !CrossoverCardKey.IsPlayableId(card)) || originalOpponentHand.Any(card => (uint)card >= NativeCardInventory.CardCount))
        {
            throw new ArgumentException("A trade contains an invalid native card ID.");
        }
        if (cards.Where(card => card is >= NativeCardInventory.CommonCardCount and < NativeCardInventory.CardCount).GroupBy(card => card).Any(group => group.Count() > 1))
        {
            throw new ArgumentException("A unique rare card cannot occur twice in a match.");
        }
        foreach (IGrouping<int, int> group in originalPlayerHand.GroupBy(card => card))
        {
            if (inventory.PlayableCount(group.Key) < group.Count())
            {
                throw new InvalidOperationException("The original player hand is not available in the saved inventory.");
            }
        }
        foreach (int card in originalOpponentHand.Where(card => card >= NativeCardInventory.CommonCardCount))
        {
            if (inventory.Location(card) != opponentOwner)
            {
                throw new InvalidOperationException("An opponent rare card must actually belong to that saved NPC owner.");
            }
        }
        int playerScore = finalOwners.Count(owner => owner == 0);
        TripleTriadOutcome outcome = forfeitingPlayer switch
        {
            0 => TripleTriadOutcome.OpponentWin,
            1 => TripleTriadOutcome.PlayerWin,
            _ => playerScore > handSize ? TripleTriadOutcome.PlayerWin : playerScore < handSize ? TripleTriadOutcome.OpponentWin : TripleTriadOutcome.Draw
        };
        int winner = outcome == TripleTriadOutcome.PlayerWin ? 0 : outcome == TripleTriadOutcome.OpponentWin ? 1 : -1;
        int losingOffset = winner == 0 ? handSize : 0;
        int[] eligibleSlots = winner < 0 ? [] : Enumerable.Range(0, handSize).Where(slot => rewardParticipants[losingOffset + slot]).ToArray();
        if (winner == 1 && rule != TripleTriadTradeRule.Direct)
        {
            eligibleSlots = FilterPlayerLosses(inventory, originalPlayerHand, eligibleSlots, protectedCommonCardMaximumId);
        }
        int count = rule switch
        {
            TripleTriadTradeRule.One when winner >= 0 => Math.Min(1, eligibleSlots.Length),
            TripleTriadTradeRule.Diff when winner >= 0 => Math.Min(eligibleSlots.Length, DifferenceForWinner(playerScore, handSize, outcome)),
            TripleTriadTradeRule.All when winner >= 0 => eligibleSlots.Length,
            _ => 0
        };
        int[] selected = selectedLosingHandSlots?.ToArray() ?? [];
        if (rule == TripleTriadTradeRule.All && winner >= 0 && selected.Length == 0)
        {
            selected = eligibleSlots;
        }
        if (selected.Length != count || selected.Any(slot => (uint)slot >= handSize || !rewardParticipants[losingOffset + slot]) || selected.Distinct().Count() != selected.Length)
        {
            throw new ArgumentException("The selected losing-hand slots must match the native trade count and must be distinct.");
        }
        if (winner == 1 && rule != TripleTriadTradeRule.Direct && FilterPlayerLosses(inventory, originalPlayerHand, selected, protectedCommonCardMaximumId).Length != selected.Length)
        {
            throw new ArgumentException("The selected trade would take a protected last copy.");
        }
        bool[] keep = Enumerable.Range(0, handSize * 2).Select(slot => slot < handSize).ToArray();
        if (rule == TripleTriadTradeRule.Direct)
        {
            int[] protectedOwners = ProtectDirectOwners(inventory, originalPlayerHand, originalOpponentHand, finalOwners, rewardParticipants, protectedCommonCardMaximumId);
            keep = protectedOwners.Select((owner, slot) => rewardParticipants[slot] ? owner == 0 : slot < handSize).ToArray();
        }
        else if (winner >= 0)
        {
            foreach (int slot in selected)
            {
                keep[(winner == 0 ? handSize : 0) + slot] = winner == 0;
            }
        }
        NativeCardInventory next = inventory.DeepCopy();
        foreach (int card in originalPlayerHand)
        {
            int result;
            if (CrossoverCardKey.TryFromMatchId(card, out CrossoverCardKey key))
            {
                result = next.TrySpendCrossoverCard(key, 1, refine: false, keepCards: false, out next) ? 0 : -1;
            }
            else
            {
                next = next.Transfer(card, opponentOwner, out result);
            }
            if (result != 0)
            {
                throw new InvalidOperationException("The validated original player hand could not be withdrawn.");
            }
        }
        int[] settlementCards = originalPlayerHand.Concat(originalOpponentHand).ToArray();
        List<int> overflow = [];
        for (int slot = 0; slot < settlementCards.Length; slot++)
        {
            if (keep[slot])
            {
                int id = settlementCards[slot];
                int result;
                next = CrossoverCardKey.TryFromMatchId(id, out CrossoverCardKey key) ? next.AcquireCrossoverCard(key, inventory.CrossoverCards![key.EnemyId].Definition, out result) : next.Acquire(id, out result);
                if (result != 0)
                {
                    overflow.Add(settlementCards[slot]);
                }
            }
        }
        int[] keptCards = Enumerable.Range(0, handSize * 2).Where(slot => keep[slot]).Select(slot => settlementCards[slot]).ToArray();
        int[] gains = Difference(keptCards, originalPlayerHand);
        int[] losses = Difference(originalPlayerHand, keptCards);
        return new TripleTriadTradeResult(next, gains, losses, overflow.ToArray()) { TookOpponentInstance = keep.Skip(handSize).Any(value => value) };
    }

    public static int[] FilterPlayerLosses(NativeCardInventory inventory, IReadOnlyList<int> originalPlayerHand, IEnumerable<int> candidateSlots, int? protectedCommonCardMaximumId)
    {
        if (protectedCommonCardMaximumId is null)
        {
            return candidateSlots.ToArray();
        }
        Dictionary<int, int> spent = [];
        List<int> eligible = [];
        foreach (int slot in candidateSlots)
        {
            int id = originalPlayerHand[slot];
            int previous = spent.GetValueOrDefault(id);
            if (previous < inventory.SpendableCount(id, protectedCommonCardMaximumId))
            {
                eligible.Add(slot);
                spent[id] = previous + 1;
            }
        }
        return eligible.ToArray();
    }

    public static int[] ProtectDirectOwners(NativeCardInventory inventory, IReadOnlyList<int> originalPlayerHand, IReadOnlyList<int> originalOpponentHand, IReadOnlyList<int> finalOwners, IReadOnlyList<bool> rewardParticipants, int? protectedCommonCardMaximumId)
    {
        int[] selected = finalOwners.ToArray();
        if (protectedCommonCardMaximumId is null)
        {
            return selected;
        }
        int handSize = originalPlayerHand.Count;
        int[] cards = originalPlayerHand.Concat(originalOpponentHand).ToArray();
        var lost = Enumerable.Range(0, handSize).Where(slot => rewardParticipants[slot] && selected[slot] == 1 && NativeCardInventory.HasProtection(cards[slot], protectedCommonCardMaximumId)).GroupBy(slot => cards[slot]);
        foreach (IGrouping<int, int> loss in lost)
        {
            int gained = Enumerable.Range(handSize, handSize).Count(slot => rewardParticipants[slot] && selected[slot] == 0 && cards[slot] == loss.Key);
            if (inventory.PlayableCount(loss.Key) + gained == loss.Count())
            {
                selected[loss.Last()] = 0;
            }
        }
        return selected;
    }

    private static int[] Difference(IEnumerable<int> source, IEnumerable<int> subtract)
    {
        Dictionary<int, int> remaining = subtract.GroupBy(card => card).ToDictionary(group => group.Key, group => group.Count());
        List<int> result = [];
        foreach (int card in source)
        {
            if (remaining.GetValueOrDefault(card) > 0)
            {
                remaining[card]--;
            }
            else
            {
                result.Add(card);
            }
        }
        return result.ToArray();
    }
}
