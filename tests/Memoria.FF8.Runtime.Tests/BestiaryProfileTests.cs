using System.Collections.Immutable;

namespace Memoria.FF8.Runtime.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class BestiaryProfileTests
{
    [Fact]
    public void EachDefeatedEnemyCountsAndOtherFactsAreRecordedOnce()
    {
        BestiaryBattleObservation battle = new()
        {
            Encountered = [28, 40],
            Defeated = [28, 28, 28],
            Mugged = [28],
            Carded = [40],
            Draws = [new(28, 1), new(28, 4)]
        };

        BestiaryRecord record = new BestiaryRecord().Record(battle).Record(battle);

        BestiaryEnemyRecord biteBug = record.Enemies[28];
        Assert.Equal(6, biteBug.Defeats);
        Assert.True(biteBug is { Mugged: true, Carded: false, ScannedBefore: false });
        Assert.Equal([1, 4], biteBug.DrawnMagic);
        Assert.True(record.Enemies[40] is { Defeats: 0, Mugged: false, Carded: true });
        Assert.Empty(record.Enemies[40].DrawnMagic);
    }

    [Fact]
    public void StealsAndDevoursAreKeptPerItemAndAStealMarksTheEnemyMugged()
    {
        BestiaryRecord record = new BestiaryRecord().Record(new() { Steals = [new(40, 9), new(40, 9)], Devours = [new(28, 0), new(28, 7)] });
        Assert.True(record.Enemies[40].Mugged);
        Assert.Equal([9], record.Enemies[40].StolenItems);
        Assert.Equal([0, 7], record.Enemies[28].DevourEffects);
        Assert.Same(record, record.Record(new()));
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(1000, 1)]
    [InlineData(28, 0)]
    [InlineData(28, 64)]
    public void InvalidModelsAndMagicAreRejected(int model, int magic)
    {
        BestiaryRecord record = new();
        Assert.Throws<InvalidDataException>(() => record.Record(new() { Draws = [new(model, magic)] }));
        Assert.Throws<InvalidDataException>(() => record.Record(new() { Steals = [new(28, 256)] }));
        Assert.Throws<InvalidDataException>(() => record.Record(new() { Devours = [new(28, 256)] }));
        Assert.Empty(record.Enemies);
    }

    [Fact]
    public void TheMenuViewReadsScansAndDropsFromTheirNativeOwners()
    {
        NativeScannedModels scans = NativeScannedModels.FromNativeWords([0, 0, 0, 0, 0, 0, 0, 0]).Add(40).Add(true, 2);
        BattleDropHistory drops = new BattleDropHistory().Record([new(28, 1), new(28, 5)]);
        BestiaryRecord record = new BestiaryRecord().Record(new() { Encountered = [28], Defeated = [28] });

        BestiaryProfile view = BestiaryProfile.Project(record, scans, drops);

        Assert.Equal([28, 40], view.Enemies.Keys);
        Assert.True(view.Find(28) is { Encountered: true, Scanned: false, Defeats: 1 });
        Assert.Equal([1, 5], view.Find(28)!.DroppedItems);
        // A party member's Scan flag is not an enemy scan.
        Assert.True(view.Find(40) is { Encountered: true, Scanned: true, Defeats: 0 });
        Assert.Null(view.Find(2));
    }

    [Fact]
    public void ASaveFromBeforeTheBestiaryShowsWhatItsScansAndDropsAlreadyKnow()
    {
        GameState older = new() { ScannedModels = NativeScannedModels.FromNativeWords([0, 0, 0, 0, 0]).Add(40), KnownDrops = new BattleDropHistory().Record([new(28, 1)]) };
        BestiaryProfile view = BestiaryProfile.Project(older);
        Assert.Empty(older.Bestiary.Enemies);
        Assert.True(view.Find(40) is { Encountered: true, Scanned: true });
        Assert.True(view.Find(28) is { Encountered: true, Scanned: false });
        Assert.Empty(BestiaryProfile.Project(new GameState()).Enemies);
    }

    [Fact]
    public void NewGamePlusKeepsTheFinishedRunsScans()
    {
        NativeScannedModels scans = NativeScannedModels.FromNativeWords([0, 0, 0, 0, 0]).Add(40);
        BestiaryRecord carried = new BestiaryRecord().Record(new() { Defeated = [28] }).CarryScans(scans);
        Assert.True(carried.Enemies[40].ScannedBefore);
        Assert.False(carried.Enemies[28].ScannedBefore);
        // The next run starts with empty native Scan flags but still shows the enemy as scanned.
        Assert.True(BestiaryProfile.Project(carried, NativeScannedModels.FromNativeWords([0, 0, 0, 0, 0]), new()).Find(40) is { Scanned: true });
    }

    [Fact]
    public void ACommittedBattleCountsOnceAndKeepsOnlyTheDropThatFitInTheInventory()
    {
        (GameSession session, BattleEncounterOccurrence encounter, BattleLootOwners loot) = CappedDropBattle();
        BestiaryBattleObservation observed = new() { Encountered = [10, 11], Defeated = [10, 11] };

        session.CommitBattleResult(encounter, session.State.CharacterVitals!, loot.Economy, null, grantedDrops: loot.GrantedDrops, bestiary: observed);
        GameState committed = session.State;

        // Both models drop item 17, but only the first drop fit under the 100 cap.
        BestiaryProfile view = BestiaryProfile.Project(committed);
        Assert.Equal([17], view.Find(10)!.DroppedItems);
        Assert.Empty(view.Find(11)!.DroppedItems);
        Assert.Equal(1, view.Find(10)!.Defeats);

        // The occurrence receipt rejects a second commit of the same battle, so nothing is counted twice.
        Assert.Throws<InvalidOperationException>(() => session.CommitBattleResult(encounter, committed.CharacterVitals!, loot.Economy, null, grantedDrops: loot.GrantedDrops, bestiary: observed));
        Assert.Same(committed, session.State);
        Assert.Equal(1, BestiaryProfile.Project(session.State).Find(10)!.Defeats);
    }

    [Fact]
    public void AFailedCommitLeavesTheBestiaryUnchangedAndTheBattleCanStillCommitOnce()
    {
        (GameSession session, BattleEncounterOccurrence encounter, BattleLootOwners loot) = CappedDropBattle();
        GameState before = session.State;

        Assert.Throws<InvalidDataException>(() => session.CommitBattleResult(encounter, before.CharacterVitals!, loot.Economy, null, grantedDrops: loot.GrantedDrops, bestiary: new() { Defeated = [10, -1] }));
        Assert.Same(before, session.State);
        Assert.Empty(session.State.Bestiary.Enemies);

        session.CommitBattleResult(encounter, before.CharacterVitals!, loot.Economy, null, grantedDrops: loot.GrantedDrops, bestiary: new() { Defeated = [10] });
        Assert.Equal(1, session.State.Bestiary.Enemies[10].Defeats);
    }

    // Two enemy models both drop item 17 while 97 are already owned; only the first drop fits under the 100 cap.
    internal static (GameSession Session, BattleEncounterOccurrence Encounter, BattleLootOwners Loot) CappedDropBattle(NativeScannedModels? scans = null)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        NativeEconomy economy = new NativeEconomy
        {
            Version = 1,
            Rule = NativeEconomy.InitializationRule,
            InitOutSha256 = vitals.InitOutSha256,
            Items = Enumerable.Repeat(new NativeItemStock(0, 0), NativeEconomy.ItemSlotCount).ToArray(),
            Gil = 0,
            PastGil = 0,
            EventBankGil72 = 0,
            EventBankPastGil76 = 0
        }.AddItem(17, 97, out _);
        BattleEnemyRewardDefinition rewards = new(0, 0, 10, 20, 255, false, 255, Enumerable.Range(0, 12).Select(index => new BattleStock(17, index / 4 + 1)).ToImmutableArray());
        BattleDefinition battle = new()
        {
            Combatants = Enumerable.Range(0, 2).Select(slot => new BattleCombatantDefinition { Id = $"enemy-{slot}", Name = "Enemy", ModelId = slot + 10, RewardSlot = slot, Rewards = rewards }).ToArray()
        };
        BattleEnemyDefeat[] defeats =
        [
            new(0, 11, BattleDefeatCredit.Unattributed, null, null, false, 0) { DropBankPosition = 1 },
            new(1, 21, BattleDefeatCredit.Unattributed, null, null, false, 2) { DropBankPosition = 2 }
        ];
        // A scripted copy comes first in the reward bank, as in the native battle.
        BattleStock[] bank = [new(17, 1), new(17, 2), new(17, 3)];
        Dictionary<int, BattleEnemyRewardDefinition> definitions = defeats.ToDictionary(defeat => defeat.Slot, _ => rewards);
        BattleLootOwners loot = NativeBattleRewardDistribution.Loot(defeats, definitions, economy, null, bank, admittedBattle: battle);
        BattleEncounterOccurrence encounter = new("bestiary-commit", 1, new string('A', 64), SceneKind.Field, 74, 0, new string('B', 64), null);
        GameSession session = new(new GameState { Scene = SceneKind.Field, FieldId = 74, CharacterVitals = vitals, Economy = economy, PendingBattleEncounter = encounter, ScannedModels = scans });
        return (session, encounter, loot);
    }
}
