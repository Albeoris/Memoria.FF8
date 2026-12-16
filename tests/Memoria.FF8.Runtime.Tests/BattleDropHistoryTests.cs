using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Memoria.FF8.Runtime.Tests;

public sealed class BattleDropHistoryTests
{
    [Theory]
    [InlineData(0, true, true)]
    [InlineData(97, true, false)]
    [InlineData(99, false, false)]
    [InlineData(100, false, false)]
    public void OnlyInventoryGrowthFromTheOrderedDropEntriesRevealsTheirModels(int owned, bool first, bool second)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        NativeEconomy economy = new()
        {
            Version = 1,
            Rule = NativeEconomy.InitializationRule,
            InitOutSha256 = vitals.InitOutSha256,
            Items = Enumerable.Repeat(new NativeItemStock(0, 0), NativeEconomy.ItemSlotCount).ToArray(),
            Gil = 0,
            PastGil = 0,
            EventBankGil72 = 0,
            EventBankPastGil76 = 0
        };
        if (owned > 0)
        {
            economy = economy.AddItem(17, owned, out _);
        }
        BattleEnemyRewardDefinition rewards = new(0, 0, 10, 20, 255, false, 255, Enumerable.Range(0, 12).Select(index => new BattleStock(17, index / 4 + 1)).ToImmutableArray());
        BattleDefinition battle = new()
        {
            Combatants = Enumerable.Range(0, 4).Select(slot => new BattleCombatantDefinition { Id = $"enemy-{slot}", Name = "Enemy", ModelId = slot + 10, RewardSlot = slot, Rewards = rewards }).ToArray()
        };
        BattleEnemyDefeat[] defeats =
        [
            new(0, 11, BattleDefeatCredit.Unattributed, null, null, false, 0) { DropBankPosition = 1 },
            new(1, 21, BattleDefeatCredit.Unattributed, null, null, false, 2) { DropBankPosition = 2 },
            new(2, 1, BattleDefeatCredit.Unattributed, null, null, false, 0) { DropBankPosition = 4 },
            new(3, 1, BattleDefeatCredit.Unattributed, null, null, false, -1)
        ];
        // A scripted copy precedes both drops. A zero item ends the bank before the third drop.
        BattleStock[] bank = [new(17, 1), new(17, 2), new(17, 3), new(0, 1), new(17, 1)];
        Dictionary<int, BattleEnemyRewardDefinition> definitions = defeats.ToDictionary(defeat => defeat.Slot, _ => rewards);
        BattleLootOwners loot = NativeBattleRewardDistribution.Loot(defeats, definitions, economy, null, bank, admittedBattle: battle);
        BattleEncounterOccurrence encounter = new("drop-history", 1, new string('A', 64), SceneKind.Field, 74, 0, new string('B', 64), null);
        GameSession session = new(new GameState { Scene = SceneKind.Field, FieldId = 74, CharacterVitals = vitals, Economy = economy, PendingBattleEncounter = encounter });
        Assert.Empty(session.State.KnownDrops.ItemsByModel);
        session.CommitBattleResult(encounter, session.State.CharacterVitals!, loot.Economy, null, grantedDrops: loot.GrantedDrops);
        BattleDropHistory known = session.State.KnownDrops;
        Assert.Equal(first, known.Contains(10, 17));
        Assert.Equal(second, known.Contains(11, 17));
        Assert.False(known.Contains(10, 18));
        Assert.False(known.Contains(12, 17));
        Assert.False(known.Contains(13, 17));
        Assert.Same(known, known.Record(loot.GrantedDrops));

        BattleEnemyDefeat[] older = defeats.Select(defeat => defeat with { DropBankPosition = null }).ToArray();
        Assert.Empty(NativeBattleRewardDistribution.Loot(older, definitions, economy, null, bank, admittedBattle: battle).GrantedDrops);
        if (owned == 0)
        {
            BattleLootOwners ordered = NativeBattleRewardDistribution.Loot(older, definitions, economy, null, admittedBattle: battle);
            Assert.Equal(new BattleGrantedDrop[] { new(10, 17), new(11, 17), new(12, 17) }, ordered.GrantedDrops);
        }
    }

    [Fact]
    public void MissingHistoryStartsUnknownOnOlderBattleDefinitions()
    {
        BattleDropHistory known = new BattleDropHistory().Record([new(19, 17)]);
        BattleDefinition battle = new() { Combatants = [], KnownDrops = known };
        JsonObject saved = JsonSerializer.SerializeToNode(battle)!.AsObject();
        Assert.True(saved.Deserialize<BattleDefinition>()!.KnownDrops.Contains(19, 17));
        Assert.True(saved.Remove(nameof(BattleDefinition.KnownDrops)));
        Assert.False(saved.Deserialize<BattleDefinition>()!.KnownDrops.Contains(19, 17));
    }
}
