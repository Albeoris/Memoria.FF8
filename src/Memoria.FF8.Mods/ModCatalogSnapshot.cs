using System.Collections.Immutable;
using System.Collections.ObjectModel;

namespace Memoria.FF8.Mods;

public sealed class ModCatalogSnapshot
{
    private readonly Dictionary<ModFormat, Dictionary<string, IReadOnlyList<ModFile>>> index = [];

    public ModCatalogSnapshot(long generation, IEnumerable<ModPackage> packages, IEnumerable<ModFile> files, IEnumerable<ModDiagnostic>? diagnostics = null)
    {
        Generation = generation;
        Packages = Array.AsReadOnly(packages.ToArray());
        Files = Array.AsReadOnly(files.ToArray());
        Diagnostics = Array.AsReadOnly(diagnostics?.ToArray() ?? []);
        foreach (ModFormat format in Enum.GetValues<ModFormat>())
        {
            Dictionary<string, IReadOnlyList<ModFile>> entries = new(StringComparer.OrdinalIgnoreCase);
            foreach (IGrouping<string, ModFile> group in Files.Where(file => file.Format == format).GroupBy(file => file.RelativePath, StringComparer.OrdinalIgnoreCase))
            {
                entries.Add(group.Key, Array.AsReadOnly(group.ToArray()));
            }
            index.Add(format, entries);
        }
    }

    internal ImmutableDictionary<string, int> StatusPreferences { get; init; } = ImmutableDictionary<string, int>.Empty;
    internal IReadOnlyDictionary<string, Localization.Ff7Localization>? PreparedFf7Localizations { get; set; }

    public bool HasFf7Translation(string packageId) => PreparedFf7Localizations?.Values.Any(translation => translation.Includes(packageId)) ?? Packages.Any(package => package.Id == packageId && package.HasFf7Localization && package.Status == ModEffectiveStatus.Active);
    internal StatusMods? PreparedStatusMods { get; set; }
    internal NativeGameplayRules? PreparedNativeGameplayRules { get; set; }
    internal NativeMenuRuleMods? PreparedNativeMenuRules { get; set; }
    internal NativeTutorialUnavailabilityMods? PreparedNativeTutorialUnavailability { get; set; }
    internal IReadOnlyList<StartupArtworkSlide>? PreparedStartupSlides { get; set; }
    internal IReadOnlySet<ModFile>? PreparedStartupSlideSources { get; set; }
    internal BattleDrawMods? PreparedBattleDrawMods { get; set; }
    internal BattleStatusTimingMods? PreparedBattleStatusTimingMods { get; set; }
    internal GuardianForceRules? PreparedGuardianForceRules { get; set; }
    internal AngelWingMods? PreparedAngelWingMods { get; set; }
    internal CommandSelectionMods? PreparedCommandSelectionMods { get; set; }
    internal PostActionHpCostMods? PreparedPostActionHpCostMods { get; set; }
    public bool Hardcore { get; init; }
    public long Generation { get; }
    public IReadOnlyList<UiAppearancePreset> UiAppearancePresets { get; internal set; } = [];
    public ReadOnlyCollection<ModPackage> Packages { get; private set; }
    public ReadOnlyCollection<ModFile> Files { get; }
    public ReadOnlyCollection<ModDiagnostic> Diagnostics { get; private set; }

    internal ModCatalogSnapshot WithPublication(IEnumerable<ModDiagnostic> diagnostics, IEnumerable<ModPackage>? packages = null)
    {
        // Publication keeps the file index and all prepared state for this generation.
        ModCatalogSnapshot published = (ModCatalogSnapshot)MemberwiseClone();
        published.Diagnostics = Array.AsReadOnly(diagnostics.ToArray());
        if (packages is not null)
        {
            published.Packages = Array.AsReadOnly(packages.ToArray());
        }
        return published;
    }

    /// <summary>Retains the exact package generations referenced by this publication.</summary>
    public IDisposable RetainResourceBackings()
    {
        ModPackageReadGenerations backings = new(reclaimOnDispose: false);
        try
        {
            foreach (ModPackage package in Packages)
            {
                if (package.BackingPath is { } backing)
                {
                    backings.RetainBacking(backing);
                }
            }
            return backings;
        }
        catch
        {
            backings.Dispose();
            throw;
        }
    }

    public IReadOnlyList<ModFile> FindAll(ModFormat format, string relativePath)
    {
        return index[format].TryGetValue(NormalizePath(relativePath), out IReadOnlyList<ModFile>? files) ? files : Array.Empty<ModFile>();
    }

    public static string NormalizePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string normalized = path.Replace('\\', '/');
        if (normalized.StartsWith('/') || Path.IsPathRooted(normalized) || normalized.Contains(':'))
        {
            throw new ArgumentException("A mod address must be relative to its package.", nameof(path));
        }
        bool canonical = true;
        ReadOnlySpan<char> remaining = normalized;
        while (true)
        {
            int slash = remaining.IndexOf('/');
            ReadOnlySpan<char> part = slash < 0 ? remaining : remaining[..slash];
            if (part.IsEmpty || part.SequenceEqual(".") || part.SequenceEqual(".."))
            {
                canonical = false;
                break;
            }
            if (slash < 0)
            {
                break;
            }
            remaining = remaining[(slash + 1)..];
        }
        if (canonical)
        {
            return normalized;
        }
        List<string> parts = [];
        foreach (string part in normalized.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".")
            {
                continue;
            }
            if (part == "..")
            {
                if (parts.Count == 0)
                {
                    throw new ArgumentException("A mod address escapes its package.", nameof(path));
                }
                parts.RemoveAt(parts.Count - 1);
                continue;
            }
            parts.Add(part);
        }
        if (parts.Count == 0)
        {
            throw new ArgumentException("A mod address must identify a file.", nameof(path));
        }
        return string.Join('/', parts);
    }
}
