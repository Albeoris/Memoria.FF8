using System.Buffers.Binary;
using Memoria.FF8.Assets;

namespace Memoria.FF8.Mods.Tests;

public sealed class BattleEnemyVariantModsTests
{
    [Fact]
    public void ReadsReviewedEnemyVariantRulesAndRejectsDuplicateSelection()
    {
        var rules = BattleEnemyVariantMods.ReadRules("""
            chance_base;0.5
            chance_per_luck;0.05
            chance_max;5
            xp_percent;300
            ap_percent;200
            drop_rate_percent;150
            mug_rate_percent;125
            drop_weights;96;80;48;32
            mug_weights;96;80;48;32
            force;0
            can_be_shiny;2;3
            can_be_shiny;4
            no_shiny_encounter;29
            """u8);
        Assert.Equal(0.5, rules.Chance(0));
        Assert.Equal(1, rules.Chance(10));
        Assert.Equal(5, rules.Chance(90));
        Assert.Equal([2, 3, 4], rules.EligibleModels.ToArray());
        Assert.Equal(29, Assert.Single(rules.ExcludedFormations));
        Assert.Throws<InvalidDataException>(() => BattleEnemyVariantMods.ReadRules("can_be_shiny;2;2"u8));
        Assert.Throws<InvalidDataException>(() => BattleEnemyVariantMods.ReadRules("chance_base;NaN\ncan_be_shiny;2"u8));
    }

    [Fact]
    public void ReadsACompletePaletteBankWithLittleEndianColors()
    {
        byte[] source = new byte[24];
        "SHNY"u8.CopyTo(source);
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(12), 4);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(14), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(16), 0x12345678);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(20), 0x1234);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(22), 0xabcd);
        var row = Assert.Single(BattleEnemyVariantMods.ReadPalettes(source));
        Assert.Equal(4, row.Model);
        Assert.Equal(0x12345678u, row.SourcePaletteDigest);
        Assert.Equal([0x1234, 0xabcd], row.Colors.ToArray());
        Assert.Throws<InvalidDataException>(() => BattleEnemyVariantMods.ReadPalettes(source.AsSpan(0, 23)));
        Assert.Throws<InvalidDataException>(() => BattleEnemyVariantMods.ReadPalettes([.. source, 0]));
        var rules = BattleEnemyVariantMods.ReadRules("can_be_shiny;4"u8);
        Assert.Throws<InvalidDataException>(() => new BattleEnemyVariantResources(rules, [row, row], new string('A', 64)).Validate());
    }
}
