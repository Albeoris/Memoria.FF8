using System.Globalization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal const string BestiaryListScreen = "bestiary-list";
    internal const string BestiaryRegionAction = "bestiary-region";
    internal const string BestiaryRegionPrefix = "bestiary-region-";
    private string bestiaryRegion = BestiaryRegions.All;
    private string? lastBestiaryRegionId;

    /// <summary>The disc the loaded save is on, or 0 with no save loaded.</summary>
    internal Func<int>? ReadCurrentDisc { get; set; }

    internal string OpenBestiaryRegion => bestiaryRegion;

    internal static string BestiaryRegionId(string region) => BestiaryRegionPrefix + region;

    private IReadOnlyList<BestiaryRegion> BestiaryRegionList => ReadBestiaryRules?.Invoke()?.Regions ?? [];

    private string BestiaryRegionName(BestiaryRegion region) => SystemText("bestiary.region." + region.Id, region.Name);

    // Only enemies found nowhere else open a hidden region early; meeting a Bite Bug in Balamb must not reveal the castle.
    private bool BestiaryRegionOpen(BestiaryRegion region, BestiaryProfile progress) =>
        region.UnlockDisc <= 0 || (ReadCurrentDisc?.Invoke() ?? 0) >= region.UnlockDisc ||
        region.Models.Any(model => progress.Find(model) is { Encountered: true } && !BestiaryRegionList.Any(other => other != region && other.Models.Contains(model)));

    /// <summary>The enemies of the open region: every enemy in number order, or a region's enemies in name order.</summary>
    private IReadOnlyList<BestiaryMenuEnemy> BestiaryRegionEnemies(IReadOnlyList<BestiaryMenuEnemy> enemies)
    {
        if (bestiaryRegion == BestiaryRegions.All)
        {
            return enemies;
        }
        IEnumerable<BestiaryMenuEnemy> members = bestiaryRegion == BestiaryRegions.Other
            ? enemies.Where(enemy => !BestiaryRegionList.Any(region => region.Models.Contains(enemy.ModelId)))
            : BestiaryRegionList.FirstOrDefault(region => region.Id == bestiaryRegion) is { } chosen
                ? enemies.Where(enemy => chosen.Models.Contains(enemy.ModelId))
                : [];
        return [.. members.OrderBy(enemy => enemy.Name, StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase)).ThenBy(enemy => enemy.ModelId)];
    }

    internal IReadOnlyList<MenuEntry> BestiaryRegionEntries()
    {
        if (BestiaryCatalogOrLoading(out MenuEntry[] loading) is not { } enemies)
        {
            return loading;
        }
        BestiaryProfile progress = ReadBestiaryProgress?.Invoke() ?? new();
        if (enemies.Count == 0)
        {
            return [new MenuEntry("bestiary-empty", SystemText("bestiary.empty", "No enemies are available."), SystemText("bestiary.empty.help", "The Bestiary needs the installed battle data."), Enabled: false)];
        }
        List<MenuEntry> entries = [Region(BestiaryRegions.All, SystemText("bestiary.region.all", "All enemies"), enemies)];
        StringComparer order = StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase);
        IReadOnlyList<BestiaryRegion> regions = BestiaryRegionList;
        foreach (BestiaryRegion region in regions.OrderBy(BestiaryRegionName, order))
        {
            BestiaryMenuEnemy[] members = [.. enemies.Where(enemy => region.Models.Contains(enemy.ModelId))];
            if (members.Length == 0)
            {
                continue;
            }
            entries.Add(BestiaryRegionOpen(region, progress)
                ? Region(region.Id, BestiaryRegionName(region), members)
                : new MenuEntry(BestiaryRegionId(region.Id), SystemText("bestiary.unknown.name", "???"), SystemText("bestiary.region.locked", "Not yet revealed."), Enabled: false));
        }
        // Enemies no region lists (helpers and story-only battles) only appear here once one of them has been met.
        BestiaryMenuEnemy[] other = [.. enemies.Where(enemy => !regions.Any(region => region.Models.Contains(enemy.ModelId)))];
        if (other.Any(enemy => Known(progress, enemy)))
        {
            entries.Add(Region(BestiaryRegions.Other, SystemText("bestiary.region.other", "Other"), other));
        }
        return entries;

        // A region gets a star once every enemy in it is complete.
        MenuEntry Region(string id, string name, IReadOnlyCollection<BestiaryMenuEnemy> members) =>
            new(BestiaryRegionId(id), members.All(enemy => enemy.IsComplete(progress.Find(enemy.ModelId))) ? name + " " + BestiaryStar : name, FormatSystemText("bestiary.found", "Found {0} / {1}", Number(members.Count(enemy => Known(progress, enemy))), Number(members.Count)),
                BestiaryListScreen, new MenuAction(BestiaryRegionAction, Value: id));
    }

    internal IReadOnlyList<string> BestiaryRegionDetails()
    {
        if (SelectedEntry is not { } entry || !entry.Id.StartsWith(BestiaryRegionPrefix, StringComparison.Ordinal))
        {
            return [];
        }
        if (entry.Enabled)
        {
            lastBestiaryRegionId = entry.Id;
        }
        return [entry.Label, entry.Help];
    }

    private int BestiaryRegionStartIndex()
    {
        int last = lastBestiaryRegionId is null ? -1 : Entries.ToList().FindIndex(entry => entry.Id == lastBestiaryRegionId);
        return Math.Max(0, last);
    }

    private bool ExecuteBestiaryRegionAction(MenuAction action)
    {
        if (action.Kind != BestiaryRegionAction)
        {
            return false;
        }
        bestiaryRegion = action.Value;
        lastBestiaryRegionId = BestiaryRegionId(action.Value);
        return true;
    }
}
