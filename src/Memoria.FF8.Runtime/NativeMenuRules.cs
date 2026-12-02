using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>Selected native progression rules and shop menus.</summary>
public sealed record NativeMenuRules
{
    public static NativeMenuRules Original { get; } = new();
    public const int OriginalSeeDRankPointCap = 3100;
    public int SeeDExamLevelDivisor { get; init; } = 1;
    public int SeeDRankPointCap { get; init; } = OriginalSeeDRankPointCap;
    public int? WeaponRemodelPriceMultiplier { get; init; }
    public ImmutableSortedDictionary<int, bool> CallShopDreamWorld { get; init; } = ImmutableSortedDictionary<int, bool>.Empty;

    public void Validate()
    {
        if (SeeDExamLevelDivisor is < 1 or > 100 || SeeDRankPointCap is < OriginalSeeDRankPointCap or > 3199 || WeaponRemodelPriceMultiplier is < 1 or > ushort.MaxValue / 100 ||
            CallShopDreamWorld is null || CallShopDreamWorld.Keys.Any(id => id is < 0 or >= 20))
        {
            throw new InvalidDataException("Native menu rules require a positive SeeD divisor, a rank-A point cap, bounded weapon prices and valid shop catalog IDs.");
        }
    }
}
