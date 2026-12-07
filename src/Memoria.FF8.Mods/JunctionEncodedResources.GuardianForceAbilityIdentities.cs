using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods;

public static partial class JunctionEncodedResources
{
    public const string GuardianForceAbilityIdentitiesPath = "tables/gf-ability-identities.json";
    public const string GuardianForceAbilityIdentityContract = "native-gf-ability-identities-v1";
    private static readonly JsonSerializerOptions GuardianForceAbilityIdentityJson = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false
    };

    internal static NativeGuardianForceAbilityIdentityMap ReadGuardianForceAbilityIdentityMap(ModFile mapping)
    {
        const int maximumMapBytes = 64 * 1024;
        if (mapping.ContentStamp is { Length: > maximumMapBytes })
        {
            throw new InvalidDataException("The GF ability identity map exceeds its document size limit.");
        }
        byte[] document = mapping.ReadBytes();
        NativeGuardianForceAbilityIdentityMap? map = document.Length <= maximumMapBytes ? JsonSerializer.Deserialize<NativeGuardianForceAbilityIdentityMap>(document, GuardianForceAbilityIdentityJson) : null;
        if (map is null)
        {
            throw new InvalidDataException("The GF ability identity map requires a bounded document.");
        }
        map.Validate();
        return map;
    }

    private static void NormalizeGuardianForceAbilityIdentities(ModCatalogSnapshot catalog, IResourceSource? installed, string? language, Dictionary<ResourceKey, EncodedResource> selected, List<ModDiagnostic> failures)
    {
        ModFile[] mappings = catalog.Files.Where(file => file.Format == ModFormat.Memoria && (file.CompatibilityContract == GuardianForceAbilityIdentityContract || file.CompatibilityContract is null && file.RelativePath.Equals(GuardianForceAbilityIdentitiesPath, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (mappings.Length == 0)
        {
            return;
        }
        ModFile mapping = mappings[0];
        const string diagnostic = "Memoria.InvalidGuardianForceAbilityIdentities";
        try
        {
            if (mappings.Length != 1)
            {
                throw new InvalidDataException("Exactly one explicit identity map may own the selected GF ability source resources.");
            }
            ResourceKey kernelKey = new("main/kernel.bin");
            ResourceKey initKey = new("main/init.out");
            if (!selected.TryGetValue(kernelKey, out EncodedResource? kernel) || !selected.TryGetValue(initKey, out EncodedResource? initial))
            {
                throw new InvalidDataException("A GF ability identity map requires selected kernel and New Game template replacements.");
            }
            NativeGuardianForceAbilityIdentityMap map = ReadGuardianForceAbilityIdentityMap(mapping);
            byte[] Read(ResourceContent resource)
            {
                using Stream source = resource.OpenRead();
                using MemoryStream bytes = new();
                source.CopyTo(bytes);
                return bytes.ToArray();
            }
            byte[] selectedKernel = Read(kernel.Content);
            byte[] selectedInitialization = Read(initial.Content);
            EncodedResource? itemTable = null;
            byte[]? normalizedItems = null;
            ResourceKey itemKey = new("menu/mitem.bin");
            if (map.SourceMitemSha256 is not null)
            {
                if (!selected.TryGetValue(itemKey, out itemTable))
                {
                    throw new InvalidDataException("The selected foreign teaching item table is missing.");
                }
                normalizedItems = map.NormalizeTeachingItems(Read(itemTable.Content));
            }
            if (installed is null)
            {
                // Package admission checks the selected source hashes before a game source is opened.
                map.ValidateSelectedResources(selectedKernel, selectedInitialization);
                return;
            }
            ResourceContent stockKernel = installed.Find(kernelKey) ?? throw new InvalidDataException("The installed game has no canonical kernel for this map.");
            ResourceContent stockInitialization = installed.Find(initKey) ?? throw new InvalidDataException("The installed game has no canonical New Game template for this map.");
            NormalizedGuardianForceAbilityResources normalized = map.Normalize(selectedKernel, selectedInitialization, Read(stockKernel), Read(stockInitialization), language ?? installed.Descriptor.Language);
            if (itemTable is not null && normalizedItems is not null)
            {
                selected[itemKey] = new(itemKey, itemTable.Content.Format, itemTable.Content.Revision, itemTable.Content.Provenance, normalizedItems);
            }
            selected[kernelKey] = new(kernelKey, kernel.Content.Format, kernel.Content.Revision, kernel.Content.Provenance, normalized.Kernel);
            selected[initKey] = new(initKey, initial.Content.Format, initial.Content.Revision, initial.Content.Provenance, normalized.Initialization);
            selected.Add(NativeGuardianForceAbilityResource.Key, new(NativeGuardianForceAbilityResource.Key, "canonical-gf-abilities-v1", mapping.Revision, $"{mapping.PackageId}:{mapping.RelativePath}", JsonSerializer.SerializeToUtf8Bytes(normalized.AbilityResource)));
        }
        catch (Exception exception) when (exception is JsonException or IOException or InvalidDataException or ArgumentException or NotSupportedException or OverflowException or UnauthorizedAccessException)
        {
            failures.Add(new(diagnostic, exception.Message, mapping.PackageId, mapping.RelativePath));
        }
    }
}
