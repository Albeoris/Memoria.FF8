using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public sealed record BattleDrawMods(BattleDrawPolicy? Policy, IReadOnlySet<string> PackageIds)
{
    internal const string Contract = "native-battle-draw-v1";
    public const string PayloadPath = "gameplay/battle-draw.json";
    internal const string InvalidDocument = "Memoria.InvalidBattleDrawRules";
    private const int MaximumDocumentSize = 32 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false
    };
    private sealed record Document([property: JsonRequired] int SchemaVersion, BattleDrawQuantityRule? Quantity, BattleDrawCastRule? Cast);

    public static bool TryPrepare(ModCatalogSnapshot catalog, out BattleDrawMods result, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        if (catalog.PreparedBattleDrawMods is { } prepared)
        {
            result = prepared;
            diagnostics = [];
            return true;
        }

        Dictionary<string, ModPackage> packages = catalog.Packages.Where(package => package.Status == ModEffectiveStatus.Active).ToDictionary(package => package.Id, StringComparer.OrdinalIgnoreCase);
        BattleDrawQuantityRule? quantity = null;
        BattleDrawCastRule? cast = null;
        HashSet<string> owners = new(StringComparer.OrdinalIgnoreCase);
        HashSet<(string PackageId, bool Cast)> declared = [];
        List<ModDiagnostic> errors = [];
        foreach (ModFile file in catalog.Files.Where(IsInput))
        {
            if (!packages.TryGetValue(file.PackageId, out ModPackage? package))
            {
                continue;
            }

            try
            {
                if (package.Descriptor is null && file.CompatibilityDescriptor is null)
                {
                    throw new InvalidDataException("Battle Draw rules require a native mod descriptor.");
                }
                if (file.AbsolutePath is { } expected && ModResourcePath.GetAbsolutePath(package.ResourceRoot, NativeModDescriptor.FileName, file.RelativePath) != expected)
                {
                    throw new InvalidDataException("Battle Draw rules must be inside their mod directory.");
                }
                Document document = Read(file);
                if (document.Quantity is not null && !declared.Add((package.Id, false)) || document.Cast is not null && !declared.Add((package.Id, true)))
                {
                    throw new InvalidDataException($"'{package.Name}' declares a battle Draw rule more than once.");
                }
                if (quantity is null && document.Quantity is not null || cast is null && document.Cast is not null)
                {
                    owners.Add(package.Id);
                }
                quantity ??= document.Quantity;
                cast ??= document.Cast;
            }
            catch (Exception exception) when (exception is JsonException or IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
            {
                errors.Add(new(InvalidDocument, exception.Message, file.PackageId, file.RelativePath));
            }
        }

        diagnostics = errors.AsReadOnly();
        result = errors.Count == 0 ? new(quantity is null && cast is null ? null : new(quantity, cast), owners)
            : new(null, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        return errors.Count == 0;
    }

    private static bool IsInput(ModFile file)
    {
        return file.Format == ModFormat.Memoria && (file.CompatibilityContract == Contract || file.CompatibilityContract is null && file.RelativePath.Equals(PayloadPath, StringComparison.OrdinalIgnoreCase));
    }

    private static Document Read(ModFile file)
    {
        if (file.ContentStamp is { Length: > MaximumDocumentSize })
        {
            throw new InvalidDataException("Battle Draw rules exceed their document size limit.");
        }
        byte[] source = file.ReadBytes();
        Document? document = source.Length <= MaximumDocumentSize ? JsonSerializer.Deserialize<Document>(source, Json) : null;
        if (document is not { SchemaVersion: 1 })
        {
            throw new InvalidDataException("Battle Draw rules require a bounded schema version 1 document.");
        }
        new BattleDrawPolicy(document.Quantity, document.Cast).Validate();
        return document;
    }
}
