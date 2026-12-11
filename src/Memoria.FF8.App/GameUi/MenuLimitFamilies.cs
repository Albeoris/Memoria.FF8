using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

/// <summary>Semantic Limit identities with a boundary for older menu projections.</summary>
internal static class MenuLimitFamilies
{
    internal static IReadOnlyList<BattleLimitFamily> All { get; } = Array.AsReadOnly(Enum.GetValues<BattleLimitFamily>());
    internal static BattleLimitFamily? Resolve(MenuCharacter? character)
    {
        if (character?.LimitFamily is { } family)
        {
            return Enum.IsDefined(family) ? family : throw new InvalidDataException("Unknown projected Limit family.");
        }
        if (character?.NativeLimitCommand is int command)
        {
            return BattleLimitFamilyRules.FromNativeCommand(command);
        }
        return ParseLegacy(character?.LimitBreak);
    }

    private static BattleLimitFamily? ParseLegacy(string? value)
    {
        foreach (BattleLimitFamily family in All)
        {
            if (value == Key(family) || value == family.ToString())
            {
                return family;
            }
        }
        return value switch
        {
            "Sorcery" => BattleLimitFamily.IceStrike,
            "Fire Cross / No Mercy" or "No Mercy" => BattleLimitFamily.FireCross,
            _ => null
        };
    }

    internal static string Key(BattleLimitFamily family) => family switch
    {
        BattleLimitFamily.FireCross => "Fire Cross",
        BattleLimitFamily.BloodPain => "Blood Pain",
        BattleLimitFamily.MassiveAnchor => "Massive Anchor",
        BattleLimitFamily.AngelWing => "Angel Wing",
        BattleLimitFamily.IceStrike => "Ice Strike",
        BattleLimitFamily.BlueMagic => "Blue Magic",
        _ => family.ToString()
    };

    internal static string Screen(BattleLimitFamily family) => family switch
    {
        BattleLimitFamily.Renzokuken => "status-renzokuken",
        BattleLimitFamily.Combine => "status-angelo",
        BattleLimitFamily.AngelWing => "status-angel-wing",
        BattleLimitFamily.Duel => "status-duel",
        BattleLimitFamily.Slot => "status-slot",
        BattleLimitFamily.BlueMagic => "status-blue-magic",
        BattleLimitFamily.Shot => "status-shot",
        BattleLimitFamily.FireCross => "status-fire-cross",
        BattleLimitFamily.IceStrike => "status-ice-strike",
        BattleLimitFamily.Desperado => "status-desperado",
        BattleLimitFamily.BloodPain => "status-blood-pain",
        BattleLimitFamily.MassiveAnchor => "status-massive-anchor",
        _ => throw new ArgumentOutOfRangeException(nameof(family))
    };

    internal static BattleLimitFamily? ForScreen(string screen)
    {
        foreach (BattleLimitFamily family in All)
        {
            if (Screen(family) == screen)
            {
                return family;
            }
        }
        return null;
    }

    internal static bool IsInnate(BattleLimitFamily? family) => family is BattleLimitFamily.FireCross or BattleLimitFamily.IceStrike or BattleLimitFamily.Desperado or BattleLimitFamily.BloodPain or BattleLimitFamily.MassiveAnchor;
}
