using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public readonly record struct Ff7ResourceContext(int FieldId, int PPV, int CloudWeapon, int BarretWeapon, int AerisWeapon, int CidWeapon);

public sealed record Ff7ReplacementSource(string Path, Func<string> Resolve, Func<Ff7ResourceContext, bool>? Condition = null);

public sealed partial class Ff7Installation
{
    private sealed record Source(string Name, ReplacementTarget Target, Lazy<string> Path, int Condition);
    private sealed record ConditionalSources(Source[] Files, Func<Ff7ResourceContext, bool>[] Conditions, Func<string, Ff7MenuPortrait>? DecodePortrait, Func<string, PcTextureImage>? DecodeTexture);

    private ConditionalSources? SourceTable { get; init; }
    private Ff7Installation? BaseSelection { get; init; }
    private bool[]? ActiveConditions { get; init; }

    /// <summary>Only resources reselected by the session at their load boundaries support dynamic conditions.</summary>
    public static bool SupportsConditionalReplacement(string path, bool isFieldCondition = false)
    {
        if (ParseTarget(path, null) is not { } target)
        {
            return false;
        }
        if (target.Member is null && target.Image is null)
        {
            if (isFieldCondition && target.File.StartsWith("music/", StringComparison.Ordinal))
            {
                return Path.GetExtension(path).ToLowerInvariant() is ".ogg" or ".wav";
            }
            return target.File.StartsWith("movies/", StringComparison.Ordinal) && target.File.EndsWith(".ogg", StringComparison.Ordinal);
        }
        return target.File switch
        {
            "field/flevel.lgp" => target.Member != "maplist",
            "field/char.lgp" or "battle/battle.lgp" or "wm/world_us.lgp" or "minigame/chocobo.lgp" or "minigame/high-us.lgp" => true,
            "menu/menu_us.lgp" => target.ExternalPortrait || target.Member is { } member && Ff7MenuResources.IsPortraitTexture(member),
            _ => false
        };
    }

    // Values common to both verified releases allow inspection before an installation is selected.
    public static byte? OriginalModMarker(uint address) => address switch
    {
        0x719C60 => 137,
        0x914B1A or 0x914B1D or 0x914B1E or 0x914B20 or 0x913FAE => 0,
        0x92229B => 14,
        _ => null
    };

    /// <summary>Reads only known, unmodified compatibility markers from the verified original PC image.</summary>
    public byte ReadOriginalModMarker(uint address)
    {
        if (OriginalModMarker(address) is not { } expected)
        {
            throw new NotSupportedException("Unknown FFVII compatibility marker.");
        }
        if (!HasDigitalDiscMedia)
        {
            throw new InvalidDataException("FFVII compatibility markers require a supported PC installation profile.");
        }
        byte actual = PcExecutableImage.ReadVirtual(address, 1)[0];
        return actual == expected ? actual : throw new InvalidDataException("Unexpected FFVII original compatibility marker.");
    }

    public bool HasConditionalReplacements => SourceTable is not null;

    /// <summary>Compare the selected track without extracting either source on the game thread.</summary>
    public bool HasSameMusicSource(Ff7Installation other, string name)
    {
        string key = $"music/{name}";
        return ReferenceEquals(pcExecutableImage, other.pcExecutableImage) && ReferenceEquals(replacements?.Files.GetValueOrDefault(key), other.replacements?.Files.GetValueOrDefault(key));
    }

    /// <summary>Sources are ordered from lowest to highest priority. The initial view contains only unconditional files.</summary>
    public Ff7Installation WithConditionalReplacements(IEnumerable<Ff7ReplacementSource> sources, Func<string, Ff7MenuPortrait>? decodePortrait = null, Func<string, PcTextureImage>? decodeTexture = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        Dictionary<Func<Ff7ResourceContext, bool>, int> conditions = [];
        List<Source> files = [];
        foreach (Ff7ReplacementSource item in sources)
        {
            if (ReplacementForLanguage(item.Path, Language) is not { } target)
            {
                continue;
            }
            int index = -1;
            if (item.Condition is { } test && !conditions.TryGetValue(test, out index))
            {
                index = conditions.Count;
                conditions.Add(test, index);
            }
            files.Add(new(item.Path, target, new(() => ValidatePath(item.Path, item.Resolve())), index));
        }
        ConditionalSources table = new(files.ToArray(), conditions.OrderBy(pair => pair.Value).Select(pair => pair.Key).ToArray(), decodePortrait, decodeTexture);
        return SelectSources(table, null);
    }

    /// <summary>Selections are immutable so suspended sessions and in-flight loads retain their own view.</summary>
    public Ff7Installation ForContext(Ff7ResourceContext context)
    {
        if (SourceTable is not { } table)
        {
            return this;
        }
        Span<bool> matches = table.Conditions.Length <= 256 ? stackalloc bool[table.Conditions.Length] : new bool[table.Conditions.Length];
        for (int i = 0; i < table.Conditions.Length; i++)
        {
            matches[i] = table.Conditions[i](context);
        }
        if (!matches.Contains(true))
        {
            return BaseSelection ?? this;
        }
        if (matches.SequenceEqual(ActiveConditions))
        {
            return this;
        }
        return SelectSources(table, matches.ToArray());
    }

    private Ff7Installation SelectSources(ConditionalSources table, bool[]? matches)
    {
        // A lower-priority file hidden by a matching variant need never be extracted.
        IEnumerable<Source> selected = table.Files.Reverse().Where(file => file.Condition < 0 || matches?[file.Condition] == true).DistinctBy(file => file.Name, StringComparer.OrdinalIgnoreCase).Reverse();
        Replacements selectedFiles = new(selected, Language, table.DecodePortrait, table.DecodeTexture);
        return new Ff7Installation(RootDirectory, DataDirectory, Language, Layout, Profile, installedResources, selectedFiles, pcExecutableImage)
        {
            Localizer = Localizer,
            ModOptions = ModOptions,
            SourceTable = table.Conditions.Length == 0 ? null : table,
            ActiveConditions = matches,
            BaseSelection = matches is null ? null : BaseSelection ?? this
        };
    }

    private static ReplacementTarget? ReplacementForLanguage(string name, string language)
    {
        ReplacementTarget? target = ParseTarget(name, language);
        if (target is null && !SupportsReplacement(name))
        {
            throw new NotSupportedException($"Unsupported FFVII replacement '{name}'.");
        }
        return target;
    }
}
