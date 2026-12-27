using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeMagicStock([property: JsonRequired] byte SpellId, [property: JsonRequired] byte Count)
{
    // Both Draw point records and enemy Draw distinguish spells using six bits.
    public const int MaximumSpellId = 63;
    public const int OriginalKernelRecordCount = 57;
    public const int MaximumKernelRecordCount = byte.MaxValue + 1;
}
public sealed record NativeStatCurve([property: JsonRequired] byte ExperienceStep, [property: JsonRequired] byte ExperienceFraction, [property: JsonRequired] byte HitPointLinear, [property: JsonRequired] byte HitPointDivisor, [property: JsonRequired] byte HitPointConstant);
public sealed record NativeStatModifier([property: JsonRequired] byte Flags, [property: JsonRequired] byte Selector, [property: JsonRequired] byte Percentage);
public sealed record NativeGuardianForceLearnedBank([property: JsonRequired] ulong Low, [property: JsonRequired] ulong High)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ulong ExtendedLow { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ulong ExtendedHigh { get; init; }

    public bool Has(int ability)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ability);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(ability, NativeGuardianForceAbilityExtension.EndAbility);
        ulong word = (ability / 64) switch
        {
            0 => Low,
            1 => High,
            2 => ExtendedLow,
            _ => ExtendedHigh
        };
        return (word & (1UL << (ability & 63))) != 0;
    }

    public NativeGuardianForceLearnedBank Add(int ability)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ability);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(ability, NativeGuardianForceAbilityExtension.EndAbility);
        ulong bit = 1UL << (ability & 63);
        return (ability / 64) switch
        {
            0 => this with { Low = Low | bit },
            1 => this with { High = High | bit },
            2 => this with { ExtendedLow = ExtendedLow | bit },
            _ => this with { ExtendedHigh = ExtendedHigh | bit }
        };
    }
}
/// <summary>Native record bytes retained without assigning an unproved runtime meaning.</summary>
public sealed record NativeGuardianForceOpaqueBytes([property: JsonRequired] byte Byte16, [property: JsonRequired] byte Byte57, [property: JsonRequired] byte Byte58, [property: JsonRequired] byte Byte59);
public sealed record NativeGuardianForceVital([property: JsonRequired] uint Experience, [property: JsonRequired] byte Flags, [property: JsonRequired] ushort HitPoints, [property: JsonRequired] NativeGuardianForceLearnedBank LearnedBank, [property: JsonRequired] ushort? MaximumHitPoints, [property: JsonRequired] ImmutableArray<byte> AbilityProgress, [property: JsonRequired] byte Learning, [property: JsonRequired] uint ForgottenAbilities)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AutoSummonDisabled { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CustomName { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AwaitingName { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool MoveFindDisabled { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool EncHalfDisabled { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool EncNoneDisabled { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AlertDisabled { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RareItemDisabled { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ChronoGuardDisabled { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DeathGuardDisabled { get; init; }
    public NativeGuardianForceOpaqueBytes? NativeOpaqueBytes { get; init; }
    public GuardianForceProgression? Progression { get; init; }
    public GuardianForceCompatibilityProjection? LastProjection { get; init; }
    public bool HasLearnedAbility(int ability)
    {
        return Progression is null ? LearnedBank.Has(ability) : Progression.Abilities.Any(entry => entry.Ability == ability && entry.Learned && !entry.Forgotten && entry.Active);
    }
    public ushort? KillCount { get; init; }
    public ushort? DeathCount { get; init; }
}

/// <summary>Immutable inputs decoded from the authenticated current kernel sections, not a cache of a saved character's identity-dependent maximum.</summary>
public sealed record NativeStatDefinitions([property: JsonRequired] ImmutableArray<NativeStatCurve> Characters, [property: JsonRequired] ImmutableArray<byte> MagicHitPoints, [property: JsonRequired] ImmutableArray<NativeStatModifier> CharacterPassives, [property: JsonRequired] ImmutableArray<NativeStatCurve> GuardianForces, [property: JsonRequired] ImmutableArray<NativeStatModifier> GuardianForceModifiers)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<NativeGuardianForceAbilityExtension> AbilityExtensions { get; init; }
    public NativeGuardianForceAbilityExtension? FindAbilityExtension(int id) => AbilityExtensions.IsDefaultOrEmpty ? null : AbilityExtensions.FirstOrDefault(entry => entry.Ability == id);

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<uint> CharacterStatusPassiveFlags { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? JunctionFullStockAt { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SuppressGuardianRestRecovery { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SuppressGuardianWalkingRecovery { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CapStatJunctionStockAtLevel { get; init; }

    [JsonIgnore]
    public ImmutableArray<NativeCharacterStatPolicy> StatPolicies { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BattleEvasionRule? EvasionRule { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RevivalParameters? Revival { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableDictionary<int, byte>? RevivalItems { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RequireFieldMagicForSpell { get; init; }
    [JsonIgnore]
    public bool InclusiveLowHitPointThreshold { get; init; }
    [JsonIgnore]
    public bool HideCurseInJunctionDefense { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public uint SuppressedLevelUpBonusFlags { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeEquipmentStatBonuses? EquipmentStatBonuses { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeElementalDefenseTable? ElementalDefense { get; init; }
    public int FieldMagicRevivalDivisor { get; init; } = 8;
    public int FieldItemRevivalDivisor { get; init; } = 8;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeHealingStatRule? HealingStat { get; init; }

    public int ProjectJunctionQuantity(int quantity)
    {
        return JunctionFullStockAt is int threshold && quantity >= threshold ? 100 : quantity;
    }

    public int ProjectStatJunctionQuantity(int quantity, int level)
    {
        int projected = ProjectJunctionQuantity(quantity);
        return CapStatJunctionStockAtLevel ? Math.Min(level, projected) : projected;
    }

    public NativeCharacterStatPolicy? FindStatPolicy(int characterId)
    {
        foreach (NativeCharacterStatPolicy policy in StatPolicies.AsSpan())
        {
            if (policy.CharacterId == characterId)
            {
                return policy;
            }
        }
        return null;
    }

    public int EffectiveStatLevel(int characterId, int level)
    {
        return FindStatPolicy(characterId) is { } policy ? Math.Min(level, policy.LevelCap) : level;
    }

    public int ProjectStatJunctionBonus(int characterId, int slot, int coefficient, int quantity, int level)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)slot, 8u);
        NativeCharacterStatPolicy? policy = FindStatPolicy(characterId);
        // Without a policy the original Hit and Eva paths use full-stock projection alone.
        int stock = policy is null && slot is 6 or 7 ? ProjectJunctionQuantity(quantity) : ProjectStatJunctionQuantity(quantity, EffectiveStatLevel(characterId, level));
        int bonus = coefficient * stock / (slot == 0 ? 1 : 100);
        return policy is null ? bonus : policy.JunctionScales[slot].Apply(bonus);
    }

    internal int ProjectEquipmentBonus(int characterId, byte? equippedWeapon, NativeEquipmentBonusStat stat)
    {
        if (EquipmentStatBonuses is null || equippedWeapon is null)
        {
            return 0;
        }
        int bonus = EquipmentStatBonuses.Bonus(characterId, equippedWeapon, stat);
        if (bonus == 0 || FindStatPolicy(characterId) is not { } policy)
        {
            return bonus;
        }
        int initial = EquipmentStatBonuses.Bonus(characterId, NativeCharacterStatPolicy.InitialWeaponId(characterId), stat);
        return policy.ProjectWeaponBonus(bonus, initial);
    }

    public uint EquippedStatusPassiveFlags(uint abilities)
    {
        uint result = 0;
        for (int slot = 0; slot < 4; slot++)
        {
            int ability = (byte)(abilities >> (slot * 8));
            if (ability is >= 58 and < 78)
            {
                if (CharacterStatusPassiveFlags.IsDefault || CharacterStatusPassiveFlags.Length != 20)
                {
                    throw new NotSupportedException("Movement recovery requires the original equipped character-ability flag definitions.");
                }
                result |= CharacterStatusPassiveFlags[ability - 58];
            }
            else if (FindAbilityExtension(ability) is { Kind: NativeGuardianForceAbilityKind.Character } extension)
            {
                result |= extension.Flags;
            }
        }
        return result;
    }

    public void Validate()
    {
        NativeCharacterStatPolicy.Validate(StatPolicies);
        EvasionRule?.Validate();
        Revival?.Validate();
        EquipmentStatBonuses?.Validate();
        ElementalDefense?.Validate();
        HealingStat?.Validate();
        NativeGuardianForceAbilityExtension.Validate(AbilityExtensions);
        if (FieldMagicRevivalDivisor is < 1 or > 16 || FieldItemRevivalDivisor is < 1 or > 16)
        {
            throw new InvalidDataException("Field revival HP divisors range from 1 to 16.");
        }
        if ((SuppressedLevelUpBonusFlags & ~BattleNativeCharacterGrowth.LevelUpAbilityBonusFlags) != 0)
        {
            throw new InvalidDataException("Level-up bonus suppression requires supported character ability flags.");
        }
        if (JunctionFullStockAt is < 1 or > 100)
        {
            throw new InvalidDataException("A junction full-stock threshold must be between 1 and 100.");
        }
        if (!CharacterStatusPassiveFlags.IsDefault && CharacterStatusPassiveFlags.Length != 20)
        {
            throw new InvalidDataException("Character status abilities require all twenty kernel flag records.");
        }
        if (Characters.IsDefault || Characters.Length != 11 || MagicHitPoints.IsDefault || MagicHitPoints.Length is < NativeMagicStock.OriginalKernelRecordCount or > NativeMagicStock.MaximumKernelRecordCount || CharacterPassives.IsDefault || CharacterPassives.Length != 19 || GuardianForces.IsDefault || GuardianForces.Length is < 16 or > NativeCharacterVitals.MaximumGuardianForceCount || GuardianForceModifiers.IsDefault || GuardianForceModifiers.Length != 9 || Characters.Concat(GuardianForces).Any(curve => curve is null || curve.HitPointDivisor == 0) || CharacterPassives.Concat(GuardianForceModifiers).Any(modifier => modifier is null))
        {
            throw new InvalidDataException("Native saved-stat definitions require the eleven character, magic, passive and sixteen GF kernel tables.");
        }
    }

    public static byte Level(uint experience, NativeStatCurve curve)
    {
        return checked((byte)Level(experience, curve, GameplayLevelRules.DefaultMaximumLevel));
    }

    public static int Level(uint experience, NativeStatCurve curve, int maximumLevel)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumLevel, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumLevel, GameplayLevelRules.HighestLevel);
        // The original level comparison reads the saved experience DWORD as signed.
        if (experience > int.MaxValue)
        {
            return 1;
        }
        int low = 1;
        int high = maximumLevel;
        while (low < high)
        {
            int middle = low + (high - low + 1) / 2;
            if (experience < ExperienceForLevel(middle, curve))
            {
                high = middle - 1;
            }
            else
            {
                low = middle;
            }
        }
        return low;
    }

    public static uint ExperienceForLevel(int level, NativeStatCurve curve)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(level, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(level, GameplayLevelRules.HighestLevel);
        int steps = level - 1;
        return (uint)(10 * steps * curve.ExperienceStep + steps * steps * curve.ExperienceFraction / 256);
    }

    public static uint ExperienceToNextLevel(uint experience, NativeStatCurve curve, int maximumLevel = GameplayLevelRules.DefaultMaximumLevel)
    {
        int level = Level(experience, curve, maximumLevel);
        if (level == maximumLevel)
        {
            return 0;
        }
        uint threshold = ExperienceForLevel(level + 1, curve);
        return threshold > experience ? threshold - experience : 0;
    }

    public ushort CharacterMaximum(NativeCharacterVital character, bool levelBasedStatBonuses = false, int maximumLevel = GameplayLevelRules.DefaultMaximumLevel)
    {
        NativeStatCurve curve = Characters[character.CharacterId];
        int level = EffectiveStatLevel(character.CharacterId, Level(character.Experience, curve, maximumLevel));
        byte spell = character.Junction.MagicJunctions[0];
        int quantity = spell == 0 ? 0 : character.MagicInventory.FirstOrDefault(stock => stock.SpellId == spell)?.Count ?? 0;
        return CharacterMaximum(character.CharacterId, level, character.Growth.Effective(levelBasedStatBonuses, level, character.Junction.Abilities, SuppressedLevelUpBonusFlags).HitPointBonus, spell, quantity, character.Junction.Abilities, character.Weapon);
    }

    public ushort CharacterMaximum(int characterId, int level, ushort hitPointBonus, byte spell, int quantity, uint abilities, byte? equippedWeapon = null)
    {
        NativeStatCurve curve = Characters[characterId];
        if (spell >= MagicHitPoints.Length)
        {
            throw new NotSupportedException("Native HP junction requires its actual magic kernel definition.");
        }
        level = EffectiveStatLevel(characterId, level);
        int equippedBonus = ProjectEquipmentBonus(characterId, equippedWeapon, NativeEquipmentBonusStat.HitPoints);
        int junctionBonus = ProjectStatJunctionBonus(characterId, 0, MagicHitPoints[spell], quantity, level);
        long baseMaximum = (long)junctionBonus + hitPointBonus + equippedBonus + curve.HitPointConstant + level * curve.HitPointLinear - 10 * level * level / curve.HitPointDivisor;
        int percentage = 100;
        for (int slot = 0; slot < 4; slot++)
        {
            byte ability = unchecked((byte)(abilities >> (slot * 8)));
            if (ability is >= 39 and < 58 && CharacterPassives[ability - 39].Selector == 0)
            {
                percentage += CharacterPassives[ability - 39].Percentage;
            }
            else if (FindAbilityExtension(ability) is { Kind: NativeGuardianForceAbilityKind.Stat, Parameter: 0 } extension)
            {
                percentage += extension.Value;
            }
        }
        long maximum = unchecked((byte)percentage * baseMaximum) / 100;
        return level > GameplayLevelRules.DefaultMaximumLevel ? (ushort)Math.Clamp(maximum, 1, 9999) : unchecked((ushort)Math.Min(maximum, 9999));
    }

    public ushort GuardianForceMaximum(int id, NativeGuardianForceVital guardianForce)
    {
        NativeStatCurve curve = GuardianForces[id];
        int level = Level(guardianForce.Experience, curve);
        int percentage = 100;
        for (int bit = 19; bit < 28; bit++)
        {
            NativeStatModifier modifier = GuardianForceModifiers[bit - 19];
            if (guardianForce.HasLearnedAbility(bit + 64) && modifier.Selector == 1)
            {
                percentage += modifier.Percentage;
            }
        }
        if (!AbilityExtensions.IsDefaultOrEmpty)
        {
            percentage += AbilityExtensions.Where(extension => extension is { Kind: NativeGuardianForceAbilityKind.Guardian, Value: 1 } && guardianForce.HasLearnedAbility(extension.Ability)).Sum(extension => extension.Data);
        }
        short baseMaximum = unchecked((short)(curve.HitPointConstant + level * curve.HitPointLinear + 10 * level * level / curve.HitPointDivisor));
        int maximum = unchecked((byte)percentage * baseMaximum) / 100;
        return unchecked((ushort)Math.Min(maximum, 9999));
    }
}
