using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeExtendedInventoryTests
{
    [Fact]
    public void SortMergesDuplicateStocksAndSignedChangesRespectTheLastPhysicalSlot()
    {
        NativeEconomy economy = Economy(NativeEconomy.ExtendedItemSlotCount);
        economy.Items[0] = new(255, 82);
        economy.Items[4] = new(255, 36);
        economy.Items[254] = new(199, 2);
        NativeEconomy compact = economy.SortItems();
        Assert.Equal(new NativeItemStock[] { new(199, 2), new(255, 100), new(0, 0) }, compact.Items[..3]);
        NativeEconomy debit = compact.AddItem(255, -104, out int debitResult);
        Assert.Equal(0, debitResult);
        Assert.Equal(new NativeItemStock(0, 0), debit.Items[1]);
        Assert.Equal(debit.Items, debit.AddItem(255, -1, out _).Items);

        NativeEconomy almostFull = Economy(NativeEconomy.ExtendedItemSlotCount);
        for (int slot = 0; slot < 254; slot++)
        {
            almostFull.Items[slot] = new((byte)(slot + 1), 1);
        }
        NativeEconomy full = almostFull.AddItem(255, 7, out int addResult);
        Assert.Equal(0, addResult);
        Assert.Equal(new NativeItemStock(255, 7), full.Items[254]);
        Assert.Equal(new NativeItemStock(0, 0), almostFull.Items[254]);
        Assert.Equal(new NativeItemStock(255, 100), full.AddItem(255, int.MaxValue, out int capped).Items[254]);
        Assert.Equal(1, capped);
    }

    [Fact]
    public void PortableRestorePadsOldInventoryAndRoundTripsNewStockWithoutCopyingInitialStock()
    {
        NativeEconomy legacy = Economy(NativeEconomy.ItemSlotCount);
        legacy.Items[0] = new(1, 50);
        legacy.Items[5] = new(1, 21);
        NativeEconomy installed = Economy(NativeEconomy.ExtendedItemSlotCount);
        installed.Items[1] = new(2, 1);
        NativeEconomy migrated = GameplaySaveEconomy.Capture(legacy).Restore(installed);
        Assert.Equal(new NativeItemStock(1, 71), migrated.Items[0]);
        Assert.Equal(new NativeItemStock(0, 0), migrated.Items[1]);
        Assert.Equal(new NativeItemStock(0, 0), migrated.Items[5]);
        Assert.Equal(new NativeItemStock(0, 0), migrated.Items[254]);

        migrated.Items[254] = new(255, 11);
        GameplaySaveEconomy portable = JsonSerializer.Deserialize<GameplaySaveEconomy>(JsonSerializer.Serialize(GameplaySaveEconomy.Capture(migrated)))!;
        Assert.Equal(migrated.Items, portable.Restore(installed).Items);
        Assert.Throws<NotSupportedException>(() => portable.Restore(legacy));
    }

    [Fact]
    public void ShopCommitAndBattleSnapshotKeepExtendedStockButOnlyValidBattleItemsCanBeDebited()
    {
        NativeEconomy initial = Economy(NativeEconomy.ExtendedItemSlotCount);
        initial.Items[253] = new(254, 2);
        initial.Items[254] = new(255, 3);
        Assert.Equal(3, NativeShopTransaction.CreateCounts(initial)[255]);
        NativeEconomy adjusted = NativeShopTransaction.CommitCounts(initial, initial.InitOutSha256, NativeShopTransaction.CreateCounts(initial).SetItem(255, 2), 34, past: false);
        Assert.Equal(new NativeItemStock(255, 2), adjusted.Items[254]);
        Assert.Equal(34u, adjusted.Gil);
        NativeItemStock[] rows = adjusted.Items.ToArray();
        Assert.Throws<InvalidOperationException>(() => NativeBattleItemStockRules.Consume(rows, 255));
        Assert.Equal(0, NativeBattleItemStockRules.Add(rows, 255, 1));
        Assert.Equal(253, NativeBattleItemStockRules.Consume(rows, 254));
        Assert.Equal(new NativeItemStock(254, 1), rows[253]);
        Assert.Equal(new NativeItemStock(255, 2), rows[254]);

        BattleSession session = new(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeItemInventory = rows,
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true }, new() { Id = "enemy", Name = "Enemy" }]
        }, BattleAtbMode.Normal);
        BattleSnapshot snapshot = JsonSerializer.Deserialize<BattleSnapshot>(JsonSerializer.Serialize(session.Capture()))!;
        Assert.Equal(rows, BattleSession.Restore(snapshot).Capture().NativeItemInventory);
        Assert.False(NativeBattleItemStockRules.IsSelectableItem(255, extended: true));
        Assert.True(NativeBattleItemStockRules.IsSelectableItem(254, extended: true));
        Assert.False(NativeBattleItemStockRules.IsSelectableItem(254, extended: false));
    }

    private static NativeEconomy Economy(int slots) => new()
    {
        Version = 1,
        Rule = NativeEconomy.InitializationRule,
        InitOutSha256 = new string('A', 64),
        Items = Enumerable.Repeat(new NativeItemStock(0, 0), slots).ToArray(),
        ItemOrder = Enumerable.Range(0, 32).Select(value => (byte)value).ToArray(),
        Gil = 0,
        PastGil = 0,
        EventBankGil72 = 0,
        EventBankPastGil76 = 0
    };
}
