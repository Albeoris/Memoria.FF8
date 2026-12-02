using System.Text.Json.Serialization;

using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed record BattleNativeEnemySpecial(byte CommonCard, byte RareCard, ImmutableArray<byte> DevourEffects, byte DevourOutcome);
public sealed record BattleNativeDevourEffect(byte Effect, byte Quantity, ushort SavedStatuses, uint BattleStatuses, byte StatFlags, byte HitPointBonus, string? Description);
public sealed record BattleNativeSpecialContext(byte? Card, int? DevourEffect, byte? DevourOutcome, bool Failed);
public sealed record BattleNativeCharacterGrowth(ushort HitPointBonus, ImmutableArray<byte> StatBonuses)
{
    public NativeStatBonusSources? BonusSources { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public NativeStatBonusSources Sources => BonusSources ?? NativeStatBonusSources.FromLegacy(HitPointBonus, StatBonuses);

    public BattleNativeCharacterGrowth Add(string source, int hp, IReadOnlyList<int> stats, bool levelBased)
    {
        if (hp == 0 && stats.All(value => value == 0))
        {
            return this;
        }
        NativeStatBonusSources sources = Sources.Add(source, hp, stats, levelBased);
        return sources.Total() with { BonusSources = sources };
    }

    public bool SameSources(BattleNativeCharacterGrowth other) => Sources.EquivalentTo(other.Sources);

    public const uint LevelUpAbilityBonusFlags = 0xF80;

    public static uint LevelUpAbilityBonusFlag(int ability) => ability is >= 65 and <= 69 ? 0x80u << (ability - 65) : 0;

    public BattleNativeCharacterGrowth Effective(bool levelBased, int level, uint abilities, uint suppressedLevelBonusFlags = 0)
    {
        if (!levelBased)
        {
            return BonusSources?.Total() ?? this;
        }
        BattleNativeCharacterGrowth permanent = Sources.Total(true);
        bool Equipped(int id) => (suppressedLevelBonusFlags & LevelUpAbilityBonusFlag(id)) == 0 && Enumerable.Range(0, 4).Any(slot => (byte)(abilities >> (8 * slot)) == id);
        return new((ushort)Math.Min(9999, permanent.HitPointBonus + (Equipped(65) ? LevelBonus(65, level) : 0)), Enumerable.Range(0, 6).Select(index => (byte)Math.Min(255, permanent.StatBonuses[index] + (index < 4 && Equipped(66 + index) ? LevelBonus(66 + index, level) : 0))).ToImmutableArray());
    }

    public static int LevelBonusPerLevel(int ability) => ability switch
    {
        65 => 30,
        >= 66 and <= 69 => 1,
        _ => 0
    };

    public static int LevelBonus(int ability, int level) => Math.Clamp(level - 1, 0, GameplayLevelRules.HighestLevel - 1) * LevelBonusPerLevel(ability);

    public void Validate()
    {
        if (HitPointBonus > 9999 || StatBonuses.IsDefault || StatBonuses.Length != 6)
        {
            throw new InvalidDataException("Native character growth requires its saved HP WORD and six statistic bonus BYTEs.");
        }
        if (BonusSources is { } sources)
        {
            BattleNativeCharacterGrowth total = sources.Total();
            if (total.HitPointBonus != HitPointBonus || !total.StatBonuses.AsSpan().SequenceEqual(StatBonuses.AsSpan()))
            {
                throw new InvalidDataException("Stat bonus source totals disagree with their native projection.");
            }
        }
    }
}
public sealed record BattleNativeGrowthChange(byte Row, BattleNativeCharacterGrowth Before, BattleNativeCharacterGrowth After);
public sealed record BattleNativeCardChange(NativeCardInventory Before, NativeCardInventory After);

/// <summary>Increases the provisional Card threshold for an exact character and equipped weapon.</summary>
public sealed record NativeCardRateRule([property: JsonRequired] int CharacterId, [property: JsonRequired] int WeaponId, [property: JsonRequired] int Multiplier)
{
    public void Validate()
    {
        if (CharacterId is < 0 or > 10 || WeaponId is < 0 or > 255 || Multiplier is < 1 or > 8)
        {
            throw new InvalidDataException("Card rate requires a character, a weapon and a multiplier from 1 to 8.");
        }
    }
}

/// <summary>Scales the actor HP term before the native Devour guard and success calculation.</summary>
public sealed record NativeDevourHpRule([property: JsonRequired] int BaseMultiplier, [property: JsonRequired] int SavedFirstWeapon, [property: JsonRequired] int EmptyRecipeByteMultiplier, [property: JsonRequired] int NativeCharacter, [property: JsonRequired] int NonemptyRecipeByteMultiplier)
{
    public void Validate()
    {
        if (BaseMultiplier is < 1 or > 8 || EmptyRecipeByteMultiplier is < 1 or > 8 || NonemptyRecipeByteMultiplier is < 1 or > 8 || SavedFirstWeapon is < 0 or > 255 || NativeCharacter is < 0 or > 10)
        {
            throw new InvalidDataException("Devour HP rules require supported saved selectors and multipliers from 1 to 8.");
        }
    }
}
