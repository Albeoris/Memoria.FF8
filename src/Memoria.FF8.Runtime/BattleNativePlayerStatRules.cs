using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed record BattleNativePlayerStatistics(ushort MaximumHp, int Strength, int Vitality, int Magic, int Spirit, int Speed, int Luck, int Hit, int Evasion, ImmutableArray<int> ElementDefenses, int ElementAttack, int ElementAttackPercent);

/// <summary>Immutable original inputs for495960 and the496xxx player-stat consumers.</summary>
public sealed record BattleNativePlayerStatRules(int CharacterId, int Level, ImmutableArray<byte> CharacterRecord, ImmutableArray<byte> WeaponRecord, ImmutableArray<ImmutableArray<byte>> MagicRecords, ImmutableArray<ImmutableArray<byte>> PassiveRecords, ImmutableArray<byte> MagicJunctions, uint Abilities, NativeStatDefinitions SavedDefinitions)
{
    public static ReadOnlySpan<int> StatusDefenseIndices => [0, 1, 2, 3, 4, 5, 6, 8, 10, 11, 17, 22, 23];

    public bool LevelBasedStatBonuses { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public ImmutableArray<byte> InitialWeaponRecord { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public int EffectiveLevel => SavedDefinitions.EffectiveStatLevel(CharacterId, Level);

    public uint? NativeStatusPassiveFlags { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public byte? EquippedWeapon { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<int> GuardianForceElementalDefense { get; init; }

    public void Validate()
    {
        if (CharacterId is < 0 or > 10 || Level is < 1 or > GameplayLevelRules.HighestLevel || CharacterRecord.IsDefault || CharacterRecord.Length != 36 || WeaponRecord.IsDefault || WeaponRecord.Length != 12 || MagicRecords.IsDefault || MagicRecords.Length is < NativeMagicStock.OriginalKernelRecordCount or > NativeMagicStock.MaximumKernelRecordCount || MagicRecords.Any(record => record.IsDefault || record.Length != 60) || PassiveRecords.IsDefault || PassiveRecords.Length != 19 || PassiveRecords.Any(record => record.IsDefault || record.Length != 8) || MagicJunctions.IsDefault || MagicJunctions.Length != 20 || MagicJunctions.Take(19).Any(spell => spell > NativeMagicStock.MaximumSpellId || spell >= MagicRecords.Length))
        {
            throw new InvalidDataException("Native player statistic rules require complete original records and saved junction inputs.");
        }
        SavedDefinitions.Validate();
        if (SavedDefinitions.FindStatPolicy(CharacterId) is { WeaponUpgradePercent: < 100 } && (InitialWeaponRecord.IsDefault || InitialWeaponRecord.Length != 12))
        {
            throw new InvalidDataException("Weapon upgrade scaling requires the character's initial weapon record.");
        }
        if (!GuardianForceElementalDefense.IsDefault && (SavedDefinitions.ElementalDefense is null || GuardianForceElementalDefense.Length != NativeElementalDefenseTable.ElementCount || GuardianForceElementalDefense.Any(value => value is < 16 * short.MinValue or > 16 * short.MaxValue)))
        {
            throw new InvalidDataException("Guardian Force elemental defense requires one signed contribution per element.");
        }
    }

    public BattleNativePlayerStatistics Project(IReadOnlyList<NativeMagicStock> stocks, BattleNativeCharacterGrowth growth)
    {
        Validate();
        growth.Validate();
        NativeCharacterStatPolicy? policy = SavedDefinitions.FindStatPolicy(CharacterId);
        int level = EffectiveLevel;
        growth = growth.Effective(LevelBasedStatBonuses, level, Abilities, SavedDefinitions.SuppressedLevelUpBonusFlags, policy);
        int Quantity(int spell) => JunctionQuantity(stocks, spell);
        int JunctionBonus(int slot)
        {
            int spell = MagicJunctions[slot];
            return SavedDefinitions.ProjectStatJunctionBonus(CharacterId, slot, MagicRecords[spell][23 + slot], StockQuantity(stocks, spell), level);
        }
        int Percentage(int selector)
        {
            int percent = 100;
            for (int slot = 0; slot < 4; slot++)
            {
                int ability = (byte)(Abilities >> (8 * slot));
                if (ability is >= 39 and < 58)
                {
                    ImmutableArray<byte> passive = PassiveRecords[ability - 39];
                    if (passive[5] == selector)
                    {
                        percent += passive[6];
                    }
                }
                else if (SavedDefinitions.FindAbilityExtension(ability) is { Kind: NativeGuardianForceAbilityKind.Stat } extension && extension.Parameter == selector)
                {
                    percent += extension.Value;
                }
            }
            return unchecked((byte)percent);
        }
        int Stat(int kind, int curve, int bonus)
        {
            ReadOnlySpan<byte> data = CharacterRecord.AsSpan().Slice(curve, 4);
            if (data[1] == 0 || data[3] == 0)
            {
                throw new InvalidDataException("Native character stat curve has a zero divisor.");
            }
            int baseValue = kind is 5 or 8 ? level * data[0] + level / data[1] - level / data[3] + data[2] : (data[2] + level * data[0] / 10 + level / data[1] - level * level / data[3] / 2) / 4;
            int weaponBonus = kind == 1 ? WeaponRecord[8] : 0;
            if (kind == 1 && policy is { WeaponUpgradePercent: < 100 })
            {
                weaponBonus = policy.ProjectWeaponBonus(weaponBonus, InitialWeaponRecord[8]);
            }
            int equippedBonus = SavedDefinitions.ProjectEquipmentBonus(CharacterId, EquippedWeapon, (NativeEquipmentBonusStat)kind);
            int percentage = Percentage(kind);
            if (policy is { BaseOnlyOffensivePercent: true } && kind is 1 or 3)
            {
                baseValue = baseValue * percentage / 100;
                percentage = 100;
            }
            int value = (int)Math.Min(255, (long)JunctionBonus(kind) + growth.StatBonuses[bonus] + baseValue + weaponBonus + equippedBonus);
            if (level > GameplayLevelRules.DefaultMaximumLevel)
            {
                value = Math.Max(0, value);
            }
            return Math.Min(255, value * percentage / 100);
        }
        int speed = Stat(5, 28, 4);
        int hit = (int)Math.Min(255, Math.Min(255, WeaponRecord[7] + (long)JunctionBonus(7)) * Percentage(7) / 100);
        int luck = Stat(8, 32, 5);
        int baseEvasion = SavedDefinitions.EvasionRule?.Project(level, speed, luck, CharacterRecord[11]) ?? (speed >> 2);
        int evade = (int)Math.Min(255, Math.Min(255, baseEvasion + (long)JunctionBonus(6)) * Percentage(6) / 100);
        ImmutableArray<int> defenses = ProjectElementalDefense(stocks);
        int elementSpell = MagicJunctions[9];
        byte hpSpell = MagicJunctions[0];
        ushort maximumHp = SavedDefinitions.CharacterMaximum(CharacterId, level, growth.HitPointBonus, hpSpell, StockQuantity(stocks, hpSpell), Abilities, EquippedWeapon);
        return new BattleNativePlayerStatistics(maximumHp, Stat(1, 12, 0), Stat(2, 16, 1), Stat(3, 20, 2), Stat(4, 24, 3), speed, luck, hit, evade, defenses, MagicRecords[elementSpell][32], MagicRecords[elementSpell][33] * Quantity(elementSpell) / 100);
    }

    private ImmutableArray<int> ProjectElementalDefense(IReadOnlyList<NativeMagicStock> stocks)
    {
        NativeElementalDefenseTable? table = SavedDefinitions.ElementalDefense;
        NativeElementalDefenseRow? character = table?.FindCharacter(CharacterId);
        int[] defenses = new int[NativeElementalDefenseTable.ElementCount];
        for (int element = 0; element < defenses.Length; element++)
        {
            defenses[element] = 800 + (character?.Percentages[element] ?? 0) + (GuardianForceElementalDefense.IsDefault ? 0 : GuardianForceElementalDefense[element]);
        }
        int slots = SavedDefinitions.FindStatPolicy(CharacterId)?.ElementDefenseSlots ?? 4;
        for (int slot = 11; slot < 11 + slots; slot++)
        {
            int spell = MagicJunctions[slot];
            int quantity = table is null ? JunctionQuantity(stocks, spell) : StockQuantity(stocks, spell);
            NativeElementalDefenseRow? selected = table?.FindSpell(spell);
            ImmutableArray<byte> magic = MagicRecords[spell];
            for (int element = 0; element < defenses.Length; element++)
            {
                int percentage = selected?.Percentages[element] ?? ((magic[34] & (1 << element)) == 0 ? 0 : magic[35]);
                defenses[element] += percentage * quantity / 100;
            }
        }
        for (int element = 0; element < defenses.Length; element++)
        {
            defenses[element] = Math.Clamp(defenses[element], 0, 1000);
        }
        return [.. defenses];
    }

    public BattleNativeAction ProjectAttack(BattleNativeAction source, IReadOnlyList<NativeMagicStock> stocks, BattleNativePlayerStatistics statistics)
    {
        int spellId = MagicJunctions[10];
        int quantity = JunctionQuantity(stocks, spellId);
        ImmutableArray<byte> spell = MagicRecords[spellId];
        return source with { Hit = checked((byte)statistics.Hit), Element = checked((byte)statistics.ElementAttack), ElementPercent = checked((byte)statistics.ElementAttackPercent), StatusAttack = checked((byte)(100 + spell[36] * quantity / 100)) };
    }

    public ImmutableArray<byte> ProjectStatusResistances(IReadOnlyList<NativeMagicStock> stocks)
    {
        Validate();
        uint passiveFlags = NativeStatusPassiveFlags ?? throw new NotSupportedException("Native player status projection requires its original equipped character-ability flags.");
        byte[] defense = new byte[13];
        int slots = SavedDefinitions.FindStatPolicy(CharacterId)?.StatusDefenseSlots ?? 4;
        for (int bit = 0; bit < defense.Length; bit++)
        {
            int total = 100;
            for (int slot = 15; slot < 15 + slots; slot++)
            {
                int spellId = MagicJunctions[slot];
                ImmutableArray<byte> spell = MagicRecords[spellId];
                int enabled = spell[40] | spell[41] << 8;
                int quantity = JunctionQuantity(stocks, spellId);
                if ((enabled & (1 << bit)) != 0)
                {
                    total += spell[37] * quantity / 100;
                }
            }
            defense[bit] = (byte)Math.Min(200, total);
        }
        byte[] resistance = Enumerable.Repeat((byte)100, 40).ToArray();
        ReadOnlySpan<int> indices = StatusDefenseIndices;
        for (int index = 0; index < indices.Length; index++)
        {
            resistance[indices[index]] = defense[index];
        }
        resistance[20] = defense[2];
        if ((passiveFlags & 0x8000) != 0)
        {
            resistance[10] = 200;
            resistance[11] = 200;
        }
        if ((passiveFlags & 0x80000) != 0)
        {
            foreach (int index in new[] { 0, 1, 2, 3, 4, 5, 6, 8, 10, 11, 17, 18, 20, 22, 23, 24, 32 })
            {
                resistance[index] = 200;
            }
        }
        return resistance.ToImmutableArray();
    }

    private int JunctionQuantity(IReadOnlyList<NativeMagicStock> stocks, int spell)
    {
        return SavedDefinitions.ProjectJunctionQuantity(StockQuantity(stocks, spell));
    }

    private static int StockQuantity(IReadOnlyList<NativeMagicStock> stocks, int spell)
    {
        return spell == 0 ? 0 : stocks.FirstOrDefault(stock => stock.SpellId == spell)?.Count ?? 0;
    }
}
