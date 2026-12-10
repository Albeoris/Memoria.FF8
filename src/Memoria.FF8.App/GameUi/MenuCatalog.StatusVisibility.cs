using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

public static partial class MenuCatalog
{
    private static IEnumerable<MenuCharacter> LimitOwners(MenuController c) => c.Character is not { } character ? [] : character.LimitSources.Count > 0 ? character.LimitSources : [character];

    internal static IEnumerable<MenuLimitMove> VisibleLimitMoves(MenuController c, MenuCharacter? owner)
    {
        return (owner?.LimitMoves ?? []).Where(move => c.IsDemo || move.Learned == true || LimitFamily(owner) == "Combine" && move.TrainingAvailable == true || LimitFamily(owner) == "Shot" && move.Stock > 0);
    }

    private static bool HasKnownLimit(MenuController c, MenuCharacter owner) => c.IsDemo || VisibleLimitMoves(c, owner).Any() || LimitFamily(owner) == "Renzokuken" && owner.LimitToggles.Count > 0 || owner.LimitAvailability.GetValueOrDefault("Angel Wing");

    internal static string StatusLimitTitle(MenuController c)
    {
        string[] names = LimitOwners(c).Where(owner => HasKnownLimit(c, owner)).Select(owner => LimitFamily(owner) == "Angel Wing" && !owner.LimitAvailability.GetValueOrDefault("Angel Wing") ? "" : owner.LimitBreak).Where(name => !string.IsNullOrEmpty(name)).ToArray();
        return names.Length > 0 ? string.Join(" / ", names) : c.SystemText("ui.buildnativestatus.panel.limit.break", "Limit Break");
    }

    internal static bool HasStatusRoute(MenuController c, string screen) => LimitOverviewEntries(c).Any(entry => entry.Destination == screen);

    internal static string StatusPageTitle(MenuController c)
    {
        if (c.ScreenId == "status-limit")
        {
            return c.SystemText("ui.buildnativestatus.panel.limit.break", "Limit Break");
        }
        string? family = c.ScreenId == "status-angelo-warning" ? "Combine" : LimitFamilyForScreen(c.ScreenId);
        MenuCharacter? owner = family is null ? null : LimitCharacter(c, family);
        if (c.ScreenId == "status-angel-wing")
        {
            return LimitOwners(c).Any(source => source.LimitAvailability.GetValueOrDefault("Angel Wing")) ? c.SystemText("ui.register.details.angel.wing", "Angel Wing") : c.SystemText("ui.buildnativestatus.panel.limit.break", "Limit Break");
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
            string? family = LimitFamily(owner);
            string? destination = family switch
            {
                "Renzokuken" => "status-renzokuken",
                "Combine" => "status-angelo",
                "Duel" => "status-duel",
                "Slot" => "status-slot",
                "Blue Magic" => "status-blue-magic",
                "Shot" => "status-shot",
                "Angel Wing" => "status-angel-wing",
                _ => null
            };
            if (destination is not null && (family != "Combine" || VisibleLimitMoves(c, owner).Any() || c.IsDemo))
            {
                string label = family == "Combine" ? owner.LimitSettings.GetValueOrDefault("Angelo name", c.SystemText("ui.register.entry.help.angelo", "Angelo")) : owner.LimitBreak;
                entries.Add(Link(c, destination, label, c.SystemText("ui.register.entry.help.limit.break.overview.s.opens.this.page", "Limit Break overview. S opens this page.")));
            }
            if (family == "Combine" && (c.IsDemo || owner.LimitAvailability.GetValueOrDefault("Angel Wing")))
            {
                entries.Add(Link(c, "status-angel-wing", c.SystemText("ui.register.entry.help.angel.wing", "Angel Wing"), owner.LimitDescriptions.GetValueOrDefault("Angel Wing", c.SystemText("ui.register.entry.help.angel.wing.details", "Angel Wing details."))));
            }
        }
        return entries.DistinctBy(entry => entry.Destination).ToArray();
    }

    internal static IReadOnlyList<string> AngelWingDetails(MenuController c)
    {
        MenuCharacter? owner = LimitOwners(c).FirstOrDefault(owner => owner.LimitAvailability.GetValueOrDefault("Angel Wing"));
        return owner is null ? [c.SystemText("status.limit.no-known-techniques", "No known techniques.")] : [owner.LimitDescriptions.GetValueOrDefault("Angel Wing", c.FormatSystemText("ui.register.details.availability", "Availability: {0}", c.LimitAvailabilityText(owner, "Angel Wing")))];
    }
}
