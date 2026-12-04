using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeEquipmentStatBonusesTests
{
    [Fact]
    public void EquipmentLookupUsesTheFirstMatchingRowAndLeavesTableValidationSeparate()
    {
        NativeEquipmentStatBonuses bonuses = new([
            new(1, 2, NativeEquipmentBonusStat.Speed, 3),
            new(0, 1, NativeEquipmentBonusStat.Speed, 4),
            new(0, 2, NativeEquipmentBonusStat.Spirit, 5),
            new(0, 2, NativeEquipmentBonusStat.Speed, 8),
            new(0, 2, NativeEquipmentBonusStat.Speed, 9)
        ]);
        Assert.Equal(8, bonuses.Bonus(0, 2, NativeEquipmentBonusStat.Speed));
        Assert.Equal(0, bonuses.Bonus(0, 2, NativeEquipmentBonusStat.Luck));
        Assert.Throws<InvalidDataException>(bonuses.Validate);

        NativeEquipmentStatBonuses uninitialized = new(default);
        Assert.Equal(0, uninitialized.Bonus(0, null, NativeEquipmentBonusStat.Speed));
        Assert.Throws<NullReferenceException>(() => uninitialized.Bonus(0, 2, NativeEquipmentBonusStat.Speed));
        Assert.Throws<InvalidDataException>(uninitialized.Validate);
    }

    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_GAME_DIR")]
    public void Equipment_bonuses_use_the_equipped_weapon_without_changing_growth_banks(string installationVariable)
    {
        string? directory = Environment.GetEnvironmentVariable(installationVariable);
        Assert.SkipUnless(Directory.Exists(directory), "Configure the corresponding installed game.");
        using GameAssets game = new(directory!);
        using BattleAssets battle = new(directory!);
        NativeCharacterVitals stock = game.ReadNewGameCharacterVitals();
        const byte row = 0;
        stock.Records[row] = stock.Records[row] with { Weapon = 2, Junction = stock.Records[row].Junction.Reset() };
        NativeEquipmentStatBonuses bonuses = new([
            new(0, 2, NativeEquipmentBonusStat.HitPoints, 200),
            new(0, 2, NativeEquipmentBonusStat.Vitality, 10),
            new(0, 2, NativeEquipmentBonusStat.Speed, 8),
            new(2, 14, NativeEquipmentBonusStat.Spirit, 23)
        ]);
        bonuses.Validate();
        NativeCharacterVitals selected = stock.DeepCopy() with { Definitions = stock.Definitions with { EquipmentStatBonuses = bonuses } };
        NativeCharacterVital character = selected.Records[row];
        BattleNativePlayerStatRules owned = battle.ReadPlayerNativeStatRules(selected, row);
        BattleNativePlayerStatRules restored = JsonSerializer.Deserialize<BattleNativePlayerStatRules>(JsonSerializer.SerializeToUtf8Bytes(owned))!;
        BattleNativePlayerStatistics actual = restored.Project(selected.GetMagicInventory(row), character.Growth);
        BattleNativePlayerStatistics baseline = battle.ReadPlayerNativeStatRules(stock, row).Project(stock.GetMagicInventory(row), stock.Records[row].Growth);
        Assert.Equal(baseline.MaximumHp + 200, actual.MaximumHp);
        Assert.Equal(baseline.Vitality + 10, actual.Vitality);
        Assert.Equal(baseline.Speed + 8, actual.Speed);
        Assert.Equal(baseline.Strength, actual.Strength);
        Assert.Equal(baseline.Spirit, actual.Spirit);
        Assert.Equal(actual.MaximumHp, selected.GetMagicMaximumHitPoints(row));
        Assert.Equal(actual.MaximumHp, selected.Definitions.CharacterMaximum(character));
        Assert.True(stock.Records[row].Growth.SameSources(character.Growth));
        Assert.Equal(stock.Records[row].StatBonuses, character.StatBonuses);
        Assert.Equal(stock.Records[row].HitPointBonus, character.HitPointBonus);

        BattleNativePlayerStatistics otherWeapon = battle.ReadPlayerNativeStatRules(selected, row, weaponId: 1).Project(selected.GetMagicInventory(row), character.Growth);
        Assert.Equal(baseline.MaximumHp, otherWeapon.MaximumHp);
        Assert.Equal(baseline.Vitality, otherWeapon.Vitality);
        Assert.Equal(baseline.Speed, otherWeapon.Speed);

        const byte independent = 2;
        selected.Records[independent] = selected.Records[independent] with { Weapon = 14, Junction = selected.Records[independent].Junction.Reset() };
        stock.Records[independent] = selected.Records[independent];
        BattleNativePlayerStatistics extra = battle.ReadPlayerNativeStatRules(selected, independent).Project(selected.GetMagicInventory(independent), selected.Records[independent].Growth);
        BattleNativePlayerStatistics ordinary = battle.ReadPlayerNativeStatRules(stock, independent).Project(stock.GetMagicInventory(independent), stock.Records[independent].Growth);
        Assert.Equal(ordinary.Spirit + 23, extra.Spirit);
    }
}
