using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public sealed record CommandSelectionMods(ImmutableArray<CompelledCommandExclusion> Exclusions, IReadOnlySet<string> PackageIds)
{
    public const string PayloadPath = "gameplay/command-selection.json";
    internal const string InvalidDocument = "Memoria.InvalidCommandSelectionRules";
    private const int MaximumDocumentBytes = 32 * 1024;
    private static readonly JsonSerializerOptions DocumentOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        Converters =
        {
            new JsonStringEnumConverter<NativeStatusId>(allowIntegerValues: false),
            new JsonStringEnumConverter<CompelledCommandKind>(allowIntegerValues: false)
        }
    };

    public static bool TryPrepare(ModCatalogSnapshot catalog, out CommandSelectionMods result, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        if (catalog.PreparedCommandSelectionMods is { } prepared)
        {
            result = prepared;
            diagnostics = [];
            return true;
        }
        Dictionary<string, ModPackage> active = catalog.Packages.Where(package => package.Status == ModEffectiveStatus.Active).ToDictionary(package => package.Id, StringComparer.OrdinalIgnoreCase);
        HashSet<string> owners = new(StringComparer.OrdinalIgnoreCase);
        HashSet<CompelledCommandExclusion> rules = [];
        List<ModDiagnostic> errors = [];
        foreach (ModFile file in catalog.Files.Where(IsCommandSelectionFile))
        {
            if (!active.TryGetValue(file.PackageId, out ModPackage? package))
            {
                continue;
            }
            try
            {
                if (package.Descriptor is null && file.CompatibilityDescriptor is null)
                {
                    throw new InvalidDataException("Command selection rules require a native mod descriptor.");
                }
                if (file.AbsolutePath is { } physical && ModResourcePath.GetAbsolutePath(package.ResourceRoot, NativeModDescriptor.FileName, file.RelativePath) != physical)
                {
                    throw new InvalidDataException("Command selection rules must be inside their mod directory.");
                }
                rules.UnionWith(Read(file));
                owners.Add(file.PackageId);
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                errors.Add(new(InvalidDocument, exception.Message, file.PackageId, file.RelativePath));
            }
        }
        diagnostics = errors.AsReadOnly();
        result = errors.Count == 0 ? new(rules.OrderBy(rule => rule.Status).ThenBy(rule => rule.Command).ToImmutableArray(), owners)
            : new([], new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        return errors.Count == 0;
    }

    private static bool IsCommandSelectionFile(ModFile file)
    {
        return file.Format == ModFormat.Memoria && (file.CompatibilityContract == CompatibilityPackages.CommandSelectionContract ||
            file.CompatibilityContract is null && file.RelativePath.Equals(PayloadPath, StringComparison.OrdinalIgnoreCase));
    }

    internal static ImmutableArray<CompelledCommandExclusion> Read(ModFile file)
    {
        if (file.ContentStamp is { Length: > MaximumDocumentBytes })
        {
            throw new InvalidDataException("The command selection document exceeds its size limit.");
        }
        byte[] bytes = file.ReadBytes();
        if (bytes.Length > MaximumDocumentBytes)
        {
            throw new InvalidDataException("The command selection document exceeds its size limit.");
        }
        Document? document = JsonSerializer.Deserialize<Document>(bytes, DocumentOptions);
        if (document?.SchemaVersion != 1 || document.Exclude.IsDefaultOrEmpty || document.Exclude.Length > 64 ||
            document.Exclude.Any(rule => rule is null || !Enum.IsDefined(rule.Status) || !Enum.IsDefined(rule.Command)) ||
            document.Exclude.Distinct().Count() != document.Exclude.Length)
        {
            throw new InvalidDataException("Command selection requires schemaVersion 1 and distinct status and automatic command exclusions.");
        }
        return document.Exclude;
    }

    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] ImmutableArray<CompelledCommandExclusion> Exclude);
}
