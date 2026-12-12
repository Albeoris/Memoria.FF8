using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Runtime.Tests;

public sealed class ChocoboRewardAllocationTests(ITestOutputHelper output)
{
    [Fact]
    public void CatalogLookupPreservesExactEntriesAndRejectsOtherItemIds()
    {
        foreach (ChocoboRewardDefinition reward in ChocoboRewardCatalog.Entries)
        {
            Assert.Same(reward, ChocoboRewardCatalog.FindItem(reward.ItemId));
        }
        for (int item = -1; item <= 256; item++)
        {
            ChocoboRewardDefinition? expected = ChocoboRewardCatalog.Entries.FirstOrDefault(reward => reward.ItemId == item);
            Assert.Same(expected, ChocoboRewardCatalog.FindItem(item));
        }
        Assert.Null(ChocoboRewardCatalog.FindItem(int.MinValue));
        Assert.Null(ChocoboRewardCatalog.FindItem(int.MaxValue));
    }

    [Fact]
    public void RepeatedCatalogLookupDoesNotAllocateCapturedPredicates()
    {
        for (int item = 0; item < 1000; item++)
        {
            _ = ChocoboRewardCatalog.FindItem(item & 255);
        }
        int found = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int item = 0; item < 10000; item++)
        {
            if (ChocoboRewardCatalog.FindItem(item & 255) is not null)
            {
                found++;
            }
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        output.WriteLine($"Catalog lookup allocation: {allocated} bytes for 10000 calls.");
        Assert.True(found > 0);
        Assert.True(allocated <= 1024, $"Repeated catalog lookups allocated {allocated} bytes.");
    }

    [Fact]
    public void RepeatedFieldPublicationDoesNotAddPerItemLookupAllocations()
    {
        GameSession empty = new(State(populated: false));
        GameSession populated = new(State(populated: true));
        ChocoboRewardLedger ledger = populated.State.ChocoboRewards;
        NativeEconomy economy = populated.State.Economy!;
        Publish(empty, 100);
        Publish(populated, 100);
        long emptyBytes = MeasurePublication(empty);
        long populatedBytes = MeasurePublication(populated);
        output.WriteLine($"Field publication allocation: empty {emptyBytes} bytes, populated {populatedBytes} bytes for 1000 publications each.");
        Assert.Same(ledger, populated.State.ChocoboRewards);
        Assert.Same(economy, populated.State.Economy);
        Assert.Equal(999, populated.State.X);
        Assert.Equal(-999, populated.State.Y);
        Assert.True(populatedBytes - emptyBytes <= 4096, $"Identical field publications allocated {emptyBytes} bytes with empty inventory and {populatedBytes} bytes with populated inventory.");
    }

    [Fact]
    public void PublicationObservesChangedInventoryAndKeepsIndependentLifecycleHistory()
    {
        GameState fresh = State(populated: false) with { ChocoboRewards = new() };
        GameSession session = new(fresh);
        NativeItemStock[] items = session.State.Economy!.Items;
        items[0] = new(100, 1);
        session.SetPosition(1, 2);
        Assert.Contains("ribbon", session.State.ChocoboRewards.AcquiredUniqueRewardIds);
        items[0] = new(0, 0);
        session.SetPosition(2, 3);
        Assert.Contains("ribbon", session.State.ChocoboRewards.AcquiredUniqueRewardIds);

        GameState restored = JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!;
        GameSession resumed = new(restored);
        resumed.SetPosition(3, 4);
        Assert.Contains("ribbon", resumed.State.ChocoboRewards.AcquiredUniqueRewardIds);
        GameSession replacement = new(State(populated: false) with { ChocoboRewards = new() });
        replacement.SetPosition(3, 4);
        Assert.Empty(replacement.State.ChocoboRewards.AcquiredUniqueRewardIds);
        Assert.Throws<InvalidDataException>(() => new GameSession(fresh with { ChocoboRewards = new() { AcquiredUniqueRewardIds = ImmutableHashSet.Create("unknown") } }));
    }

    private static long MeasurePublication(GameSession session)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        Publish(session, 1000);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static void Publish(GameSession session, int count)
    {
        for (int frame = 0; frame < count; frame++)
        {
            session.SetPosition(frame, -frame);
        }
    }

    private static GameState State(bool populated)
    {
        NativeItemStock[] items = Enumerable.Repeat(new NativeItemStock(0, 0), NativeEconomy.ItemSlotCount).ToArray();
        if (populated)
        {
            for (int item = 1; item <= 128; item++)
            {
                items[item - 1] = new((byte)item, 1);
            }
        }
        return new()
        {
            Scene = SceneKind.Field,
            GameplayPreferences = new() { ChocoboWorldMode = ChocoboWorldMode.Memoria },
            ChocoboRewards = new() { AcquiredUniqueRewardIds = ChocoboRewardCatalog.Entries.Select(reward => reward.Id).ToImmutableHashSet() },
            Economy = new()
            {
                Version = 1,
                Rule = NativeEconomy.InitializationRule,
                InitOutSha256 = NativeInputConfiguration.OriginalInitHash,
                Items = items,
                Gil = 0,
                PastGil = 0,
                EventBankGil72 = 0,
                EventBankPastGil76 = 0
            }
        };
    }
}
