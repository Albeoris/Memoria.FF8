using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public sealed record AngelWingMods(AngelWingPolicy? Policy, string? PackageId)
{
    public const string PayloadPath = "gameplay/angel-wing.json";
    private const int MaximumDocumentBytes = 128 * 1024;
    internal const string InvalidDocument = "Memoria.InvalidAngelWingRules";
    private static readonly AngelWingMods Empty = new(null, null);
    private static readonly JsonSerializerOptions DocumentOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        Converters =
        {
            new JsonStringEnumConverter<NativeStatusId>(allowIntegerValues: false),
            new JsonStringEnumConverter<AngelWingSpellSlot>(allowIntegerValues: false),
            new JsonStringEnumConverter<AngelWingElement>(allowIntegerValues: false)
        }
    };

    public static bool TryPrepare(ModCatalogSnapshot catalog, out AngelWingMods result, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        if (catalog.PreparedAngelWingMods is { } prepared)
        {
            result = prepared;
            diagnostics = [];
            return true;
        }

        Dictionary<string, ModPackage> packages = catalog.Packages.Where(package => package is { Format: ModFormat.Memoria, Status: ModEffectiveStatus.Active }).ToDictionary(package => package.Id, StringComparer.OrdinalIgnoreCase);
        List<ModDiagnostic> errors = [];
        foreach (ModDiagnostic notice in catalog.Diagnostics)
        {
            if (notice.PackageId is { } packageId && packages.ContainsKey(packageId) && notice.RelativePath is { } path &&
                (path.Equals(PayloadPath, StringComparison.OrdinalIgnoreCase) && notice.Code is "normalized-path-conflict" or "escaping-link-rejected" ||
                 path.Equals("gameplay", StringComparison.OrdinalIgnoreCase) && notice.Code == "escaping-link-rejected"))
            {
                errors.Add(new(InvalidDocument, notice.Message, packageId, path));
            }
        }

        result = Empty;
        foreach (ModFile file in catalog.FindAll(ModFormat.Memoria, PayloadPath))
        {
            if (!packages.TryGetValue(file.PackageId, out ModPackage? package))
            {
                continue;
            }
            try
            {
                if (package.Descriptor is null)
                {
                    throw new InvalidDataException("Angel Wing rules require a native mod descriptor.");
                }
                if (file.AbsolutePath is { } expected && ModResourcePath.GetAbsolutePath(package.RootDirectory, NativeModDescriptor.FileName, file.RelativePath) != expected)
                {
                    throw new InvalidDataException("The Angel Wing rules document must be inside its mod directory.");
                }
                AngelWingPolicy policy = Read(file);
                if (result.PackageId is { } owner)
                {
                    errors.Add(new("Memoria.ConflictingAngelWingRules", $"Angel Wing rules in '{owner}' and '{file.PackageId}' both own '{PayloadPath}'. Enable one package that supplies Angel Wing rules.", file.PackageId, file.RelativePath));
                }
                else
                {
                    result = new(policy, file.PackageId);
                }
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                errors.Add(new(InvalidDocument, exception.Message, file.PackageId, file.RelativePath));
            }
        }

        diagnostics = errors.AsReadOnly();
        if (errors.Count == 0)
        {
            return true;
        }
        result = Empty;
        return false;
    }

    internal static AngelWingPolicy Read(ModFile file)
    {
        if (file.ContentStamp is { Length: > MaximumDocumentBytes })
        {
            throw new InvalidDataException("The Angel Wing rules document exceeds its size limit.");
        }
        byte[] content = file.ReadBytes();
        if (content.Length > MaximumDocumentBytes)
        {
            throw new InvalidDataException("The Angel Wing rules document exceeds its size limit.");
        }
        AngelWingDocument? document = JsonSerializer.Deserialize<AngelWingDocument>(content, DocumentOptions);
        if (document?.SchemaVersion != 1 || document.Policy is null)
        {
            throw new InvalidDataException("Angel Wing rules require schemaVersion 1 and a policy object.");
        }
        document.Policy.Validate();
        return document.Policy;
    }

    private sealed record AngelWingDocument([property: JsonRequired] int SchemaVersion, [property: JsonRequired] AngelWingPolicy? Policy);
}
