using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public sealed record BattleDrawMods(BattleDrawPolicy? Policy, IReadOnlySet<string> PackageIds, int? JunctionFullStockAt = null, bool RequireFieldMagicForSpell = false, bool CapStatJunctionStockAtLevel = false)
{
    internal const string Contract = "native-battle-draw-v1";
    internal const string FixedRollCapability = "native-battle-draw-fixed-roll-v1";
    public const string PayloadPath = "gameplay/battle-draw.json";
    internal const string InvalidDocument = "Memoria.InvalidBattleDrawRules";
    private const int MaximumDocumentSize = 32 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false
    };
    private sealed record Document([property: JsonRequired] int SchemaVersion, BattleDrawQuantityRule? Quantity, BattleDrawCastRule? Cast, int? JunctionFullStockAt, uint? StockPreservingPassiveMask, bool? RequireBattleMagicForSpell, bool? RequireFieldMagicForSpell, bool? CapStatJunctionStockAtLevel);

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
        int? junctionFullStockAt = null;
        bool? capStatJunctionStockAtLevel = null;
        uint? stockPreservingPassiveMask = null;
        bool? requireBattleMagicForSpell = null;
        bool? requireFieldMagicForSpell = null;
        HashSet<string> owners = new(StringComparer.OrdinalIgnoreCase);
        HashSet<(string PackageId, string Rule)> declared = [];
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
                if (document.Quantity is not null && !declared.Add((package.Id, nameof(Document.Quantity)))
                    || document.Cast is not null && !declared.Add((package.Id, nameof(Document.Cast)))
                    || document.CapStatJunctionStockAtLevel is not null && !declared.Add((package.Id, nameof(Document.CapStatJunctionStockAtLevel)))
                    || document.JunctionFullStockAt is not null && !declared.Add((package.Id, nameof(Document.JunctionFullStockAt)))
                    || document.StockPreservingPassiveMask is not null && !declared.Add((package.Id, nameof(Document.StockPreservingPassiveMask)))
                    || document.RequireBattleMagicForSpell is not null && !declared.Add((package.Id, nameof(Document.RequireBattleMagicForSpell)))
                    || document.RequireFieldMagicForSpell is not null && !declared.Add((package.Id, nameof(Document.RequireFieldMagicForSpell))))
                {
                    throw new InvalidDataException($"'{package.Name}' declares a battle Draw rule more than once.");
                }
                if (quantity is null && document.Quantity is not null || cast is null && document.Cast is not null
                    || junctionFullStockAt is null && document.JunctionFullStockAt is not null
                    || capStatJunctionStockAtLevel is null && document.CapStatJunctionStockAtLevel is not null
                    || stockPreservingPassiveMask is null && document.StockPreservingPassiveMask is not null
                    || requireBattleMagicForSpell is null && document.RequireBattleMagicForSpell is not null
                    || requireFieldMagicForSpell is null && document.RequireFieldMagicForSpell is not null)
                {
                    owners.Add(package.Id);
                }
                quantity ??= document.Quantity;
                cast ??= document.Cast;
                junctionFullStockAt ??= document.JunctionFullStockAt;
                capStatJunctionStockAtLevel ??= document.CapStatJunctionStockAtLevel;
                stockPreservingPassiveMask ??= document.StockPreservingPassiveMask;
                requireBattleMagicForSpell ??= document.RequireBattleMagicForSpell;
                requireFieldMagicForSpell ??= document.RequireFieldMagicForSpell;
            }
            catch (Exception exception) when (exception is JsonException or IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
            {
                errors.Add(new(InvalidDocument, exception.Message, file.PackageId, file.RelativePath));
            }
        }

        diagnostics = errors.AsReadOnly();
        BattleDrawPolicy? battlePolicy = quantity is null && cast is null && stockPreservingPassiveMask is null && requireBattleMagicForSpell is not true ? null
            : new(quantity, cast) { StockPreservingPassiveMask = stockPreservingPassiveMask ?? 0, RequireBattleMagicForSpell = requireBattleMagicForSpell ?? false };
        result = errors.Count == 0 ? new(battlePolicy, owners, junctionFullStockAt, requireFieldMagicForSpell ?? false, capStatJunctionStockAtLevel ?? false)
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
        if (document.JunctionFullStockAt is < 1 or > 100 || document.StockPreservingPassiveMask == 0
            || document is { Quantity: null, Cast: null, JunctionFullStockAt: null, CapStatJunctionStockAtLevel: null, StockPreservingPassiveMask: null, RequireBattleMagicForSpell: null, RequireFieldMagicForSpell: null })
        {
            throw new InvalidDataException("A battle Draw document requires a native rule and bounded rule values.");
        }
        document.Quantity?.Validate();
        document.Cast?.Validate();
        if (document.StockPreservingPassiveMask is uint mask && (!System.Numerics.BitOperations.IsPow2(mask) || mask > 0x800000))
        {
            throw new InvalidDataException("A stock-preserving passive must select one native character ability flag.");
        }
        return document;
    }
}
