using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class BattleEnemyVariantRulesTests
{
    [Fact]
    public void VariantRandomUsesItsOwnMersenneTwisterAndRestoresTheNextSample()
    {
        BattleEnemyVariantRandom cursor = BattleEnemyVariantRandom.Seed(5489);
        BattleEnemyVariantRandom next = cursor.DrawPercent(out double first);
        ulong expected = (581869302ul << 21) | (3499211612u >> 11);
        Assert.Equal(expected * (100.0 / 9007199254740992.0), first);
        BattleEnemyVariantRandom restored = JsonSerializer.Deserialize<BattleEnemyVariantRandom>(JsonSerializer.Serialize(next))!;
        restored.Validate();
        _ = next.DrawPercent(out double nextSample);
        _ = restored.DrawPercent(out double restoredSample);
        Assert.Equal(nextSample, restoredSample);
    }

    [Fact]
    public void EncounterRollsEachEligibleSpeciesOnceAndRestoresWithoutStockRandomDraws()
    {
        BattleEnemyVariantRandom seed = BattleEnemyVariantRandom.Seed(5489);
        BattleEnemyVariantRules variant = new(100, 0, 100, ImmutableSortedSet.Create(2, 3), ImmutableSortedSet<int>.Empty,
            new(300, 200, 150, 125, null, null), false);
        BattleDefinition formation = new()
        {
            EncounterId = 12,
            Combatants =
            [
                new() { Id = "party-0", Name = "Party", IsPlayer = true, Luck = 11 },
                new() { Id = "enemy-0", Name = "Enemy 0", ModelId = 2 },
                new() { Id = "enemy-1", Name = "Enemy 1", ModelId = 2 },
                new() { Id = "enemy-2", Name = "Enemy 2", ModelId = 3 },
                new() { Id = "enemy-3", Name = "Enemy 3", ModelId = 4 }
            ]
        };
        BattleSession stock = new(formation, BattleAtbMode.TurnBased);
        BattleSession selected = new(formation with { EnemyVariantAdmission = new(variant, seed, new string('A', 64)) }, BattleAtbMode.TurnBased);
        Assert.True(selected.IsEnemyVariant(2));
        Assert.True(selected.IsEnemyVariant(3));
        Assert.False(selected.IsEnemyVariant(4));
        Assert.Equal(4, selected.EnemyVariants!.Random.NextIndex);
        Assert.Equal(new[] { 2, 3 }, selected.EnemyVariants.Selections.Keys);
        Assert.Equal(JsonSerializer.Serialize(stock.Capture().Random), JsonSerializer.Serialize(selected.Capture().Random));

        BattleSession restored = BattleSession.Restore(selected.Capture());
        Assert.Equal(JsonSerializer.Serialize(selected.EnemyVariants), JsonSerializer.Serialize(restored.EnemyVariants));
        Assert.Throws<InvalidDataException>(() => BattleSession.Restore(selected.Capture() with { EnemyVariants = new(selected.EnemyVariants.Random, ImmutableSortedDictionary<int, bool>.Empty) }));
    }

    [Fact]
    public void VariantRewardsCapNativeWidthsAndReuseThePublishedByteWeights()
    {
        BattleEnemyVariantWeights weights = new(96, 80, 48, 32);
        BattleEnemyVariantRewards adjustment = new(300, 200, 150, 125, weights, weights);
        BattleEnemyRewardDefinition after = adjustment.Apply(new BattleEnemyRewardDefinition(23000, 3, 10, 20, 2, false, 171, []));
        Assert.Equal(65535, after.KillExperience);
        Assert.Equal(9, after.SharedExperience);
        Assert.Equal(255, after.DropRate);
        Assert.Equal(255, adjustment.AbilityPoints(130));
        Assert.Equal(126, adjustment.Apply(new NativeBattleMugDefinition(101, 10, 20, [])).Rate);
        Assert.Equal([96, 80, 48, 32], Enumerable.Range(0, 256).GroupBy(value => weights.Select((byte)value)).Select(group => group.Count()).ToArray());
    }

    [Fact]
    public void VariantPaletteBindsTheOriginalClutAndRotatesOnlyAnUnmatchedClut()
    {
        byte[] pack = new byte[40];
        BinaryPrimitives.WriteInt32LittleEndian(pack, 1);
        BinaryPrimitives.WriteInt32LittleEndian(pack.AsSpan(4), 8);
        BinaryPrimitives.WriteInt32LittleEndian(pack.AsSpan(8), 16);
        pack[12] = 8;
        BinaryPrimitives.WriteInt32LittleEndian(pack.AsSpan(16), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(pack.AsSpan(24), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(pack.AsSpan(26), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(pack.AsSpan(28), 0x801f);
        BinaryPrimitives.WriteUInt16LittleEndian(pack.AsSpan(30), 0x0000);
        pack[39] = 165;
        uint digest = pack.Skip(28).Take(4).Aggregate(2166136261u, (hash, value) => unchecked((hash ^ value) * 16777619u));

        var exact = BattleEnemyVariantPalettes.ApplyPack(pack, [new(4, digest, [0x001f, 0x8001])]);
        var fallback = BattleEnemyVariantPalettes.ApplyPack(pack, []);
        Assert.Equal("1F000180", Convert.ToHexString(exact.AsSpan(28, 4)));
        Assert.Equal("00FC0000", Convert.ToHexString(fallback.AsSpan(28, 4)));
        Assert.Equal(pack[39], exact[39]);
        Assert.Equal(pack[39], fallback[39]);
        Assert.Equal("1F800000", Convert.ToHexString(pack.AsSpan(28, 4)));
    }
}
