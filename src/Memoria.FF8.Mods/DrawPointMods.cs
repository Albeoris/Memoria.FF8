using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

/// <summary>Independently authored Draw point definitions, ordered by their owning packages.</summary>
public sealed class DrawPointMods
{
    internal const string Contract = "native-draw-point-definition-v1";
    internal const string DocumentContract = "native-draw-point-data-v1";
    private const uint FirstPointDefinition = 0x792328;
    private const uint FirstWorldSelector = 0x876770;
    private const string ClassicWorldSelectorSha256 = "b6be39cd5bf879bcf8beb8e61d4206c4e5748e381635bdd012d71e925236364d";
    private const string ClassicImageOriginDirectiveSha256 = "87b2d448560015815788e9bdc2442d54e8f55c8c66ba35dd4a5ef65364e3d3a0";
    internal const string Directory = "draw-points/";
    internal const string InvalidDocument = "Memoria.InvalidDrawPointDefinition";
    private const int MaximumDocumentSize = 128 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Rows([property: JsonRequired] int SchemaVersion, [property: JsonRequired] DrawPointRow[] Points);
    private sealed record DrawPointRow([property: JsonRequired] int Point, [property: JsonRequired] int MagicId, [property: JsonRequired] bool LargeStock, [property: JsonRequired] bool Regenerates)
    {
        [JsonIgnore]
        public byte Definition => checked((byte)(MagicId | (LargeStock ? 0x80 : 0) | (Regenerates ? 0x40 : 0)));
    }

    private readonly Dictionary<int, (DrawPointRow Row, ModFile Source)> rows;
    public IReadOnlyList<string> PackageIds { get; }

    private DrawPointMods(Dictionary<int, (DrawPointRow Row, ModFile Source)> rows, IEnumerable<string> packageIds)
    {
        this.rows = rows;
        PackageIds = Array.AsReadOnly(packageIds.ToArray());
    }

    internal static bool IsPath(string path)
    {
        return path.StartsWith(Directory, StringComparison.OrdinalIgnoreCase) && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsInput(ModFile file)
    {
        return file.Format == ModFormat.Memoria && (file.CompatibilityContract is Contract or DocumentContract || file.CompatibilityContract is null && IsPath(file.RelativePath));
    }

    public static bool TryPrepare(ModCatalogSnapshot catalog, out DrawPointMods result, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        Dictionary<int, (DrawPointRow Row, ModFile Source)> selected = [];
        HashSet<(string PackageId, int Point)> declared = [];
        HashSet<string> owners = new(StringComparer.OrdinalIgnoreCase);
        List<ModDiagnostic> errors = [];
        Dictionary<string, ModPackage> packages = catalog.Packages.Where(package => package.Status == ModEffectiveStatus.Active).ToDictionary(package => package.Id, StringComparer.OrdinalIgnoreCase);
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
                    throw new InvalidDataException("Draw point definitions require a native mod descriptor.");
                }
                if (file.AbsolutePath is { } expected && ModResourcePath.GetAbsolutePath(package.ResourceRoot, NativeModDescriptor.FileName, file.RelativePath) != expected)
                {
                    throw new InvalidDataException("Draw point definitions must be inside their mod directory.");
                }
                if (file.ContentStamp is { Length: > MaximumDocumentSize })
                {
                    throw new InvalidDataException("Draw point definitions exceed the document size limit.");
                }
                byte[] bytes = file.ReadBytes();
                if (bytes.Length > MaximumDocumentSize)
                {
                    throw new InvalidDataException("Draw point definitions exceed the document size limit.");
                }
                Rows? document = JsonSerializer.Deserialize<Rows>(bytes, Json);
                if (document is not { SchemaVersion: 1, Points.Length: > 0 and <= 256 })
                {
                    throw new InvalidDataException("Draw point definitions require schema version 1 and at least one row.");
                }
                foreach (DrawPointRow row in document.Points)
                {
                    int firstMagicId = file.CompatibilityContract == DocumentContract ? 0 : 1;
                    if (row is null || row.Point is < 0 or > 255 || row.MagicId < firstMagicId || row.MagicId > NativeMagicStock.MaximumSpellId)
                    {
                        throw new InvalidDataException($"Draw point indices must be between 0 and 255 and spell IDs between {firstMagicId} and 63.");
                    }
                    if (!declared.Add((package.Id, row.Point)))
                    {
                        throw new InvalidDataException($"Draw point {row.Point} is declared more than once in '{package.Name}'.");
                    }
                    selected.TryAdd(row.Point, (row, file));
                }
                owners.Add(package.Id);
            }
            catch (Exception exception) when (exception is JsonException or IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
            {
                errors.Add(new(InvalidDocument, exception.Message, file.PackageId, file.RelativePath));
            }
        }
        diagnostics = errors.AsReadOnly();
        result = errors.Count == 0 ? new(selected, owners) : new([], []);
        return errors.Count == 0;
    }

    public bool TryBuildResource(ResourceService selected, long revision, out EncodedResource? resource, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        resource = null;
        diagnostics = [];
        if (rows.Count == 0)
        {
            return true;
        }

        NativeDrawPointCatalog catalog;
        try
        {
            catalog = NativeDrawPointCatalogReader.Read(selected);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or ArgumentException or OverflowException)
        {
            diagnostics = rows.Values.Select(entry => entry.Source).Distinct().Select(source => new ModDiagnostic(InvalidDocument, $"Draw point kernel or table selection failed: {exception.Message}", source.PackageId, source.RelativePath)).ToArray();
            return false;
        }
        List<ModDiagnostic> invalid = [];
        ImmutableArray<byte>.Builder definitions = catalog.PointBytes.ToBuilder();
        foreach ((int point, var entry) in rows)
        {
            if (entry.Row.MagicId != 0 && (entry.Row.MagicId >= catalog.MagicNames.Length || string.IsNullOrEmpty(catalog.MagicNames[entry.Row.MagicId])))
            {
                invalid.Add(new(InvalidDocument, $"Draw point {point} cannot use spell {entry.Row.MagicId} in the selected kernel.", entry.Source.PackageId, entry.Source.RelativePath));
                continue;
            }
            definitions[point] = entry.Row.Definition;
        }
        if (invalid.Count > 0)
        {
            diagnostics = invalid.AsReadOnly();
            return false;
        }

        resource = new(NativeDrawPointCatalogReader.DefinitionsKey, "draw-point-definitions-v1", revision, "Native Draw point definitions", definitions.ToImmutable().AsSpan());
        return true;
    }

    internal static (string Path, byte[] Content) DecodeReviewed(JunctionHextSection source)
    {
        if (source.DirectiveFingerprint is not null || source.Writes.Count != 1 || source.Writes[0] is not { Length: 1, SingleByteValue: { } value } write
            || write.Rva < FirstPointDefinition || write.Rva >= FirstPointDefinition + 256)
        {
            throw new InvalidDataException("The reviewed input is not a single Draw point definition.");
        }
        int index = (int)(write.Rva - FirstPointDefinition);
        int magicId = value & 0x3f;
        if (magicId == 0)
        {
            throw new InvalidDataException("The reviewed Draw point references a spell outside the selected kernel's supported index.");
        }
        DrawPointRow row = DecodeDefinition(index, value);
        return (FormattableString.Invariant($"{Directory}{index:D3}.json"), JsonSerializer.SerializeToUtf8Bytes(new Rows(1, [row]), Json));
    }

    internal static (string Path, byte[] Content) DecodeReviewedDocument(JunctionHextDocument document)
    {
        if (!document.IsComplete || document.TargetProfile != JunctionHext.ClassicEnglishNv || document.Sections.Count is < 1 or > 277)
        {
            throw new InvalidDataException("Draw point data requires a complete HEXT document for the authenticated Classic English executable.");
        }

        byte?[] definitions = new byte?[256];
        byte?[] worldSelectors = new byte?[20];
        int previousEndLine = 0;
        foreach (JunctionHextSection section in document.Sections)
        {
            if (!section.IsValid || section.Source.Path != document.SourcePath || section.Source.StartLine <= previousEndLine ||
                section.Context.ImageBase != 0x400000 || section.Context.ProtectionRequests.Count != 0 || section.Context.AddressOrigin is not (0 or 0x400000))
            {
                throw new InvalidDataException("Draw point data must come from ordered, unprotected sections of a single reviewed source.");
            }
            if (section.Writes.Count == 0 ? previousEndLine != 0 || section.Context.AddressOrigin != 0 || section.DirectiveFingerprint != ClassicImageOriginDirectiveSha256
                : section.DirectiveFingerprint is not null)
            {
                throw new InvalidDataException("Draw point data has an unsupported HEXT directive.");
            }
            previousEndLine = section.Source.EndLine;

            foreach (JunctionHextWrite write in section.Writes)
            {
                if (write.Source.Path != document.SourcePath || write.Length < 1 || write.Payload.IsDefault || write.Payload.Length != write.Length)
                {
                    throw new InvalidDataException("Draw point data requires complete byte operands from its reviewed source.");
                }
                Span<byte?> destination = write.Rva >= FirstPointDefinition && write.EndRva <= FirstPointDefinition + (uint)definitions.Length
                    ? definitions.AsSpan((int)(write.Rva - FirstPointDefinition), write.Length)
                    : write.Rva >= FirstWorldSelector && write.EndRva <= FirstWorldSelector + (uint)worldSelectors.Length
                        ? worldSelectors.AsSpan((int)(write.Rva - FirstWorldSelector), write.Length)
                        : throw new InvalidDataException("Draw point data contains a write outside its reviewed native tables.");
                for (int index = 0; index < destination.Length; index++)
                {
                    if (destination[index].HasValue)
                    {
                        throw new InvalidDataException("Draw point data writes the same native entry more than once.");
                    }
                    destination[index] = write.Payload[index];
                }
            }
        }

        if (definitions.Any(value => !value.HasValue) || worldSelectors.Any(value => !value.HasValue))
        {
            throw new InvalidDataException("Draw point data must define all 256 entries and all 20 reviewed world selector bytes.");
        }
        if (!Convert.ToHexString(SHA256.HashData(worldSelectors.Select(value => value!.Value).ToArray())).Equals(ClassicWorldSelectorSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The selected world Draw point selectors differ from the supported native groups.");
        }

        DrawPointRow[] rows = definitions.Select((value, index) => DecodeDefinition(index, value!.Value)).ToArray();
        return ($"{Directory}catalog.json", JsonSerializer.SerializeToUtf8Bytes(new Rows(1, rows), Json));
    }

    private static DrawPointRow DecodeDefinition(int index, byte value) => new(index, value & 0x3F, (value & 0x80) != 0, (value & 0x40) != 0);
}
