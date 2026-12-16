namespace Memoria.FF8.Runtime.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class BattleScanDropTests
{
    [Theory]
    [InlineData(false, false, 128, 43, 11, 11)]
    [InlineData(true, false, 97, 84, 12, 0)]
    [InlineData(true, true, 97, 54, 21, 21)]
    public void ScanCountsConsecutiveRollsWithoutChangingTheBattle(bool rareItem, bool tuned, int first, int second, int third, int fourth)
    {
        BattleSession session = Create(rareItem, tuned);
        BattleSnapshot before = session.Capture();
        BattleCombatant enemy = session.Combatants[1];
        BattleScanDrops drops = Assert.IsType<BattleScanDrops>(session.ReadKnownEnemyScan(enemy)!.Drops);
        Assert.Same(drops, session.ReadKnownEnemyScan(enemy)!.Drops);
        Assert.Null(session.ReadScanDrops(session.Combatants[0]));
        Assert.Equal(new[] { 1, 30, 40 }, drops.Bands.Select(b => b.MinimumLevel));
        Assert.Equal(new int?[] { 29, 39, null }, drops.Bands.Select(b => b.MaximumLevel));
        Assert.Equal(new[] { first, second, third, fourth }, drops.Bands[0].Entries.Select(e => (int)(256 * e.Probability)));
        Assert.Equal(new string?[] { null, "Stone", "Stone", null }, drops.Bands[0].Entries.Select(e => e.KnownName));
        Assert.Equal(new[] { 1, 2, 4, 1 }, drops.Bands[0].Entries.Select(e => e.Quantity));
        BattleScanDrop combined = Assert.Single(drops.Bands[1].Entries);
        Assert.Equal(193d / 256, combined.Probability);
        Assert.Equal("Stone", combined.KnownName);
        Assert.Equal(2, drops.Bands[2].Entries.Length);
        BattleSnapshot after = session.Capture();
        Assert.Equal(before.Random!.Indexes, after.Random!.Indexes);
        Assert.Equal(before.NativeCrtRandom, after.NativeCrtRandom);
        Assert.Empty(session.NativeRewardItems);
        enemy.NativeCombatantFlags |= 0x800;
        Assert.All(session.ReadKnownEnemyScan(enemy)!.Drops!.Bands.SelectMany(b => b.Entries), item => Assert.Equal(0, item.Probability));
    }

    [Fact]
    public void CrtFrequenciesUseAllLowerWordValues()
    {
        BattleSession session = Create(false, false, useCrt: true);
        BattleScanDrops drops = Assert.IsType<BattleScanDrops>(session.ReadKnownEnemyScan(session.Combatants[1])!.Drops);
        Assert.Equal(new[] { 8794625, 2519836, 741079, 592908 }, drops.Bands[0].Entries.Select(e => (int)((1 << 24) * e.Probability)));
    }

    private static BattleSession Create(bool rareItem, bool tuned, bool useCrt = false)
    {
        BattleEnemyRewardDefinition rewards = new(0, 0, 30, 40, 255, false, 192,
        [
            new(1, 1), new(2, 2), new(2, 4), new(3, 1),
            new(2, 1), new(2, 1), new(2, 1), new(2, 1),
            new(1, 1), new(0, 1), new(1, 1), new(3, 2)
        ]);
        RareItemProbabilities probabilities = tuned ? new() { First = 50, Second = 30.859375m, Third = 9.765625m, Fourth = 9.375m } : new();
        return new(new BattleDefinition
        {
            RareItem = rareItem,
            Tuning = new() { RareItem = probabilities, UseCrtBattleRandom = useCrt },
            NativeCrtRandom = NativeCrtRandomState.FromColdProcess(),
            NativeScannedModels = NativeScannedModels.FromNativeWords([0, 0, 0, 0, 0]).Add(16),
            KnownDrops = new BattleDropHistory().Record([new(16, 2), new(17, 1)]),
            NativeItemNames = [null, "Potion", "Stone", "Ring"],
            Combatants =
            [
                new() { Id = "party-0", Name = "Party", IsPlayer = true },
                new() { Id = "enemy-0", Name = "Target", ModelId = 16, RewardSlot = 0, Rewards = rewards }
            ]
        }, BattleAtbMode.TurnBased);
    }
}
