using System.Collections.Immutable;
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
        return file.Format == ModFormat.Memoria && (file.CompatibilityContract == Contract || file.CompatibilityContract is null && IsPath(file.RelativePath));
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
                    if (row is null || row.Point is < 0 or > 255 || row.MagicId is < 1 or > 56)
                    {
                        throw new InvalidDataException("Draw point indices must be between 0 and 255 and spell IDs between 1 and 56.");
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
            if (string.IsNullOrEmpty(catalog.MagicNames[entry.Row.MagicId]))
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
        const uint firstDefinition = 0x792328;
        if (source.DirectiveFingerprint is not null || source.Writes.Count != 1 || source.Writes[0] is not { Length: 1, SingleByteValue: { } value } write
            || write.Rva < firstDefinition || write.Rva >= firstDefinition + 256)
        {
            throw new InvalidDataException("The reviewed input is not a single Draw point definition.");
        }
        int index = (int)(write.Rva - firstDefinition);
        int magicId = value & 0x3f;
        if (magicId is < 1 or > 56)
        {
            throw new InvalidDataException("The reviewed Draw point references a spell outside the selected kernel's supported index.");
        }
        DrawPointRow row = new(index, magicId, (value & 0x80) != 0, (value & 0x40) != 0);
        return (FormattableString.Invariant($"{Directory}{index:D3}.json"), JsonSerializer.SerializeToUtf8Bytes(new Rows(1, [row]), Json));
    }
}
