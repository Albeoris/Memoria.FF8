using System.Collections.Immutable;
using System.Globalization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

/// <summary>A spell an enemy can give through Draw, at any of its level bands.</summary>
public sealed record BestiaryMenuSpell(int Id, string Name);

/// <summary>Fixed facts about one enemy model, read once from its battle file.</summary>
public sealed record BestiaryMenuEnemy(int ModelId, string Name, ImmutableArray<BestiaryMenuSpell> DrawSpells, ImmutableArray<string> Drops, ImmutableArray<string> MugItems);

public sealed partial class MenuController
{
    /// <summary>Every enemy the Bestiary can list, in model order.</summary>
    internal Func<IReadOnlyList<BestiaryMenuEnemy>>? ReadBestiaryCatalog { get; set; }

    /// <summary>The player's Bestiary progress, shared by every save.</summary>
    internal Func<BestiaryProfile>? ReadBestiaryProgress { get; set; }

    internal int BestiaryRevealDefeats => _readPreferences?.Invoke().BestiaryRevealDefeats ?? UiPreferences.DefaultBestiaryRevealDefeats;

    internal const string BestiaryEntryPrefix = "bestiary-";

    internal static string BestiaryEntryId(int modelId) => BestiaryEntryPrefix + modelId.ToString("000", CultureInfo.InvariantCulture);

    internal IReadOnlyList<MenuEntry> BestiaryEntries()
    {
        IReadOnlyList<BestiaryMenuEnemy> enemies = ReadBestiaryCatalog?.Invoke() ?? [];
        BestiaryProfile progress = ReadBestiaryProgress?.Invoke() ?? new();
        if (enemies.Count == 0)
        {
            return [new MenuEntry("bestiary-empty", SystemText("bestiary.empty", "No enemies are available."), SystemText("bestiary.empty.help", "The Bestiary needs the installed battle data."), Enabled: false)];
        }
        return enemies.Select(enemy => progress.Find(enemy.ModelId) is { Encountered: true } known
            ? new MenuEntry(BestiaryEntryId(enemy.ModelId), enemy.Name, FormatSystemText("bestiary.entry.help", "Defeated {0}", Number(known.Defeats)))
            : new MenuEntry(BestiaryEntryId(enemy.ModelId), SystemText("bestiary.unknown.name", "???"), SystemText("bestiary.unknown.help", "Not yet encountered."))).ToArray();
    }

    internal IReadOnlyList<string> BestiaryDetails()
    {
        IReadOnlyList<BestiaryMenuEnemy> enemies = ReadBestiaryCatalog?.Invoke() ?? [];
        BestiaryMenuEnemy? enemy = enemies.FirstOrDefault(candidate => BestiaryEntryId(candidate.ModelId) == SelectedEntry?.Id);
        if (enemy is null)
        {
            return [SystemText("bestiary.select", "Select an enemy.")];
        }
        BestiaryEnemyProgress? progress = (ReadBestiaryProgress?.Invoke() ?? new()).Find(enemy.ModelId);
        if (progress is not { Encountered: true })
        {
            return [SystemText("bestiary.unknown.name", "???"), SystemText("bestiary.unknown.detail", "Encounter this enemy to add it to the Bestiary.")];
        }
        int reveal = BestiaryRevealDefeats;
        string unknown = SystemText("bestiary.unknown.name", "???");
        string none = SystemText("bestiary.none", "None");
        string spells = enemy.DrawSpells.IsEmpty ? none : string.Join(", ", enemy.DrawSpells.Select(spell => progress.DrawnMagic.Contains(spell.Id) ? spell.Name : unknown));
        string drops = progress.Defeats >= reveal
            ? FormatSystemText("bestiary.detail.drops", "Drops: {0}", enemy.Drops.IsEmpty ? none : string.Join(", ", enemy.Drops))
            : FormatSystemText("bestiary.detail.drops.locked", "Drops: ??? (defeat {0} more)", Number(reveal - progress.Defeats));
        string mug = progress.Mugged
            ? FormatSystemText("bestiary.detail.mug", "Mug: {0}", enemy.MugItems.IsEmpty ? none : string.Join(", ", enemy.MugItems))
            : SystemText("bestiary.detail.mug.locked", "Mug: ??? (Mug this enemy to reveal)");
        return
        [
            enemy.Name,
            progress.Defeats >= reveal
                ? FormatSystemText("bestiary.detail.defeated", "Defeated: {0}", Number(progress.Defeats))
                : FormatSystemText("bestiary.detail.defeated.progress", "Defeated: {0} / {1}", Number(progress.Defeats), Number(reveal)),
            FormatSystemText("bestiary.detail.draw", "Draw: {0}", spells),
            drops,
            mug,
            progress.Scanned ? SystemText("bestiary.detail.scan.done", "Scan: Done") : SystemText("bestiary.detail.scan.locked", "Scan: Not yet (reveals the 3D model)")
        ];
    }
}
