using System.Collections.Immutable;
using System.Globalization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

/// <summary>A spell an enemy can give through Draw.</summary>
public sealed record BestiaryMenuSpell(int Id, string Name);

/// <summary>An item an enemy can drop or have stolen, with how many and how likely.</summary>
/// <param name="ItemId">The item's id; the Bestiary shows the item once the party has actually received it from this enemy.</param>
/// <param name="Chance">For a drop, the chance after a defeat; for Mug, the chance once a Mug succeeds. Null when unknown.</param>
/// <param name="Rare">The item comes from one of the two rarer slots.</param>
public sealed record BestiaryMenuItem(int ItemId, string Name, int Quantity = 1, double? Chance = null, bool Rare = false);

/// <summary>What an enemy gives within one of its level tiers (the enemy file sets where each tier starts).</summary>
public sealed record BestiaryMenuTier(int FirstLevel, int LastLevel, ImmutableArray<BestiaryMenuSpell> Draws, ImmutableArray<BestiaryMenuItem> Drops, ImmutableArray<BestiaryMenuItem> MugItems)
{
    public bool Contains(int level) => level >= FirstLevel && level <= LastLevel;

    /// <summary>The kernel Devour effect for this tier (its index and description), or null when the enemy file has none.</summary>
    public BestiaryMenuSpell? Devour { get; init; }
}

/// <summary>Fixed facts about one enemy model, read once from its battle file.</summary>
public sealed record BestiaryMenuEnemy(int ModelId, string Name, ImmutableArray<BestiaryMenuTier> Tiers)
{
    /// <summary>The card the Card command turns this enemy into, or null when it cannot become a card.</summary>
    public string? Card { get; init; }
    /// <summary>The rarer card the Card command can give instead, when it differs.</summary>
    public string? RareCard { get; init; }

    internal IEnumerable<int> DropIds => Tiers.SelectMany(tier => tier.Drops).Select(item => item.ItemId).Distinct();
    internal IEnumerable<int> MugIds => Tiers.SelectMany(tier => tier.MugItems).Select(item => item.ItemId).Distinct();
    internal IEnumerable<int> DrawIds => Tiers.SelectMany(tier => tier.Draws).Select(spell => spell.Id).Distinct();
    internal IEnumerable<int> DevourIds => Tiers.Where(tier => tier.Devour is not null).Select(tier => tier.Devour!.Id).Distinct();

    /// <summary>
    /// Everything about the enemy is known: scanned, every drop, Mug item, Draw spell and Devour effect received, and its card when it has one.
    /// Shown with a star, like a completed card collection.
    /// </summary>
    internal bool IsComplete(BestiaryEnemyProgress? progress) =>
        progress is { Encountered: true, Scanned: true } && (Card is null || progress.Carded) &&
        DropIds.All(progress.DroppedItems.Contains) && MugIds.All(progress.StolenItems.Contains) && DrawIds.All(progress.DrawnMagic.Contains) &&
        DevourIds.All(progress.DevourEffects.Contains);
}

public enum BestiaryListMode
{
    All,
    Found
}

public sealed partial class MenuController
{
    private string? lastBestiaryEntryId;

    /// <summary>Every enemy the Bestiary can list, in model order; null while the battle files are still being read.</summary>
    internal Func<IReadOnlyList<BestiaryMenuEnemy>?>? ReadBestiaryCatalog { get; set; }

    internal const string BestiaryLoadingId = "bestiary-loading";

    private bool bestiaryShowedLoading;

    /// <summary>The enemy list, or null after adding the loading line to show while it is read in the background.</summary>
    private IReadOnlyList<BestiaryMenuEnemy>? BestiaryCatalogOrLoading(out MenuEntry[] loading)
    {
        IReadOnlyList<BestiaryMenuEnemy>? enemies = ReadBestiaryCatalog is null ? [] : ReadBestiaryCatalog();
        loading = enemies is null
            ? [new MenuEntry(BestiaryLoadingId, SystemText("bestiary.loading", "Reading enemy data…"), SystemText("bestiary.loading.help", "The Bestiary is reading the battle files."), Enabled: false)]
            : [];
        bestiaryShowedLoading |= enemies is null;
        return enemies;
    }

    /// <summary>The background read finished: redraw an open Bestiary and, if it was waiting, place the cursor as on opening.</summary>
    internal void BestiaryCatalogReady()
    {
        bool waited = bestiaryShowedLoading;
        bestiaryShowedLoading = false;
        if (ScreenId is not ("bestiary" or BestiaryListScreen))
        {
            return;
        }
        _view = null;
        if (waited)
        {
            InitializeScreenCursor(ScreenId);
        }
    }

    /// <summary>The current playthrough's Bestiary progress, read from its save-owned facts.</summary>
    internal Func<BestiaryProfile>? ReadBestiaryProgress { get; set; }

    /// <summary>The active Bestiary package's rules. Null while the package is off, which hides the Bestiary and its setting.</summary>
    internal Func<BestiaryRules?>? ReadBestiaryRules { get; set; }

    internal bool BestiaryEnabled => ReadBestiaryRules?.Invoke() is not null;

    internal BestiaryListMode BestiaryList => _readPreferences?.Invoke().BestiaryList ?? BestiaryListMode.Found;

    internal const string BestiaryEntryPrefix = "bestiary-";

    internal const string BestiaryStar = "★";

    internal static string BestiaryEntryId(int modelId) => BestiaryEntryPrefix + Code(modelId);

    private static string Code(int modelId) => modelId.ToString("000", CultureInfo.InvariantCulture);

    internal IReadOnlyList<MenuEntry> BestiaryEntries()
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
        enemies = BestiaryRegionEnemies(enemies);
        int found = enemies.Count(enemy => Known(progress, enemy));
        string count = FormatSystemText("bestiary.found", "Found {0} / {1}", Number(found), Number(enemies.Count));
        BestiaryListMode mode = BestiaryList;
        MenuEntry[] entries = enemies.Where(enemy => mode == BestiaryListMode.All || Known(progress, enemy)).Select(enemy => progress.Find(enemy.ModelId) is { Encountered: true } known
            ? new MenuEntry(BestiaryEntryId(enemy.ModelId), Code(enemy.ModelId) + " " + enemy.Name + (enemy.IsComplete(known) ? " " + BestiaryStar : ""), count + " · " + FormatSystemText("bestiary.entry.help", "Defeated {0}", Number(known.Defeats)),
                BestiaryEntryScreen, new MenuAction(BestiaryOpenAction, Value: enemy.ModelId.ToString(CultureInfo.InvariantCulture)))
            : new MenuEntry(BestiaryEntryId(enemy.ModelId), Code(enemy.ModelId) + " " + SystemText("bestiary.unknown.name", "???"), count + " · " + SystemText("bestiary.unknown.help", "Not yet encountered."))).ToArray();
        return entries.Length != 0 ? entries : [new MenuEntry("bestiary-none-found", SystemText("bestiary.none-found", "No enemies found yet."), count, Enabled: false)];
    }

    /// <summary>The Bestiary opens on the last enemy looked at, or else on the first enemy found.</summary>
    private int BestiaryStartIndex()
    {
        IReadOnlyList<MenuEntry> entries = Entries;
        int last = lastBestiaryEntryId is null ? -1 : entries.ToList().FindIndex(entry => entry.Id == lastBestiaryEntryId);
        if (last >= 0)
        {
            return last;
        }
        BestiaryProfile progress = ReadBestiaryProgress?.Invoke() ?? new();
        int first = entries.ToList().FindIndex(entry => TryModel(entry.Id, out int model) && progress.Find(model) is { Encountered: true });
        return Math.Max(0, first);
    }

    internal IReadOnlyList<string> BestiaryDetails()
    {
        // The selected row is resolved once; looking it up per enemy would rebuild the list for every candidate.
        string? selected = SelectedEntry?.Id;
        BestiaryMenuEnemy? enemy = selected is not null && TryModel(selected, out int model)
            ? (ReadBestiaryCatalog?.Invoke() ?? []).FirstOrDefault(candidate => candidate.ModelId == model)
            : null;
        if (enemy is null)
        {
            return [SystemText("bestiary.select", "Select an enemy.")];
        }
        BestiaryEnemyProgress? progress = (ReadBestiaryProgress?.Invoke() ?? new()).Find(enemy.ModelId);
        if (progress is not { Encountered: true })
        {
            return [Code(enemy.ModelId) + " " + SystemText("bestiary.unknown.name", "???"), SystemText("bestiary.unknown.detail", "Encounter this enemy to add it to the Bestiary.")];
        }
        lastBestiaryEntryId = selected;
        string unknown = SystemText("bestiary.unknown.name", "???");
        string none = SystemText("bestiary.none", "None");
        List<string> lines =
        [
            Code(enemy.ModelId) + " " + enemy.Name + (enemy.IsComplete(progress) ? " " + BestiaryStar : ""),
            FormatSystemText("bestiary.detail.defeated", "Defeated: {0}", Number(progress.Defeats)),
            FormatSystemText("bestiary.detail.found.items", "Drops found: {0} / {1} · Mug items found: {2} / {3}",
                Number(enemy.DropIds.Count(progress.DroppedItems.Contains)), Number(enemy.DropIds.Count()), Number(enemy.MugIds.Count(progress.StolenItems.Contains)), Number(enemy.MugIds.Count())),
            BestiaryCardLine(enemy, progress),
            progress.Scanned ? SystemText("bestiary.detail.scan.done", "Scan: Done") : SystemText("bestiary.detail.scan.locked", "Scan: Not yet (reveals the 3D model)")
        ];
        foreach (BestiaryMenuTier tier in enemy.Tiers)
        {
            string spells = tier.Draws.IsEmpty ? none : string.Join(", ", tier.Draws.Select(spell => progress.DrawnMagic.Contains(spell.Id) ? spell.Name : unknown));
            string drops = tier.Drops.IsEmpty ? none : string.Join(", ", tier.Drops.Select(item => progress.DroppedItems.Contains(item.ItemId) ? item.Name : unknown));
            string mug = tier.MugItems.IsEmpty ? none : string.Join(", ", tier.MugItems.Select(item => progress.StolenItems.Contains(item.ItemId) ? item.Name : unknown));
            lines.Add(FormatSystemText("bestiary.detail.tier", "Lv {0}–{1}", Number(tier.FirstLevel), Number(tier.LastLevel)));
            lines.Add(FormatSystemText("bestiary.detail.draw", "Draw: {0}", spells));
            lines.Add(FormatSystemText("bestiary.detail.items", "Drops: {0} · Mug: {1}", drops, mug));
            if (tier.Devour is { } devour)
            {
                lines.Add(FormatSystemText("bestiary.detail.devour", "Devour: {0}", progress.DevourEffects.Contains(devour.Id) ? devour.Name : unknown));
            }
        }
        return lines;
    }

    private string BestiaryCardLine(BestiaryMenuEnemy enemy, BestiaryEnemyProgress progress)
    {
        if (enemy.Card is null)
        {
            return SystemText("bestiary.detail.card.none", "Card: Cannot be turned into a card");
        }
        if (!progress.Carded)
        {
            return SystemText("bestiary.detail.card.locked", "Card: ??? (use Card on it to reveal)");
        }
        return enemy.RareCard is { } rare
            ? FormatSystemText("bestiary.detail.card.rare", "Card: {0} · Rare: {1}", enemy.Card, rare)
            : FormatSystemText("bestiary.detail.card", "Card: {0}", enemy.Card);
    }

    private static bool Known(BestiaryProfile progress, BestiaryMenuEnemy enemy) => progress.Find(enemy.ModelId) is { Encountered: true };

    private static bool TryModel(string id, out int model)
    {
        model = -1;
        return id.StartsWith(BestiaryEntryPrefix, StringComparison.Ordinal) && int.TryParse(id.AsSpan(BestiaryEntryPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out model);
    }
}
