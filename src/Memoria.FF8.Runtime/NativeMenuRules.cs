using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record SeeDRankUnlock([property: JsonRequired] int FlagOffset, [property: JsonRequired] byte FlagMask, [property: JsonRequired] ushort MinimumStory)
{
    internal void Validate()
    {
        if (FlagOffset is < 0 or > NativeEventMemory.MaximumAddress || FlagMask == 0)
        {
            throw new InvalidDataException("A SeeD rank unlock requires a valid event flag byte and a nonzero mask.");
        }
    }
}

/// <summary>Selected native progression rules and shop menus.</summary>
public sealed record NativeMenuRules
{
    public static NativeMenuRules Original { get; } = new();
    public const int OriginalSeeDRankPointCap = 3100;
    public SeeDRankUnlock? SeeDRankVisibility { get; init; }
    public int SeeDExamLevelDivisor { get; init; } = 1;
    public int SeeDRankPointCap { get; init; } = OriginalSeeDRankPointCap;
    public bool WideWeaponRemodelPrice { get; init; }
    public bool UseMagazinePageLineSpacing { get; init; }
    public bool ArrangeExtendedBattleItems { get; init; }
    public int? WeaponRemodelPriceMultiplier { get; init; }
    public ImmutableSortedDictionary<int, bool> CallShopDreamWorld { get; init; } = ImmutableSortedDictionary<int, bool>.Empty;
    public bool RequireLearnedGuardianRefinementLevel { get; init; }
    public NativeRefinementUnlockRule? RefinementUnlockNotification { get; init; }
    public ImmutableSortedDictionary<int, int> InformationUnlocks { get; init; } = ImmutableSortedDictionary<int, int>.Empty;

    public int MagazineTextLineHeight(byte pageSpacing) => UseMagazinePageLineSpacing && pageSpacing != 0 ? pageSpacing : NativeMagazineLayout.DefaultTextLineHeight;

    public int? VisibleSeeDRank(GameState state)
    {
        if (state.SeeD is not { } seeD || state.CharacterVitals?.DreamEnabled == true)
        {
            return null;
        }
        seeD.Validate();
        if (SeeDRankVisibility is { } unlock)
        {
            int story = state.WorldEntryMemory is { StoryWord: > 0 } world ? world.StoryWord : state.EventMemory.Read(256, 2).RequireExact();
            if ((ushort)story < unlock.MinimumStory && (state.EventMemory.Read(unlock.FlagOffset, 1).RequireExact() & unlock.FlagMask) == 0)
            {
                return null;
            }
        }
        else if (seeD.SalaryUiEnabled != true)
        {
            return null;
        }
        return Math.Clamp((int)unchecked((short)seeD.RankPoints), 100, OriginalSeeDRankPointCap) / 100;
    }

    public void Validate()
    {
        SeeDRankVisibility?.Validate();
        RefinementUnlockNotification?.Validate();
        if (SeeDExamLevelDivisor is < 1 or > 100 || SeeDRankPointCap is < OriginalSeeDRankPointCap or > 3199 || WeaponRemodelPriceMultiplier is < 1 or > ushort.MaxValue / 100 ||
            CallShopDreamWorld is null || CallShopDreamWorld.Keys.Any(id => id is < 0 or >= 20) ||
            InformationUnlocks is null || InformationUnlocks.Any(entry => entry.Key is < 0 or >= 128 || entry.Value is < 0 or >= 128 || entry.Key == entry.Value))
        {
            throw new InvalidDataException("Native menu rules require a positive SeeD divisor, a rank-A point cap, bounded weapon prices and valid shop and Information IDs.");
        }
    }

    public void ApplyInformationUnlocks(ISet<int> unlocked)
    {
        ArgumentNullException.ThrowIfNull(unlocked);
        Validate();
        int[] newlyUnlocked = InformationUnlocks.Where(entry => unlocked.Contains(entry.Value)).Select(entry => entry.Key).ToArray();
        unlocked.UnionWith(newlyUnlocked);
    }
}
