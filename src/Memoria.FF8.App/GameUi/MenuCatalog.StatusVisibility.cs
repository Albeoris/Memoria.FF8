using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

public static partial class MenuCatalog
{
    private static IEnumerable<MenuCharacter> LimitOwners(MenuController c) => c.Character is not { } character ? [] : character.LimitSources.Count > 0 ? character.LimitSources : [character];

    internal static IEnumerable<MenuLimitMove> VisibleLimitMoves(MenuController c, MenuCharacter? owner)
    {
        BattleLimitFamily? family = MenuLimitFamilies.Resolve(owner);
        if (family is null)
        {
            return [];
        }
        return owner!.LimitMoves.Where(move => c.IsDemo || move.Learned == true || MenuLimitFamilies.IsInnate(family) && move.Learned != false || family == BattleLimitFamily.Combine && move.TrainingAvailable == true || family == BattleLimitFamily.Shot && move.Stock > 0);
    }

    private static bool HasKnownLimit(MenuController c, MenuCharacter owner) => c.IsDemo || VisibleLimitMoves(c, owner).Any() || MenuLimitFamilies.Resolve(owner) == BattleLimitFamily.Renzokuken && owner.LimitToggles.Count > 0 || owner.LimitAvailability.GetValueOrDefault("Angel Wing");

    internal static string StatusLimitTitle(MenuController c)
    {
        string[] names = LimitOwners(c).Where(owner => HasKnownLimit(c, owner)).Select(owner => MenuLimitFamilies.Resolve(owner) == BattleLimitFamily.AngelWing && !owner.LimitAvailability.GetValueOrDefault("Angel Wing") ? "" : owner.LimitBreak).Where(name => !string.IsNullOrEmpty(name)).ToArray();
        return names.Length > 0 ? string.Join(" / ", names) : c.SystemText("ui.buildnativestatus.panel.limit.break", "Limit Break");
    }

    internal static bool HasStatusRoute(MenuController c, string screen) => LimitOverviewEntries(c).Any(entry => entry.Destination == screen);

    internal static string StatusPageTitle(MenuController c)
    {
        if (c.ScreenId == "status-limit")
        {
            return c.SystemText("ui.buildnativestatus.panel.limit.break", "Limit Break");
        }
        BattleLimitFamily? family = c.ScreenId == "status-angelo-warning" ? BattleLimitFamily.Combine : LimitFamilyForScreen(c.ScreenId);
        MenuCharacter? owner = family is null ? null : LimitCharacter(c, family);
        if (c.ScreenId == "status-angel-wing")
        {
            MenuCharacter? wing = LimitOwners(c).FirstOrDefault(source => source.LimitAvailability.GetValueOrDefault("Angel Wing"));
            return wing is null ? c.SystemText("ui.buildnativestatus.panel.limit.break", "Limit Break") : AngelWingName(c, wing);
        }
        if (owner is not null && HasKnownLimit(c, owner))
        {
            return c.ScreenId is "status-angelo" or "status-angelo-warning" ? owner.LimitSettings.GetValueOrDefault("Angelo name", c.SystemText("ui.register.entry.help.angelo", "Angelo")) : owner.LimitBreak;
        }
        return StatusLimitTitle(c);
    }

    private static IReadOnlyList<MenuEntry> LimitOverviewEntries(MenuController c)
    {
        List<MenuEntry> entries = [];
        foreach (MenuCharacter owner in LimitOwners(c))
        {
            if (!HasKnownLimit(c, owner))
            {
                continue;
            }
            BattleLimitFamily? identity = MenuLimitFamilies.Resolve(owner);
            string? destination = identity.HasValue ? MenuLimitFamilies.Screen(identity.Value) : null;
            if (destination is not null && (identity != BattleLimitFamily.Combine || VisibleLimitMoves(c, owner).Any() || c.IsDemo))
            {
                string label = identity == BattleLimitFamily.Combine ? owner.LimitSettings.GetValueOrDefault("Angelo name", c.SystemText("ui.register.entry.help.angelo", "Angelo")) : owner.LimitBreak;
                entries.Add(Link(c, destination, label, c.SystemText("status.limit.overview.help", "View Limit Break information.")));
            }
            if (identity == BattleLimitFamily.Combine && (c.IsDemo || owner.LimitAvailability.GetValueOrDefault("Angel Wing")))
            {
                entries.Add(Link(c, "status-angel-wing", AngelWingName(c, owner), owner.LimitDescriptions.GetValueOrDefault("Angel Wing", c.SystemText("ui.register.entry.help.angel.wing.details", "Angel Wing details."))));
            }
        }
        return entries.DistinctBy(entry => entry.Destination).ToArray();
    }

    private static string AngelWingName(MenuController c, MenuCharacter owner)
    {
        return MenuLimitFamilies.Resolve(owner) == BattleLimitFamily.AngelWing ? owner.LimitBreak : owner.LimitSettings.GetValueOrDefault("Angel Wing name", c.SystemText("ui.register.details.angel.wing", "Angel Wing"));
    }

    internal static IReadOnlyList<string> AngelWingDetails(MenuController c)
    {
        MenuCharacter? owner = LimitOwners(c).FirstOrDefault(owner => owner.LimitAvailability.GetValueOrDefault("Angel Wing"));
        return owner is null ? [c.SystemText("status.limit.no-known-techniques", "No known techniques.")] : [owner.LimitDescriptions.GetValueOrDefault("Angel Wing", c.FormatSystemText("ui.register.details.availability", "Availability: {0}", c.LimitAvailabilityText(owner, "Angel Wing")))];
    }
}
