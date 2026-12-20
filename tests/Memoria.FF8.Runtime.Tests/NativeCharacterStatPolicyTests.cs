using System.Collections.Immutable;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed partial class NativePlayerJunctionStatTests
{
    private static NativeCharacterStatPolicy StatPolicy()
    {
        return new(0, 10, Enumerable.Repeat(new NativeJunctionScale(1, 2), 9).ToImmutableArray(), 100, 1, 2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void PolicyScalesTheEarnedJunctionBonusAtTheEffectiveLevel(int slot)
    {
        BattleNativePlayerStatRules native = Rules(slot) with { LevelBasedStatBonuses = true, Abilities = 65 | 66u << 8 };
        NativeCharacterStatPolicy policy = StatPolicy();
        policy = policy with { JunctionScales = policy.JunctionScales.SetItem(slot, new(48_000_000, 60_000_000)) };
        BattleNativePlayerStatRules rules = native with { Level = 40, SavedDefinitions = native.SavedDefinitions with { StatPolicies = [policy] } };
        BattleNativeCharacterGrowth growth = new(0, [0, 0, 0, 0, 0, 0]);
        int[] expected = Values(native.Project([], growth));
        int nativeBonus = slot == 0 ? 8 * 50 : (10 + slot) * 50 / 100;
        expected[slot] += nativeBonus * 4 / 5;
        if (slot == 5)
        {
            expected[6] = expected[5] / 4;
        }
        Assert.Equal(expected, Values(rules.Project([new(1, 50)], growth)));
        Assert.Equal(10, rules.EffectiveLevel);
        Assert.Equal(4, (rules with { Level = 4 }).EffectiveLevel);
        Assert.Equal(40, rules.Level);
    }

    [Fact]
    public void LargeJunctionBoostsRespectNativeCapsAndInvalidScalesFailValidation()
    {
        BattleNativePlayerStatRules native = Rules(0);
        NativeCharacterStatPolicy policy = StatPolicy() with { JunctionScales = [.. Enumerable.Repeat(new NativeJunctionScale(99_990_000, 10_000), 9)] };
        NativeStatDefinitions definitions = native.SavedDefinitions with { StatPolicies = [policy], MagicHitPoints = native.SavedDefinitions.MagicHitPoints.SetItem(1, 255) };
        definitions.Validate();
        Assert.Equal(9999, definitions.CharacterMaximum(0, 10, 0, 1, 100, 0));
        Assert.Throws<InvalidDataException>(() => (definitions with { StatPolicies = [policy, policy] }).Validate());
        NativeCharacterStatPolicy invalid = policy with { JunctionScales = policy.JunctionScales.SetItem(8, new(1, 0)) };
        Assert.Throws<InvalidDataException>(() => (definitions with { StatPolicies = [invalid] }).Validate());
    }

    [Fact]
    public void ConsumingStockRecomputesHpWithTheLevelCapAndKeepsRealExperienceGrowth()
    {
        BattleNativePlayerStatRules original = Rules(0);
        NativeStatDefinitions definitions = original.SavedDefinitions with { StatPolicies = [StatPolicy()], CapStatJunctionStockAtLevel = true, JunctionFullStockAt = 5 };
        NativeCharacterVitals party = MagicSystemFixture.Create() with { Definitions = definitions, LevelBasedStatBonuses = true };
        uint abilities = 65 | 66u << 8;
        party.Records[0] = party.Records[0] with
        {
            Experience = NativeStatDefinitions.ExperienceForLevel(40, definitions.Characters[0]),
            Junction = party.Records[0].Junction with { Abilities = abilities }
        };
        party = MagicJunctionPolicy.Assign(MagicSystemFixture.Stock(party, 0, 1, 5), 0, 0, 1);
        BattleNativePlayerStatRules rules = original with { SavedDefinitions = definitions, Level = 40, Abilities = abilities, LevelBasedStatBonuses = true };
        Assert.Equal(40, party.CharacterLevel(party.Records[0]));
        Assert.Equal(10, party.EffectiveStatLevel(party.Records[0]));
        Assert.Equal(9, party.EffectiveGrowth(party.Records[0]).StatBonuses[0]);
        Assert.Equal(907, party.GetMagicMaximumHitPoints(0));
        Assert.Equal(907, definitions.CharacterMaximum(party.Records[0], true));
        Assert.Equal(907, rules.Project(party.GetMagicInventory(0), party.Records[0].Growth).MaximumHp);
        party.Records[0] = party.Records[0] with { HitPoints = new(907, 907) };
        NativeCharacterVitals reserved = MagicCastingService.Reserve(party, 0, 1, MagicCastContext.Battle, "cast");
        NativeCharacterVitals after = MagicCastingService.Commit(reserved, "cast");
        Assert.Equal(5, party.GetMagicCount(0, 1));
        Assert.Equal(4, after.GetMagicCount(0, 1));
        Assert.Equal(new NativeHpWord(883, 883), after.Records[0].HitPoints);
        Assert.Equal(883, rules.Project(after.GetMagicInventory(0), after.Records[0].Growth).MaximumHp);
        NativeBattleExperienceDefinition experience = new(party.KernelSha256, [.. new uint[20]]);
        NativeCharacterVitals leveled = after.AwardBattleExperience(new Dictionary<byte, ushort> { [0] = 1000 }, new Dictionary<byte, ushort>(), experience);
        Assert.Equal(41, leveled.CharacterLevel(leveled.Records[0]));
        Assert.Equal(883, leveled.GetMagicMaximumHitPoints(0));
        Assert.Equal(party.Records[0].Junction, leveled.Records[0].Junction);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(50, 4)]
    [InlineData(67, 6)]
    [InlineData(100, 9)]
    public void OffensiveBonusScalesOnlyEquippedStrengthAndMagicAtTheEffectiveLevel(int percent, int bonus)
    {
        BattleNativePlayerStatRules native = Rules(0);
        NativeCharacterStatPolicy policy = StatPolicy() with { OffensiveBonusPercent = percent };
        NativeStatDefinitions definitions = native.SavedDefinitions with { StatPolicies = [policy] };
        NativeCharacterVitals party = MagicSystemFixture.Create() with { Definitions = definitions, LevelBasedStatBonuses = true };
        NativeStatBonusSources sources = new([
            new(NativeStatBonusSources.LevelUp, 600, [20, 21, 22, 23, 0, 0]),
            new(NativeStatBonusSources.Items, 10, [3, 2, 0, 0, 5, 6]),
            new(NativeStatBonusSources.Devour, 20, [0, 0, 5, 4, 0, 0])
        ]);
        uint abilities = 66 | 67u << 8 | 68u << 16 | 69u << 24;
        NativeCharacterVital character = party.Records[0].WithBonusSources(sources) with
        {
            Experience = NativeStatDefinitions.ExperienceForLevel(40, definitions.Characters[0]),
            Junction = party.Records[0].Junction with { Abilities = abilities }
        };
        BattleNativePlayerStatRules rules = native with { Level = 40, SavedDefinitions = definitions, Abilities = abilities, LevelBasedStatBonuses = true };
        BattleNativeCharacterGrowth expected = new(30, [(byte)(3 + bonus), 11, (byte)(5 + bonus), 13, 5, 6]);
        Assert.Equal(expected.StatBonuses.AsSpan(), party.EffectiveGrowth(character).StatBonuses.AsSpan());
        Assert.Equal(Values(native.Project([], expected)), Values(rules.Project([], character.Growth)));
        Assert.Equal(Values(native.Project([], sources.Total())), Values((rules with { LevelBasedStatBonuses = false }).Project([], character.Growth)));
        Assert.Equal(sources.Total().StatBonuses.AsSpan(), (party with { LevelBasedStatBonuses = false }).EffectiveGrowth(character).StatBonuses.AsSpan());
        foreach (int ability in new[] { 66, 68 })
        {
            Assert.Equal(percent / 100m, BattleNativeCharacterGrowth.LevelBonusPerLevel(ability, policy));
            Assert.Equal(bonus, BattleNativeCharacterGrowth.LevelBonus(ability, rules.EffectiveLevel, policy));
        }
        Assert.Equal(270, BattleNativeCharacterGrowth.LevelBonus(65, rules.EffectiveLevel, policy));
    }

    [Fact]
    public void OffensiveBonusDefaultsToFullAndRejectsOutOfRangePercentages()
    {
        BattleNativePlayerStatRules native = Rules(0) with { LevelBasedStatBonuses = true, Abilities = 66 | 68u << 8 };
        NativeCharacterStatPolicy policy = StatPolicy();
        BattleNativePlayerStatRules rules = native with { SavedDefinitions = native.SavedDefinitions with { StatPolicies = [policy] } };
        BattleNativeCharacterGrowth growth = new(0, [0, 0, 0, 0, 0, 0]);
        Assert.Equal(100, policy.OffensiveBonusPercent);
        Assert.Equal(Values(native.Project([], growth)), Values(rules.Project([], growth)));
        Assert.Throws<InvalidDataException>(() => (native.SavedDefinitions with { StatPolicies = [policy with { OffensiveBonusPercent = -1 }] }).Validate());
        Assert.Throws<InvalidDataException>(() => (native.SavedDefinitions with { StatPolicies = [policy with { OffensiveBonusPercent = 101 }] }).Validate());
    }

    [Theory]
    [InlineData(true, 41, 33)]
    [InlineData(false, 59, 45)]
    public void OffensivePercentageCanTargetOnlyTheCurveAndOnlyPositiveWeaponUpgradesAreScaled(bool baseOnly, int strength, int magic)
    {
        BattleNativePlayerStatRules native = Rules(1);
        NativeCharacterStatPolicy policy = StatPolicy() with { WeaponUpgradePercent = 25, BaseOnlyOffensivePercent = baseOnly };
        NativeEquipmentStatBonuses equipment = new([
            new(0, 0, NativeEquipmentBonusStat.Strength, 2),
            new(0, 1, NativeEquipmentBonusStat.Strength, 10),
            new(0, 0, NativeEquipmentBonusStat.Magic, 8),
            new(0, 1, NativeEquipmentBonusStat.Magic, 4),
            new(0, 0, NativeEquipmentBonusStat.HitPoints, 100),
            new(0, 1, NativeEquipmentBonusStat.HitPoints, 300)
        ]);
        BattleNativePlayerStatRules rules = native with
        {
            SavedDefinitions = native.SavedDefinitions with { StatPolicies = [policy], EquipmentStatBonuses = equipment },
            InitialWeaponRecord = native.WeaponRecord,
            WeaponRecord = native.WeaponRecord.SetItem(8, 22).SetItem(7, 180),
            EquippedWeapon = 1,
            PassiveRecords = native.PassiveRecords.SetItem(0, [0, 0, 0, 0, 0, 1, 80, 0]).SetItem(1, [0, 0, 0, 0, 0, 3, 80, 0]),
            Abilities = 39 | 40u << 8,
            MagicJunctions = native.MagicJunctions.SetItem(3, 2),
            MagicRecords = native.MagicRecords.SetItem(2, native.MagicRecords[1])
        };
        BattleNativePlayerStatistics actual = rules.Project([new(1, 100), new(2, 100)], new(0, [3, 0, 5, 0, 0, 0]));
        Assert.Equal(strength, actual.Strength);
        Assert.Equal(magic, actual.Magic);
        Assert.Equal(180, actual.Hit);
        Assert.Equal(747, actual.MaximumHp);
        Assert.Throws<InvalidDataException>(() => (rules with { InitialWeaponRecord = default }).Validate());
    }

    [Fact]
    public void InactiveDefenseSlotsRetainTheirAssignmentsAndResumeWhenThePolicyEnds()
    {
        BattleNativePlayerStatRules native = Rules(11);
        NativeStatDefinitions definitions = native.SavedDefinitions with { StatPolicies = [StatPolicy()] };
        NativeCharacterVitals party = MagicSystemFixture.Create() with { Definitions = definitions };
        ImmutableArray<byte> magic = native.MagicRecords[1].SetItem(34, 1).SetItem(35, 20).SetItem(37, 20).SetItem(40, 1);
        ImmutableArray<ImmutableArray<byte>> spells = native.MagicRecords;
        foreach ((int slot, int spell) in new[] { (11, 1), (12, 2), (15, 3), (16, 4), (17, 5) })
        {
            spells = spells.SetItem(spell, magic);
            party = MagicJunctionPolicy.Assign(MagicSystemFixture.Stock(party, 0, spell, 100), 0, slot, spell);
        }
        NativeCharacterVitals reconciled = MagicJunctionPolicy.Reconcile(party, out MagicJunctionChange[] removed);
        Assert.Empty(removed);
        Assert.True(reconciled.JunctionMagicSlotAvailable(0, 12));
        Assert.False(reconciled.IsJunctionSlotEffective(0, 12));
        Assert.True(reconciled.IsJunctionSlotEffective(0, 16));
        Assert.False(reconciled.IsJunctionSlotEffective(0, 17));
        NativeCharacterVital character = reconciled.Records[0];
        IReadOnlyList<NativeMagicStock> stock = reconciled.GetMagicInventory(0);
        BattleNativePlayerStatRules limited = native with { SavedDefinitions = definitions, MagicRecords = spells, MagicJunctions = [.. character.Junction.MagicJunctions], NativeStatusPassiveFlags = 0 };
        Assert.Equal(820, limited.Project(stock, character.Growth).ElementDefenses[0]);
        Assert.Equal(140, limited.ProjectStatusResistances(stock)[0]);
        BattleNativePlayerStatRules restored = limited with { SavedDefinitions = native.SavedDefinitions };
        Assert.Equal(840, restored.Project(stock, character.Growth).ElementDefenses[0]);
        Assert.Equal(160, restored.ProjectStatusResistances(stock)[0]);
        Assert.Equal(party.Records[0].Junction, character.Junction);
    }

    [Fact]
    public void PoliciesAreTransientAndLeaveOtherCharactersOnNativeHitAndEvasionRules()
    {
        BattleNativePlayerStatRules native = Rules(7);
        native = native with { SavedDefinitions = native.SavedDefinitions with { CapStatJunctionStockAtLevel = true }, MagicJunctions = native.MagicJunctions.SetItem(6, 2), MagicRecords = native.MagicRecords.SetItem(2, native.MagicRecords[1]) };
        BattleNativePlayerStatRules rules = native with { InitialWeaponRecord = native.WeaponRecord, SavedDefinitions = native.SavedDefinitions with { StatPolicies = [StatPolicy()] } };
        NativeMagicStock[] stock = [new(1, 100), new(2, 100)];
        BattleNativeCharacterGrowth growth = new(0, [0, 0, 0, 0, 0, 0]);
        BattleNativePlayerStatistics projected = rules.Project(stock, growth);
        Assert.Equal(100, projected.Hit);
        Assert.Equal(13, projected.Evasion);
        BattleNativePlayerStatistics unaffected = (rules with { CharacterId = 1 }).Project(stock, growth);
        Assert.Equal(117, unaffected.Hit);
        Assert.Equal(29, unaffected.Evasion);
        Assert.Equal(JsonSerializer.Serialize(native), JsonSerializer.Serialize(rules));
        BattleNativePlayerStatRules restored = JsonSerializer.Deserialize<BattleNativePlayerStatRules>(JsonSerializer.Serialize(rules))!;
        Assert.Equal(Values(unaffected), Values(restored.Project(stock, growth)));
    }
}
