using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public sealed record GuardianRosterDocument(int SchemaVersion, ImmutableArray<GuardianDefinition> Guardians)
{
    public const string PayloadPath = "gameplay/gf-definitions.json";
    internal const int MaximumSize = 128 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public static GuardianRosterDocument Parse(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > MaximumSize)
        {
            throw new InvalidDataException("Guardian Force definitions exceed the document size limit.");
        }
        GuardianRosterDocument document = JsonSerializer.Deserialize<GuardianRosterDocument>(json, Options) ?? throw new InvalidDataException("Missing Guardian Force definitions.");
        document.Validate();
        return document;
    }

    private void Validate()
    {
        if (SchemaVersion != 1 || Guardians.IsDefault)
        {
            throw new InvalidDataException("Expected version 1 and a Guardian Force array.");
        }
        GuardianDefinition.ValidateRoster(Guardians);
    }

    public string ToJson()
    {
        Validate();
        return JsonSerializer.Serialize(this, Options);
    }

    internal static ImmutableArray<GuardianDefinition> ReadActive(ModCatalogSnapshot catalog, IDictionary<string, ModPackage> packages, List<ModDiagnostic> errors, ImmutableArray<string>.Builder owners)
    {
        ImmutableArray<GuardianDefinition> roster = [];
        foreach (ModFile file in catalog.Files.Where(file => file.Format == ModFormat.Memoria && file.RelativePath.Equals(PayloadPath, StringComparison.OrdinalIgnoreCase)))
        {
            if (!packages.TryGetValue(file.PackageId, out ModPackage? package))
            {
                continue;
            }
            try
            {
                if (package.Descriptor is null || file.ContentStamp is { Length: > MaximumSize } ||
                    file.AbsolutePath is { } path && ModResourcePath.GetAbsolutePath(package.ResourceRoot, NativeModDescriptor.FileName, file.RelativePath) != path)
                {
                    throw new InvalidDataException("Guardian Force definitions require a bounded document inside a native package.");
                }
                GuardianRosterDocument document = Parse(new UTF8Encoding(false, true).GetString(file.ReadBytes()).TrimStart('\uFEFF'));
                ImmutableArray<GuardianDefinition> candidate = roster.AddRange(document.Guardians);
                GuardianDefinition.ValidateRoster(candidate);
                roster = candidate;
                if (!owners.Contains(package.Id))
                {
                    owners.Add(package.Id);
                }
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                errors.Add(new("Memoria.InvalidGuardianForceRules", exception.Message, file.PackageId, file.RelativePath));
            }
        }
        return roster;
    }
}
