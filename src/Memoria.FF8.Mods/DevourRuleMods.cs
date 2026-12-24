using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Albeoris.Games.FF8.TextEncoding;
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

    private sealed record Document([property: JsonRequired] int SchemaVersion, string? SourcePath, string? SourceSha256)
    {
        public NativeLimitMenu? LimitMenu { get; init; }
        public byte? TeachingActorModel { get; init; }
        public LevelSelection? Levels { get; init; }
    }

    private sealed record LevelSelection([property: JsonRequired] byte ActorModel, [property: JsonRequired] byte Maximum);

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
            if (document is not { SchemaVersion: 1 or 2 } || document is { SchemaVersion: 1 } && (document.LimitMenu is not null || document.TeachingActorModel.HasValue || document.Levels is not null))
            {
                throw new InvalidDataException("Devour requires a versioned CSV reference with its SHA-256.");
            }
            byte[] data;
            if (document.SourcePath is not null && document.SourceSha256 is not null)
            {
                data = VerifiedModTable.ReadCsv(catalog, file, document.SourcePath, document.SourceSha256, MaximumTableBytes);
            }
            else if (document is { SchemaVersion: 2, SourcePath: null, SourceSha256: null, LimitMenu: not null, TeachingActorModel: null, Levels: null })
            {
                data = [];
            }
            else
            {
                throw new InvalidDataException("A table requires both sourcePath and sourceSha256. A standalone Limit menu may omit both.");
            }
            NativeDevourRules rules = ReadTable(data, document);
            prepared = (new EncodedResource(GameAssets.DevourRulesKey, Contract, catalog.Generation, $"{file.PackageId}:{file.RelativePath}", JsonSerializer.SerializeToUtf8Bytes(rules)), file.PackageId);
            return true;
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
        {
            failure = new("Memoria.InvalidDevourRule", exception.Message, file.PackageId, file.RelativePath);
            return false;
        }
    }

    internal static NativeDevourRules ReadTable(ReadOnlySpan<byte> data) => ReadTable(data, new(1, "", ""));

    private static NativeDevourRules ReadTable(ReadOnlySpan<byte> data, Document document)
    {
        if (data.Length > MaximumTableBytes)
        {
            throw new InvalidDataException("The Devour table exceeds its size limit.");
        }
        using StringReader csv = new(new UTF8Encoding(false, true).GetString(data).TrimStart('\uFEFF'));
        var enemies = ImmutableSortedDictionary.CreateBuilder<int, NativeDevourEnemyRule>();
        var learning = ImmutableSortedDictionary.CreateBuilder<int, byte>();
        Dictionary<string, double> chance = new(StringComparer.Ordinal);
        var teaching = ImmutableSortedDictionary.CreateBuilder<int, byte>();
        var items = ImmutableSortedDictionary.CreateBuilder<int, byte>();
        var colors = ImmutableSortedDictionary.CreateBuilder<int, NativeLimitLevelColor>();
        Dictionary<string, string> messages = new(StringComparer.Ordinal);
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
            if (document.SchemaVersion == 2 && cells is ["teach", string monster, string spell] && ReadByte(monster, out byte teacher) && ReadByte(spell, out byte learned) && teaching.TryAdd(teacher, learned))
            {
                continue;
            }
            if (document.SchemaVersion == 2 && cells is ["ammo", string action, string consumable] && ReadByte(action, out byte spellId) && ReadByte(consumable, out byte itemId) && items.TryAdd(spellId, itemId))
            {
                continue;
            }
            int end = 0;
            if (document.SchemaVersion == 2 && cells[0] == "overloadcolor" && cells.Length is 3 or 4 && ReadByte(cells[1], out byte level) && ReadColor(cells[2], out int start) &&
                (cells.Length == 3 || ReadColor(cells[3], out end)) && colors.TryAdd(level, new(start, cells.Length == 4 ? end : null)))
            {
                continue;
            }
            if (cells is [string key, string message] && (key == "text" || document.SchemaVersion == 2 && key is "learned" or "scan" or "overload" or "ammotext") &&
                message.Length <= 512 && messages.TryAdd(key, message))
            {
                continue;
            }
            throw new InvalidDataException($"Devour CSV line {lineNumber} is malformed or repeats an earlier entry.");
        }
        NativeDevourChanceRule? probability = chance.Count == 0 ? null : new(
            chance.GetValueOrDefault("gate", 50), chance.GetValueOrDefault("base", 5), chance.GetValueOrDefault("hp", 35),
            chance.GetValueOrDefault("crisis", 5), chance.GetValueOrDefault("min", 2), chance.GetValueOrDefault("max", 60));
        NativeDevourRules rules = new(probability, enemies.ToImmutable(), learning.ToImmutable(),
            messages.TryGetValue("text", out string? text) ? new(ImmutableSortedDictionary<string, string>.Empty.Add("en", text)) : null);
        if (document.SchemaVersion == 2)
        {
            if (document.TeachingActorModel is null && teaching.Count != 0 || document.Levels is null && (items.Count != 0 || colors.Count != 0))
            {
                throw new InvalidDataException("Teaching and selectable levels must declare the actor that owns each binding.");
            }
            string? scan = messages.GetValueOrDefault("scan");
            ImmutableArray<byte> scanLabel = [];
            if (!string.IsNullOrEmpty(scan))
            {
                FF8Encoding encoding = FF8Encoding.CreateEuropean(FF8TextLanguage.EN);
                byte[] encoded = encoding.GetBytes(scan);
                scanLabel = encoded.Length != 0 && encoded[^1] == 0 ? [.. encoded] : [.. encoded, 0];
            }
            rules = rules with
            {
                LimitMenu = document.LimitMenu,
                Teaching = document.TeachingActorModel is byte owner ? new(owner, teaching.ToImmutable(), messages.GetValueOrDefault("learned"), scanLabel) : null,
                Levels = document.Levels is { } levels ? new(levels.ActorModel, levels.Maximum, items.ToImmutable(), colors.ToImmutable(), messages.GetValueOrDefault("overload")) : null,
                DisabledLearningText = messages.GetValueOrDefault("ammotext")
            };
        }
        rules.Validate();
        return rules;

        static bool ReadColor(string value, out int result)
        {
            result = 0;
            return value.Length == 6 && int.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out result);
        }

        static bool ReadByte(string value, out byte result) => byte.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result);
    }
}
