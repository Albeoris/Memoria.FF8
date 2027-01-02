using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>Scale applied after calculating the stock contribution in native stat units.</summary>
public readonly record struct NativeJunctionScale(decimal Numerator, int Denominator)
{
    internal int Apply(int bonus)
    {
        return checked((int)(bonus * Numerator / Denominator));
    }
}

/// <summary>Transient projection of one character's stats. Junction scales follow the nine native stat slots, from HP through Luck.</summary>
public sealed record NativeCharacterStatPolicy(int CharacterId, int LevelCap, ImmutableArray<NativeJunctionScale> JunctionScales, int WeaponUpgradePercent, int ElementDefenseSlots, int StatusDefenseSlots, bool BaseOnlyOffensivePercent = true)
{
    public int? JunctionRank { get; init; }

    /// <summary>Percentage of the equipped level-based Str Bonus and Mag Bonus contributions.</summary>
    public int OffensiveBonusPercent { get; init; } = 100;

    public static byte InitialWeaponId(int characterId)
    {
        ReadOnlySpan<byte> initialWeapons = [0, 7, 11, 15, 19, 24, 28, 29, 30, 31, 32];
        return initialWeapons[characterId];
    }

    public bool AllowsJunctionSlot(int slot)
    {
        return slot switch
        {
            >= 0 and < 11 => true,
            >= 11 and < 15 => slot - 11 < ElementDefenseSlots,
            >= 15 and < 19 => slot - 15 < StatusDefenseSlots,
            _ => false
        };
    }

    internal int ProjectWeaponBonus(int equipped, int initial)
    {
        return equipped <= initial ? equipped : initial + (equipped - initial) * WeaponUpgradePercent / 100;
    }

    internal static void Validate(ImmutableArray<NativeCharacterStatPolicy> policies)
    {
        int seen = 0;
        foreach (NativeCharacterStatPolicy policy in policies.AsSpan())
        {
            if (policy is null || policy.CharacterId is < 0 or > 10 || (seen & (1 << policy.CharacterId)) != 0 || policy.LevelCap is < 1 or > GameplayLevelRules.HighestLevel)
            {
                throw new InvalidDataException("Stat policies require distinct character identities and supported level caps.");
            }
            seen |= 1 << policy.CharacterId;
            if (policy.JunctionRank is < 0 or > 100 || policy.WeaponUpgradePercent is < 0 or > 100 || policy.OffensiveBonusPercent is < 0 or > 100 || policy.ElementDefenseSlots is < 0 or > 4 || policy.StatusDefenseSlots is < 0 or > 4)
            {
                throw new InvalidDataException("Stat policies require a junction rank, weapon upgrade percentage and offensive bonus percentage from 0 to 100 and defense slot limits from 0 to 4.");
            }
            if (policy.JunctionScales.IsDefault || policy.JunctionScales.Length != 9)
            {
                throw new InvalidDataException("Stat policies require one junction scale for each of the nine stats.");
            }
            foreach (NativeJunctionScale scale in policy.JunctionScales)
            {
                if (scale.Denominator <= 0 || scale.Numerator < 0)
                {
                    throw new InvalidDataException("Junction scales require a positive denominator and a nonnegative numerator.");
                }
            }
        }
    }
}
