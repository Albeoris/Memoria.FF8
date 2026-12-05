using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverGuestItemDebit(long Ordinal, Ff7BattleGuestItemSelection Selection, int OriginSlot, bool Refunded = false)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long ReservedSequence { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long CompletedSequence { get; init; }
}

internal sealed record CrossoverGuestSearchAward(long Sequence, long Request, long Tick, int ActorSlot, byte Item, int Granted);

/// <summary>The FFVIII battle's own physical stock rows and ordered command reservations.</summary>
internal sealed record CrossoverGuestItemInventory(NativeItemStock[] Slots, ImmutableArray<CrossoverGuestItemDebit> Ledger, CrossoverGuestItemDebit? Pending = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<CrossoverGuestSearchAward> SearchAwards { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ChocoboRewardLedger? SearchLedger { get; init; }
    [JsonIgnore]
    public bool HasSettledChanges => !Ledger.IsEmpty || !SearchAwards.IsDefaultOrEmpty;
    [JsonIgnore]
    public bool PhoenixUnlockedByPinion => Ledger.Any(debit => debit.Selection is { ItemId: CrossoverGuestHostActions.PhoenixPinion, AutoPotion: false } && !debit.Refunded);
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<CrossoverGuestItemDebit> OtherPending { get; init; }

    [JsonIgnore]
    public IEnumerable<CrossoverGuestItemDebit> AllPending => Pending is not { } first ? [] : new[] { first }.Concat(OtherPending.IsDefault ? [] : OtherPending);

    public CrossoverGuestItemDebit? PendingFor(int actor, bool autoPotion = false) => AllPending.SingleOrDefault(debit => debit.Selection.ActorSlot == actor && debit.Selection.AutoPotion == autoPotion);

    public static CrossoverGuestItemInventory Begin(GameplaySaveEconomy source)
    {
        NativeBattleItemStockRules.Validate(source.Items);
        return new(source.Items.ToArray(), []);
    }

    public CrossoverGuestItemInventory Reserve(Ff7BattleGuestItemSelection selection)
    {
        if (PendingFor(selection.ActorSlot, selection.AutoPotion) is not null)
        {
            throw new InvalidOperationException("This guest already owns a queued item reservation.");
        }
        CrossoverGuestItemDebit[] pending = AllPending.ToArray();
        NativeItemStock[] slots = Slots.ToArray();
        int row = NativeBattleItemStockRules.Consume(slots, selection.ItemId);
        CrossoverGuestItemDebit reserved = new(Ledger.Length + pending.Length + 1, selection, row) { ReservedSequence = NextSequence(pending.Length) };
        return WithPending(this with { Slots = slots }, [.. pending, reserved]);
    }

    public CrossoverGuestItemInventory Complete(int target, ushort item, bool refund)
        => Complete(Pending?.Selection.ActorSlot ?? -1, target, item, refund);

    public CrossoverGuestItemInventory Complete(int actor, int target, ushort item, bool refund, bool autoPotion = false)
    {
        if (PendingFor(actor, autoPotion) is not { } pending || pending.Selection.TargetSlot != target || pending.Selection.ItemId != item)
        {
            throw new InvalidDataException("The guest item queue no longer owns its original physical debit.");
        }
        NativeItemStock[] slots = Slots;
        if (refund)
        {
            slots = Slots.ToArray();
            if (NativeBattleItemStockRules.Add(slots, item, 1) != 1)
            {
                throw new InvalidDataException("The original item refund could not return its reserved unit.");
            }
        }
        CrossoverGuestItemDebit[] remaining = AllPending.Where(debit => debit != pending).ToArray();
        return WithPending(this with { Slots = slots, Ledger = Ledger.Add(pending with { Refunded = refund, CompletedSequence = NextSequence(remaining.Length + 1) }) }, remaining);
    }

    public CrossoverGuestItemInventory Restore(GameplaySaveEconomy source, long request, int actor, long tick)
        => Restore(source, request, [actor], tick);

    public CrossoverGuestItemInventory GrantSearch(long request, long tick, int actor, byte item, ChocoboRewardLedger originalRewards, out int granted)
    {
        ChocoboRewardLedger rewards = SearchLedger ?? originalRewards;
        granted = 0;
        NativeItemStock[] slots = Slots;
        if (ChocoboRewardTransactions.TryGrantInventory(Slots, rewards, [new(item, 1)], out NativeItemStock[] awardedItems, out ChocoboRewardLedger awardedLedger, out ImmutableArray<NativeItemStock> delivered))
        {
            slots = awardedItems;
            rewards = awardedLedger;
            granted = delivered.Sum(stock => stock.Count);
        }
        CrossoverGuestSearchAward award = new(NextSequence(AllPending.Count()), request, tick, actor, item, granted);
        return this with { Slots = slots, SearchLedger = rewards, SearchAwards = SearchAwards.IsDefault ? [award] : SearchAwards.Add(award) };
    }

    public CrossoverGuestItemInventory Restore(GameplaySaveEconomy source, long request, IReadOnlyCollection<int> actors, long tick, ChocoboRewardLedger? originalRewards = null)
    {
        if (Ledger.IsDefault || Pending is null && !OtherPending.IsDefaultOrEmpty)
        {
            throw new InvalidDataException("Guest items require their original reservation ledger.");
        }
        CrossoverGuestItemDebit[] pending = AllPending.ToArray();
        CrossoverGuestItemDebit[] debits = Ledger.Concat(pending).ToArray();
        if (debits.Any(debit => debit is null) || pending.Any(debit => debit.Refunded || debit.CompletedSequence != 0))
        {
            throw new InvalidDataException("An unfinished guest item reservation cannot already be completed.");
        }

        ImmutableArray<CrossoverGuestSearchAward> awards = SearchAwards.IsDefault ? [] : SearchAwards;
        if ((!awards.IsEmpty) != (SearchLedger is not null) || awards.Any(award => award is null || award.Request != request || award.Tick < 0 || award.Tick > tick ||
            award.Item == 0 || award.Granted is < 0 or > 1 || !actors.Contains(award.ActorSlot)) || awards.Select(award => (award.Tick, award.ActorSlot)).Distinct().Count() != awards.Length)
        {
            throw new InvalidDataException("Angelo Search awards require their exact origin item and battle occurrences.");
        }
        bool legacy = awards.IsEmpty && debits.All(debit => debit.ReservedSequence == 0);
        if (legacy && (pending.Length > 1 || Ledger.Any(debit => debit.CompletedSequence != 0)))
        {
            throw new InvalidDataException("Guest item reservations lack their recorded order.");
        }
        List<(long Sequence, bool Complete, CrossoverGuestItemDebit? Debit, CrossoverGuestSearchAward? Award)> journal = [];
        foreach (CrossoverGuestItemDebit debit in debits)
        {
            journal.Add((legacy ? debit.Ordinal * 2 - 1 : debit.ReservedSequence, false, debit, null));
        }
        foreach (CrossoverGuestItemDebit debit in Ledger)
        {
            journal.Add((legacy ? debit.Ordinal * 2 : debit.CompletedSequence, true, debit, null));
        }
        journal.AddRange(awards.Select(award => (award.Sequence, false, (CrossoverGuestItemDebit?)null, (CrossoverGuestSearchAward?)award)));

        CrossoverGuestItemInventory expected = Begin(source);
        long sequence = 0;
        foreach ((long operation, bool complete, CrossoverGuestItemDebit? debit, CrossoverGuestSearchAward? award) in journal.OrderBy(entry => entry.Sequence))
        {
            if (operation != ++sequence)
            {
                throw new InvalidDataException("Guest item transactions are missing their exact journal order.");
            }
            if (award is not null)
            {
                expected = expected.GrantSearch(award.Request, award.Tick, award.ActorSlot, award.Item, originalRewards ?? new(), out int granted);
                if (granted != award.Granted)
                {
                    throw new InvalidDataException("Angelo Search stock differs from its original reward decision.");
                }
                continue;
            }
            ArgumentNullException.ThrowIfNull(debit);
            Ff7BattleGuestItemSelection selection = debit.Selection;
            if (selection.RequestId != request || !actors.Contains(selection.ActorSlot) || selection.SubmittedAt < 0 || selection.SubmittedAt > tick || selection.TargetSlot is < 0 or 3 or > 9 || selection.AutoPotion && selection.TargetSlot != selection.ActorSlot || !Supports(selection.ItemId))
            {
                throw new InvalidDataException("The guest item receipt belongs to a different queue occurrence or origin item.");
            }
            if (complete)
            {
                if (expected.PendingFor(selection.ActorSlot, selection.AutoPotion)?.Ordinal != debit.Ordinal)
                {
                    throw new InvalidDataException("A completed guest item does not own its recorded reservation.");
                }
                expected = expected.Complete(selection.ActorSlot, selection.TargetSlot, selection.ItemId, debit.Refunded, selection.AutoPotion);
            }
            else
            {
                if (expected.PendingFor(selection.ActorSlot, selection.AutoPotion) is not null)
                {
                    throw new InvalidDataException("A guest has multiple pending item reservations.");
                }
                expected = expected.Reserve(selection);
                CrossoverGuestItemDebit reserved = expected.PendingFor(selection.ActorSlot, selection.AutoPotion)!;
                if (reserved.Ordinal != debit.Ordinal || reserved.OriginSlot != debit.OriginSlot)
                {
                    throw new InvalidDataException("The guest item receipt changed its ordinal or physical origin stock row.");
                }
            }
        }
        if (!expected.Slots.SequenceEqual(Slots) || !SameRewardLedger(expected.SearchLedger, SearchLedger))
        {
            throw new InvalidDataException("Guest item stock disagrees with the exact origin debits and refunds.");
        }
        return expected;
    }

    private static bool SameRewardLedger(ChocoboRewardLedger? left, ChocoboRewardLedger? right)
    {
        return left is null ? right is null : right is not null && left.Version == right.Version && left.AcquiredUniqueRewardIds.SetEquals(right.AcquiredUniqueRewardIds) &&
            left.NativeImportSources.Count == right.NativeImportSources.Count && left.NativeImportSources.All(pair => right.NativeImportSources.TryGetValue(pair.Key, out ChocoboImportReceipt? receipt) &&
                receipt.SourceId == pair.Value.SourceId && receipt.Cycle == pair.Value.Cycle && receipt.BatchId == pair.Value.BatchId && receipt.ConsumedClassCounters.SequenceEqual(pair.Value.ConsumedClassCounters));
    }

    private int NextSequence(int pendingCount) => checked(Ledger.Length * 2 + pendingCount + (SearchAwards.IsDefault ? 0 : SearchAwards.Length) + 1);

    private static CrossoverGuestItemInventory WithPending(CrossoverGuestItemInventory inventory, CrossoverGuestItemDebit[] pending)
        => inventory with { Pending = pending.FirstOrDefault(), OtherPending = pending.Length <= 1 ? default : pending.Skip(1).ToImmutableArray() };

    public static bool Supports(ushort item) => item is > 0 and <= byte.MaxValue;
}
