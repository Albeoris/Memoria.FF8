using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public static class DevourRuleMods
{
    internal const string Contract = "native-devour-rules-v1";
    private const string DocumentPath = "gameplay/devour.json";
    private const int MaximumTableBytes = 32_768;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] string SourcePath, [property: JsonRequired] string SourceSha256);

    public static bool TryPrepare(ModCatalogSnapshot catalog, out (EncodedResource Resource, string PackageId)? prepared, out ModDiagnostic? failure)
    {
        prepared = null;
        failure = null;
        ModFile? file = catalog.Files.FirstOrDefault(file => file.Format == ModFormat.Memoria && (file.CompatibilityContract == Contract || file.CompatibilityContract is null && file.RelativePath.Equals(DocumentPath, StringComparison.OrdinalIgnoreCase)));
        if (file is null)
        {
            return true;
        }
        try
        {
            Document? document = JsonSerializer.Deserialize<Document>(VerifiedModTable.ReadBounded(file, 4096), Json);
            if (document is not { SchemaVersion: 1 })
            {
                throw new InvalidDataException("Devour requires a versioned CSV reference with its SHA-256.");
            }
            byte[] data = VerifiedModTable.ReadCsv(catalog, file, document.SourcePath, document.SourceSha256, MaximumTableBytes);
            NativeDevourRules rules = ReadTable(data);
            prepared = (new EncodedResource(GameAssets.DevourRulesKey, Contract, catalog.Generation, $"{file.PackageId}:{file.RelativePath}", JsonSerializer.SerializeToUtf8Bytes(rules)), file.PackageId);
            return true;
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
        {
            failure = new("Memoria.InvalidDevourRule", exception.Message, file.PackageId, file.RelativePath);
            return false;
        }
    }

    internal static NativeDevourRules ReadTable(ReadOnlySpan<byte> data)
    {
        if (data.Length > MaximumTableBytes)
        {
            throw new InvalidDataException("The Devour table exceeds its size limit.");
        }
        using StringReader csv = new(new UTF8Encoding(false, true).GetString(data).TrimStart('\uFEFF'));
        var enemies = ImmutableSortedDictionary.CreateBuilder<int, NativeDevourEnemyRule>();
        var learning = ImmutableSortedDictionary.CreateBuilder<int, byte>();
        Dictionary<string, double> chance = new(StringComparer.Ordinal);
        string? text = null;
        int lineNumber = 0;
        while (csv.ReadLine() is { } line)
        {
            lineNumber++;
            string[] cells = line.Split('#', 2)[0].Split(';', StringSplitOptions.TrimEntries);
            if (cells is [""])
            {
                continue;
            }
            ushort factor = 100;
            if (cells[0] == "devour" && cells.Length is 4 or 5 && ReadByte(cells[1], out byte model) &&
                ReadByte(cells[2], out byte item) && ReadByte(cells[3], out byte count) &&
                (cells.Length == 4 || ushort.TryParse(cells[4], NumberStyles.None, CultureInfo.InvariantCulture, out factor)) &&
                enemies.TryAdd(model, new(item, count, factor)))
            {
                continue;
            }
            if (cells is ["learn", string learningItem, string quantity] && ReadByte(learningItem, out byte id) &&
                ReadByte(quantity, out byte required) && learning.TryAdd(id, required))
            {
                continue;
            }
            if (cells is ["chance", string parameter, string value] && parameter is "gate" or "base" or "hp" or "crisis" or "min" or "max" &&
                double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double percent) && chance.TryAdd(parameter, percent))
            {
                continue;
            }
            if (cells is ["text", string message] && text is null)
            {
                text = message;
                continue;
            }
            throw new InvalidDataException($"Devour CSV line {lineNumber} is malformed or repeats an earlier entry.");
        }
        NativeDevourChanceRule? probability = chance.Count == 0 ? null : new(
            chance.GetValueOrDefault("gate", 50), chance.GetValueOrDefault("base", 5), chance.GetValueOrDefault("hp", 35),
            chance.GetValueOrDefault("crisis", 5), chance.GetValueOrDefault("min", 2), chance.GetValueOrDefault("max", 60));
        NativeDevourRules rules = new(probability, enemies.ToImmutable(), learning.ToImmutable(),
            text is null ? null : new(ImmutableSortedDictionary<string, string>.Empty.Add("en", text)));
        rules.Validate();
        return rules;

        static bool ReadByte(string value, out byte result) => byte.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result);
    }
}
