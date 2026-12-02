using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public sealed record AngelWingMods(AngelWingPolicy? Policy, string? PackageId)
{
    public AngelWingWeaponPolicy? WeaponPolicy { get; init; }
    public const string PayloadPath = "gameplay/angel-wing.json";
    private const int MaximumDocumentBytes = 128 * 1024;
    private const string DecodedTableDirectory = "gameplay/decoded-angel-wing/";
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

        Dictionary<string, ModPackage> packages = catalog.Packages.Where(package => package.Status == ModEffectiveStatus.Active).ToDictionary(package => package.Id, StringComparer.OrdinalIgnoreCase);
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
        ModFile? first = null;
        foreach (ModFile file in catalog.Files.Where(file => file.Format == ModFormat.Memoria && (file.CompatibilityContract == CompatibilityPackages.AngelWingContract || file.CompatibilityContract is null && file.RelativePath.Equals(PayloadPath, StringComparison.OrdinalIgnoreCase))))
        {
            if (!packages.TryGetValue(file.PackageId, out ModPackage? package))
            {
                continue;
            }
            try
            {
                if (package.Descriptor is null && file.CompatibilityDescriptor is null)
                {
                    throw new InvalidDataException("Angel Wing rules require a native mod descriptor.");
                }
                if (file.AbsolutePath is { } expected && ModResourcePath.GetAbsolutePath(package.ResourceRoot, NativeModDescriptor.FileName, file.RelativePath) != expected)
                {
                    throw new InvalidDataException("The Angel Wing rules document must be inside its mod directory.");
                }
                AngelWingDocument document = Read(file);
                if (result.WeaponPolicy is { } existing && document.WeaponPolicy is { } supplied && first is not null &&
                    IsDecodedTable(first) && IsDecodedTable(file) && first.PackageId == file.PackageId && first.CompatibilityDescriptor == file.CompatibilityDescriptor)
                {
                    AngelWingWeaponPolicy combined = new(existing.Tables.AddRange(supplied.Tables));
                    combined.Validate();
                    result = result with { WeaponPolicy = combined };
                }
                else if (result.PackageId is { } owner)
                {
                    errors.Add(new("Memoria.ConflictingAngelWingRules", $"Angel Wing rules in '{owner}' and '{file.PackageId}' both own '{PayloadPath}'. Enable one package that supplies Angel Wing rules.", file.PackageId, file.RelativePath));
                }
                else
                {
                    first = file;
                    result = new(document.Policy, file.PackageId) { WeaponPolicy = document.WeaponPolicy };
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

    private static bool IsDecodedTable(ModFile file)
    {
        return file.CompatibilityDescriptor is not null && file.RelativePath.Contains("/" + DecodedTableDirectory, StringComparison.Ordinal);
    }

    internal static (string Path, byte[] Content) DecodeReviewed(JunctionHextSection source)
    {
        const uint firstTable = 0x776F8F;
        const int rowSize = 56;
        const int tableCount = 5;
        const int firstWeaponId = 19;
        if (!source.IsValid || source.DirectiveFingerprint is not null || source.Writes.Count != 1)
        {
            throw new InvalidDataException("An Angel Wing source table requires one reviewed weight row.");
        }
        JunctionHextWrite row = source.Writes[0];
        if (row.Rva < firstTable || row.Rva >= firstTable + tableCount * rowSize || (row.Rva - firstTable) % rowSize != 0 ||
            row.Length != rowSize || row.Payload.IsDefault || row.Payload.Length != rowSize)
        {
            throw new InvalidDataException("The selected Angel Wing weights do not belong to a complete reviewed weapon row.");
        }
        int weaponId = firstWeaponId + checked((int)(row.Rva - firstTable)) / rowSize;
        ImmutableArray<AngelWingSpellWeight>.Builder spells = ImmutableArray.CreateBuilder<AngelWingSpellWeight>();
        for (int index = 0; index < row.Payload.Length; index++)
        {
            if (row.Payload[index] != 0)
            {
                spells.Add(new(checked((byte)(index + 1)), row.Payload[index]));
            }
        }
        AngelWingWeaponPolicy policy = new([new(weaponId, spells.ToImmutable())]);
        policy.Validate();
        return (DecodedTableDirectory + weaponId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".json", JsonSerializer.SerializeToUtf8Bytes(new AngelWingDocument(1, null, policy), DocumentOptions));
    }

    internal static AngelWingDocument Read(ModFile file)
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
        if (document?.SchemaVersion != 1 || (document.Policy is null) == (document.WeaponPolicy is null))
        {
            throw new InvalidDataException("Angel Wing rules require schemaVersion 1 and exactly one policy or weaponPolicy object.");
        }
        document.Policy?.Validate();
        document.WeaponPolicy?.Validate();
        return document;
    }

    internal sealed record AngelWingDocument([property: JsonRequired] int SchemaVersion, AngelWingPolicy? Policy, AngelWingWeaponPolicy? WeaponPolicy);
}
