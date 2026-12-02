using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public sealed record NativeMenuRuleMods(NativeMenuRules Rules, IReadOnlySet<string> PackageIds)
{
    internal const string Contract = "native-menu-rules-v1";
    internal const string Path = "tables/menu-rules.json";
    private const int MaximumSize = 4096;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, int? SeeDExamLevelDivisor, int? SeeDRankPointCap, int? WeaponRemodelPriceMultiplier, ShopWorld[]? CallShops);
    private sealed record ShopWorld([property: JsonRequired] int Id, [property: JsonRequired] bool DreamWorld);

    public static bool TryPrepare(ModCatalogSnapshot catalog, out NativeMenuRuleMods mods, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        if (catalog.PreparedNativeMenuRules is { } prepared)
        {
            mods = prepared;
            diagnostics = [];
            return true;
        }
        HashSet<string> owners = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, ModPackage> packages = catalog.Packages.Where(package => package.Status == ModEffectiveStatus.Active).ToDictionary(package => package.Id, StringComparer.OrdinalIgnoreCase);
        List<ModDiagnostic> errors = [];
        int? divisor = null;
        int? cap = null;
        int? price = null;
        var shops = ImmutableSortedDictionary.CreateBuilder<int, bool>();
        foreach (ModFile file in catalog.Files)
        {
            if (file.Format != ModFormat.Memoria || !(file.CompatibilityContract == Contract || file.CompatibilityContract is null && file.RelativePath.Equals(Path, StringComparison.OrdinalIgnoreCase)) ||
                !packages.TryGetValue(file.PackageId, out ModPackage? package))
            {
                continue;
            }
            try
            {
                if (package.Descriptor is null && file.CompatibilityDescriptor is null)
                {
                    throw new InvalidDataException("Native menu rules require a native mod descriptor.");
                }
                if (file.AbsolutePath is { } physical && ModResourcePath.GetAbsolutePath(package.ResourceRoot, NativeModDescriptor.FileName, file.RelativePath) != physical)
                {
                    throw new InvalidDataException("Native menu rules must be inside their mod directory.");
                }
                if (file.ContentStamp is { Length: > MaximumSize })
                {
                    throw new InvalidDataException("The native menu rule document exceeds its size limit.");
                }
                byte[] bytes = file.ReadBytes();
                Document? document = bytes.Length <= MaximumSize ? JsonSerializer.Deserialize<Document>(bytes, Json) : null;
                if (document is not { SchemaVersion: 1 } || document is { SeeDExamLevelDivisor: null, SeeDRankPointCap: null, WeaponRemodelPriceMultiplier: null } && (document.CallShops?.Length ?? 0) == 0 ||
                    document.CallShops is { } callShops && (callShops.Any(shop => shop is null) || callShops.Select(shop => shop.Id).Distinct().Count() != callShops.Length))
                {
                    throw new InvalidDataException("Native menu rules require schema version 1 and at least one typed operation.");
                }
                var shopsInDocument = (document.CallShops ?? []).ToImmutableSortedDictionary(shop => shop.Id, shop => shop.DreamWorld);
                NativeMenuRules values = new()
                {
                    SeeDExamLevelDivisor = document.SeeDExamLevelDivisor ?? NativeMenuRules.Original.SeeDExamLevelDivisor,
                    SeeDRankPointCap = document.SeeDRankPointCap ?? NativeMenuRules.OriginalSeeDRankPointCap,
                    WeaponRemodelPriceMultiplier = document.WeaponRemodelPriceMultiplier,
                    CallShopDreamWorld = shopsInDocument
                };
                values.Validate();
                divisor ??= document.SeeDExamLevelDivisor;
                cap ??= document.SeeDRankPointCap;
                price ??= document.WeaponRemodelPriceMultiplier;
                foreach ((int id, bool dreamWorld) in shopsInDocument)
                {
                    shops.TryAdd(id, dreamWorld);
                }
                owners.Add(file.PackageId);
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                errors.Add(new("Memoria.InvalidNativeMenuRule", exception.Message, file.PackageId, file.RelativePath));
            }
        }
        mods = new(new NativeMenuRules { SeeDExamLevelDivisor = divisor ?? NativeMenuRules.Original.SeeDExamLevelDivisor, SeeDRankPointCap = cap ?? NativeMenuRules.OriginalSeeDRankPointCap, WeaponRemodelPriceMultiplier = price, CallShopDreamWorld = shops.ToImmutable() }, owners);
        diagnostics = errors.AsReadOnly();
        return errors.Count == 0;
    }
}
