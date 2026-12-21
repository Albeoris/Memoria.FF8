using System.Collections.Immutable;
using System.Text.Json;

namespace Memoria.FF8.Runtime;

/// <summary>What one finished battle revealed about its enemies, keyed by battle model (c0mNNN).</summary>
public sealed record BestiaryBattleObservation
{
    /// <summary>Models that took part in the battle, once each.</summary>
    public ImmutableArray<int> Encountered { get; init; } = [];
    /// <summary>Models the party scanned, once each.</summary>
    public ImmutableArray<int> Scanned { get; init; } = [];
    /// <summary>One entry per enemy taken out by any means other than fleeing, so three Bite Bugs give three entries.</summary>
    public ImmutableArray<int> Defeated { get; init; } = [];
    /// <summary>Models the party successfully mugged, once each.</summary>
    public ImmutableArray<int> Mugged { get; init; } = [];
    /// <summary>Successful Draws (Stock or Cast) of a magic spell, once per model and spell.</summary>
    public ImmutableArray<BestiaryDraw> Draws { get; init; } = [];

    public bool IsEmpty => Encountered.IsEmpty && Scanned.IsEmpty && Defeated.IsEmpty && Mugged.IsEmpty && Draws.IsEmpty;
}

public readonly record struct BestiaryDraw(int ModelId, int MagicId);

/// <summary>Bestiary progress for one enemy model.</summary>
public sealed class BestiaryEnemyProgress
{
    public bool Encountered { get; set; }
    public bool Scanned { get; set; }
    public int Defeats { get; set; }
    public bool Mugged { get; set; }
    public SortedSet<int> DrawnMagic { get; set; } = new();

    internal BestiaryEnemyProgress Copy() => new() { Encountered = Encountered, Scanned = Scanned, Defeats = Defeats, Mugged = Mugged, DrawnMagic = new(DrawnMagic) };
}

/// <summary>The Bestiary shared by every save of one player profile, like the achievement profile.</summary>
public sealed class BestiaryProfile
{
    public const int CurrentSchemaVersion = 1;
    public const int MaximumModelId = 999;
    public const int MaximumMagicId = 63;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public SortedDictionary<int, BestiaryEnemyProgress> Enemies { get; set; } = new();

    public BestiaryEnemyProgress? Find(int modelId) => Enemies.GetValueOrDefault(modelId);

    /// <summary>Adds one battle's observation and returns whether anything changed.</summary>
    public bool Record(BestiaryBattleObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        Validate(observation);
        bool changed = false;
        foreach (int model in observation.Encountered)
        {
            changed |= Mark(model, progress => progress.Encountered, progress => progress.Encountered = true);
        }
        foreach (int model in observation.Scanned)
        {
            changed |= Mark(model, progress => progress.Scanned, progress => progress.Scanned = true);
        }
        foreach (int model in observation.Mugged)
        {
            changed |= Mark(model, progress => progress.Mugged, progress => progress.Mugged = true);
        }
        foreach (int model in observation.Defeated)
        {
            BestiaryEnemyProgress progress = Entry(model);
            // Saturate: the counter only has to reach the largest unlock threshold.
            progress.Defeats = progress.Defeats == int.MaxValue ? int.MaxValue : progress.Defeats + 1;
            changed = true;
        }
        foreach (BestiaryDraw draw in observation.Draws)
        {
            changed |= Entry(draw.ModelId).DrawnMagic.Add(draw.MagicId);
        }
        return changed;
    }

    // Every model that gained progress has also been met, even if its battle predates the encounter rule.
    private BestiaryEnemyProgress Entry(int model)
    {
        if (!Enemies.TryGetValue(model, out BestiaryEnemyProgress? progress))
        {
            progress = new();
            Enemies.Add(model, progress);
        }
        progress.Encountered = true;
        return progress;
    }

    private bool Mark(int model, Func<BestiaryEnemyProgress, bool> read, Action<BestiaryEnemyProgress> set)
    {
        bool met = Enemies.TryGetValue(model, out BestiaryEnemyProgress? before) && before.Encountered;
        BestiaryEnemyProgress progress = Entry(model);
        bool known = read(progress);
        set(progress);
        return !met || !known;
    }

    public BestiaryProfile Copy() => new() { SchemaVersion = SchemaVersion, Enemies = new(Enemies.ToDictionary(pair => pair.Key, pair => pair.Value.Copy())) };

    public void Validate()
    {
        if (SchemaVersion != CurrentSchemaVersion || Enemies is null || Enemies.Any(pair => !IsModel(pair.Key) || pair.Value is null || pair.Value.Defeats < 0 || pair.Value.DrawnMagic is null || pair.Value.DrawnMagic.Any(magic => !IsMagic(magic))))
        {
            throw new InvalidDataException("Unsupported or invalid Bestiary profile.");
        }
    }

    private static void Validate(BestiaryBattleObservation observation)
    {
        if (observation.Encountered.IsDefault || observation.Scanned.IsDefault || observation.Defeated.IsDefault || observation.Mugged.IsDefault || observation.Draws.IsDefault ||
            observation.Encountered.Concat(observation.Scanned).Concat(observation.Defeated).Concat(observation.Mugged).Any(model => !IsModel(model)) ||
            observation.Draws.Any(draw => !IsModel(draw.ModelId) || !IsMagic(draw.MagicId)))
        {
            throw new InvalidDataException("Bestiary observation contains an invalid enemy model or magic id.");
        }
    }

    private static bool IsModel(int model) => model is >= 0 and <= MaximumModelId;
    private static bool IsMagic(int magic) => magic is > 0 and <= MaximumMagicId;
}

public interface IBestiaryRepository : IDisposable
{
    BestiaryProfile Load();
    void Save(BestiaryProfile profile);
}

/// <summary>One profile writer; a flushed replacement commits the whole Bestiary at once.</summary>
public sealed class FileBestiaryRepository : IBestiaryRepository
{
    private readonly string path;
    private readonly FileStream writerLock;

    public FileBestiaryRepository(string path)
    {
        this.path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(this.path)!);
        writerLock = new FileStream(this.path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public BestiaryProfile Load()
    {
        if (!File.Exists(path))
        {
            return new();
        }
        BestiaryProfile profile = JsonSerializer.Deserialize<BestiaryProfile>(File.ReadAllBytes(path)) ?? throw new InvalidDataException("Empty Bestiary profile.");
        profile.Validate();
        return profile;
    }

    public void Save(BestiaryProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        profile.Validate();
        string temporary = path + ".pending";
        using (FileStream stream = new(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            JsonSerializer.Serialize(stream, profile);
            stream.Flush(true);
        }
        File.Move(temporary, path, true);
    }

    public void Dispose() => writerLock.Dispose();
}
