using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public static class ElementalDefenseMods
{
    internal const string Contract = "native-elemental-defense-v1";
    internal const string ManifestPath = "gameplay/elemental-defense.json";
    private const int MaximumTableBytes = 32_768;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] string SourcePath, [property: JsonRequired] string SourceSha256);

    public static bool TryPrepare(ModCatalogSnapshot catalog, out (EncodedResource Resource, string PackageId)? prepared, out ModDiagnostic? failure)
    {
        prepared = null;
        failure = null;
        ModFile? file = catalog.Files.FirstOrDefault(file => file.Format == ModFormat.Memoria && (file.CompatibilityContract == Contract || file.CompatibilityContract is null && file.RelativePath.Equals(ManifestPath, StringComparison.OrdinalIgnoreCase)));
        if (file is null)
        {
            return true;
        }
        try
        {
            Document? document = JsonSerializer.Deserialize<Document>(ReadBounded(file, 4096), Json);
            if (document is not { SchemaVersion: 1 } || !CompatibilityPackages.IsLogicalPath(document.SourcePath) || !document.SourcePath.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || !OfficialModCatalog.IsDigest(document.SourceSha256))
            {
                throw new InvalidDataException("Elemental defense requires a versioned CSV reference with its SHA-256.");
            }
            ModFormat format = file.CompatibilityDescriptor is null ? ModFormat.Memoria : ModFormat.Junction;
            ModFile? source = catalog.FindAll(format, document.SourcePath).FirstOrDefault(candidate => candidate.PackageId.Equals(file.PackageId, StringComparison.OrdinalIgnoreCase));
            if (source is null || source.ContentStamp is { Length: > MaximumTableBytes })
            {
                throw new InvalidDataException("The selected elemental defense CSV is missing or exceeds its size limit.");
            }
            byte[] data = ReadBounded(source, MaximumTableBytes);
            if (!Convert.ToHexString(SHA256.HashData(data)).Equals(document.SourceSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The selected elemental defense CSV differs from its declared input.");
            }
            NativeElementalDefenseTable table = ReadTable(data);
            prepared = (new EncodedResource(GameAssets.ElementalDefenseKey, Contract, catalog.Generation, $"{file.PackageId}:{file.RelativePath}", JsonSerializer.SerializeToUtf8Bytes(table)), file.PackageId);
            return true;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or ArgumentException or JsonException or NotSupportedException or UnauthorizedAccessException)
        {
            failure = new("Memoria.InvalidElementalDefense", exception.Message, file.PackageId, file.RelativePath);
            return false;
        }
    }

    private static byte[] ReadBounded(ModFile file, int maximumBytes)
    {
        using MemoryStream data = new(new byte[maximumBytes]);
        data.SetLength(0);
        file.CopyTo(data);
        return data.ToArray();
    }

    internal static NativeElementalDefenseTable ReadTable(ReadOnlySpan<byte> data)
    {
        if (data.Length > MaximumTableBytes)
        {
            throw new InvalidDataException("The elemental defense table exceeds its size limit.");
        }
        string csv = new UTF8Encoding(false, true).GetString(data);
        List<NativeElementalDefenseRow> spells = [];
        List<NativeElementalDefenseRow> characters = [];
        List<NativeElementalDefenseTier> guardianForces = [];
        using StringReader reader = new(csv.TrimStart('\uFEFF'));
        int lineNumber = 0;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            string[] cells = line.Split('#', 2)[0].Split(';', StringSplitOptions.TrimEntries);
            if (cells is [""])
            {
                continue;
            }
            if (cells.Length != NativeElementalDefenseTable.ElementCount + 1)
            {
                throw new InvalidDataException($"Elemental defense CSV line {lineNumber} must have an ID and eight percentages.");
            }
            ImmutableArray<short>.Builder percentages = ImmutableArray.CreateBuilder<short>(NativeElementalDefenseTable.ElementCount);
            for (int index = 1; index < cells.Length; index++)
            {
                if (!short.TryParse(cells[index], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out short value))
                {
                    throw new InvalidDataException($"Elemental defense CSV line {lineNumber} has an invalid signed percentage.");
                }
                percentages.Add(value);
            }
            ImmutableArray<short> row = percentages.MoveToImmutable();
            if (cells[0].StartsWith("GF", StringComparison.Ordinal) && cells[0][2..].Split('@') is [string guardian, string level])
            {
                guardianForces.Add(new(ReadId(guardian), ReadId(level), row));
            }
            else if (cells[0].StartsWith("CH", StringComparison.Ordinal))
            {
                characters.Add(new(ReadId(cells[0][2..]), row));
            }
            else
            {
                spells.Add(new(ReadId(cells[0]), row));
            }
        }
        NativeElementalDefenseTable table = new([.. spells], [.. guardianForces], [.. characters]);
        table.Validate();
        return table;
    }

    private static byte ReadId(string value)
    {
        if (!byte.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out byte id))
        {
            throw new InvalidDataException("Elemental defense has an invalid spell, character or Guardian Force identifier.");
        }
        return id;
    }
}
