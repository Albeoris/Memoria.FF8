using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>
/// What one finished battle revealed about its enemies, keyed by battle model (c0mNNN). Scans and drops are not here:
/// the native Scan flags and the granted-drop history already own those facts for the playthrough.
/// </summary>
public sealed record BestiaryBattleObservation
{
    /// <summary>Models that took part in the battle, once each.</summary>
    public ImmutableArray<int> Encountered { get; init; } = [];
    /// <summary>One entry per enemy taken out by any means other than fleeing, so three Bite Bugs give three entries.</summary>
    public ImmutableArray<int> Defeated { get; init; } = [];
    /// <summary>Models the party successfully mugged, once each.</summary>
    public ImmutableArray<int> Mugged { get; init; } = [];
    /// <summary>Models the party turned into cards, once each.</summary>
    public ImmutableArray<int> Carded { get; init; } = [];
    /// <summary>Successful Draws (a Stock that gained magic, or a Cast) of a magic spell, once per model and spell.</summary>
    public ImmutableArray<BestiaryDraw> Draws { get; init; } = [];
    /// <summary>Items that actually entered the inventory through Mug, once per model and item.</summary>
    public ImmutableArray<BestiaryItem> Steals { get; init; } = [];
    /// <summary>Devour effects the party received, once per model and effect.</summary>
    public ImmutableArray<BestiaryDevour> Devours { get; init; } = [];

    public bool IsEmpty => Encountered.IsEmpty && Defeated.IsEmpty && Mugged.IsEmpty && Carded.IsEmpty && Draws.IsEmpty && Steals.IsEmpty && Devours.IsEmpty;

    public void Validate()
    {
        if (Encountered.IsDefault || Defeated.IsDefault || Mugged.IsDefault || Carded.IsDefault || Draws.IsDefault || Steals.IsDefault || Devours.IsDefault ||
            Encountered.Concat(Defeated).Concat(Mugged).Concat(Carded).Any(model => !BestiaryProfile.IsModel(model)) ||
            Draws.Any(draw => !BestiaryProfile.IsModel(draw.ModelId) || !BestiaryProfile.IsMagic(draw.MagicId)) ||
            Steals.Any(item => !BestiaryProfile.IsModel(item.ModelId) || !BestiaryProfile.IsItem(item.ItemId)) ||
            Devours.Any(devour => !BestiaryProfile.IsModel(devour.ModelId) || !BestiaryProfile.IsDevourEffect(devour.EffectId)))
        {
            throw new InvalidDataException("Bestiary observation contains an invalid enemy model, magic or item id.");
        }
    }
}

public readonly record struct BestiaryDraw(int ModelId, int MagicId);

public readonly record struct BestiaryItem(int ModelId, int ItemId);

/// <param name="EffectId">The index in the kernel's Devour effect table.</param>
public readonly record struct BestiaryDevour(int ModelId, int EffectId);

/// <summary>The Bestiary facts one enemy model has in a playthrough, beyond its Scan flag and its drops.</summary>
public sealed record BestiaryEnemyRecord
{
    public int Defeats { get; init; }
    public bool Mugged { get; init; }
    public bool Carded { get; init; }
    /// <summary>Scanned in a finished run that New Game+ carried over. The current run's scans stay in <see cref="GameState.ScannedModels"/>.</summary>
    public bool ScannedBefore { get; init; }
    public ImmutableSortedSet<int> DrawnMagic { get; init; } = ImmutableSortedSet<int>.Empty;
    public ImmutableSortedSet<int> StolenItems { get; init; } = ImmutableSortedSet<int>.Empty;
    public ImmutableSortedSet<int> DevourEffects { get; init; } = ImmutableSortedSet<int>.Empty;
}

/// <summary>
/// The save-owned Bestiary of one playthrough: every model met, with counters and facts the native owners do not keep.
/// A new game starts empty, a loaded save restores it, and New Game+ carries it over with the finished run's scans.
/// </summary>
public sealed record BestiaryRecord
{
    public ImmutableSortedDictionary<int, BestiaryEnemyRecord> Enemies { get; init; } = ImmutableSortedDictionary<int, BestiaryEnemyRecord>.Empty;

    /// <summary>Adds one committed battle's observation.</summary>
    public BestiaryRecord Record(BestiaryBattleObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        observation.Validate();
        if (observation.IsEmpty)
        {
            return this;
        }
        ImmutableSortedDictionary<int, BestiaryEnemyRecord>.Builder enemies = Enemies.ToBuilder();
        void Update(int model, Func<BestiaryEnemyRecord, BestiaryEnemyRecord> change) => enemies[model] = change(enemies.GetValueOrDefault(model) ?? new());
        foreach (int model in observation.Encountered)
        {
            Update(model, enemy => enemy);
        }
        foreach (int model in observation.Defeated)
        {
            // Saturate rather than wrap.
            Update(model, enemy => enemy with { Defeats = enemy.Defeats == int.MaxValue ? int.MaxValue : enemy.Defeats + 1 });
        }
        foreach (int model in observation.Mugged)
        {
            Update(model, enemy => enemy with { Mugged = true });
        }
        foreach (int model in observation.Carded)
        {
            Update(model, enemy => enemy with { Carded = true });
        }
        foreach (BestiaryDraw draw in observation.Draws)
        {
            Update(draw.ModelId, enemy => enemy with { DrawnMagic = enemy.DrawnMagic.Add(draw.MagicId) });
        }
        foreach (BestiaryItem steal in observation.Steals)
        {
            Update(steal.ModelId, enemy => enemy with { Mugged = true, StolenItems = enemy.StolenItems.Add(steal.ItemId) });
        }
        foreach (BestiaryDevour devour in observation.Devours)
        {
            Update(devour.ModelId, enemy => enemy with { DevourEffects = enemy.DevourEffects.Add(devour.EffectId) });
        }
        return this with { Enemies = enemies.ToImmutable() };
    }

    /// <summary>Keeps a finished run's enemy scans for New Game+, whose native Scan flags start empty.</summary>
    public BestiaryRecord CarryScans(NativeScannedModels? scanned)
    {
        if (scanned is null)
        {
            return this;
        }
        ImmutableSortedDictionary<int, BestiaryEnemyRecord>.Builder enemies = Enemies.ToBuilder();
        for (int model = 0; model <= BestiaryProfile.MaximumModelId && NativeScannedModels.CanTrack(false, model); model++)
        {
            if (scanned.Contains(model))
            {
                enemies[model] = (enemies.GetValueOrDefault(model) ?? new()) with { ScannedBefore = true };
            }
        }
        return this with { Enemies = enemies.ToImmutable() };
    }

    public static void Validate(BestiaryRecord record)
    {
        if (record?.Enemies is null || record.Enemies.Any(pair => !BestiaryProfile.IsModel(pair.Key) || pair.Value is null || pair.Value.Defeats < 0 ||
            pair.Value.DrawnMagic is null || pair.Value.DrawnMagic.Any(magic => !BestiaryProfile.IsMagic(magic)) ||
            pair.Value.StolenItems is null || pair.Value.StolenItems.Any(item => !BestiaryProfile.IsItem(item)) ||
            pair.Value.DevourEffects is null || pair.Value.DevourEffects.Any(effect => !BestiaryProfile.IsDevourEffect(effect))))
        {
            throw new InvalidDataException("The saved Bestiary has an invalid enemy model, counter, magic, item or Devour effect.");
        }
    }
}

/// <summary>Bestiary progress for one enemy model, as the menu reads it.</summary>
public sealed class BestiaryEnemyProgress
{
    public bool Encountered { get; set; }
    public bool Scanned { get; set; }
    public int Defeats { get; set; }
    public bool Mugged { get; set; }
    public bool Carded { get; set; }
    public SortedSet<int> DrawnMagic { get; set; } = new();
    /// <summary>Item ids this enemy has actually dropped into the inventory.</summary>
    public SortedSet<int> DroppedItems { get; set; } = new();
    /// <summary>Item ids actually stolen from this enemy with Mug.</summary>
    public SortedSet<int> StolenItems { get; set; } = new();
    /// <summary>Kernel Devour effects received from this enemy.</summary>
    public SortedSet<int> DevourEffects { get; set; } = new();
}

/// <summary>
/// A read-only view of one playthrough's Bestiary, built from the save-owned owners: the Bestiary record, the native
/// Scan flags and the granted-drop history. Reading it never changes the game state.
/// </summary>
public sealed class BestiaryProfile
{
    public const int MaximumModelId = 999;
    public const int MaximumMagicId = 63;
    public const int MaximumItemId = 255;
    public const int MaximumDevourEffectId = 255;

    public SortedDictionary<int, BestiaryEnemyProgress> Enemies { get; } = new();

    public BestiaryEnemyProgress? Find(int modelId) => Enemies.GetValueOrDefault(modelId);

    public static BestiaryProfile Project(GameState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return Project(state.Bestiary, state.ScannedModels, state.KnownDrops);
    }

    /// <summary>
    /// Every model with a Bestiary fact, a Scan flag or a granted drop counts as met, so saves from before the Bestiary
    /// show what their native owners already know.
    /// </summary>
    public static BestiaryProfile Project(BestiaryRecord record, NativeScannedModels? scanned, BattleDropHistory drops)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(drops);
        BestiaryProfile profile = new();
        foreach ((int model, BestiaryEnemyRecord facts) in record.Enemies)
        {
            BestiaryEnemyProgress progress = profile.Entry(model);
            progress.Defeats = facts.Defeats;
            progress.Mugged = facts.Mugged;
            progress.Carded = facts.Carded;
            progress.Scanned = facts.ScannedBefore;
            progress.DrawnMagic.UnionWith(facts.DrawnMagic);
            progress.StolenItems.UnionWith(facts.StolenItems);
            progress.DevourEffects.UnionWith(facts.DevourEffects);
        }
        foreach ((int model, ImmutableSortedSet<int> items) in drops.ItemsByModel)
        {
            if (IsModel(model))
            {
                profile.Entry(model).DroppedItems.UnionWith(items.Where(IsItem));
            }
        }
        if (scanned is not null)
        {
            for (int model = 0; model <= MaximumModelId && NativeScannedModels.CanTrack(false, model); model++)
            {
                if (scanned.Contains(model))
                {
                    profile.Entry(model).Scanned = true;
                }
            }
        }
        return profile;
    }

    private BestiaryEnemyProgress Entry(int model)
    {
        if (!Enemies.TryGetValue(model, out BestiaryEnemyProgress? progress))
        {
            progress = new() { Encountered = true };
            Enemies.Add(model, progress);
        }
        return progress;
    }

    internal static bool IsModel(int model) => model is >= 0 and <= MaximumModelId;
    internal static bool IsMagic(int magic) => magic is > 0 and <= MaximumMagicId;
    internal static bool IsItem(int item) => item is > 0 and <= MaximumItemId;
    internal static bool IsDevourEffect(int effect) => effect is >= 0 and <= MaximumDevourEffectId;
}
