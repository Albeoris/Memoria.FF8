using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>Selected native level overrides keyed by canonical enemy model ID.</summary>
public static class NativeEnemyFixedLevelResources
{
    public const string Contract = "native-enemy-fixed-level-v1";
    public const string Directory = "tables/enemy-levels/";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] int Model, [property: JsonRequired] int Level);

    private static ResourceKey Key(int model) => new(Directory + model.ToString("D3", CultureInfo.InvariantCulture));

    public static ResourceKey Validate(byte[] bytes) => Key(ReadDocument(bytes).Model);

    public static ImmutableSortedDictionary<int, int>? Read(ResourceService resources)
    {
        var overrides = ImmutableSortedDictionary.CreateBuilder<int, int>();
        for (int model = 0; model <= NativeBattleEnemyLevelRules.MaximumModelId; model++)
        {
            if (resources.ReadOptionalEncoded(Key(model)) is { } bytes)
            {
                Document document = ReadDocument(bytes);
                if (document.Model != model)
                {
                    throw new InvalidDataException("The selected enemy level document has a different model ID from its resource key.");
                }
                overrides.Add(model, document.Level);
            }
        }
        return overrides.Count > 0 ? overrides.ToImmutable() : null;
    }

    private static Document ReadDocument(byte[] bytes)
    {
        Document? rule = bytes.Length <= 4096 ? JsonSerializer.Deserialize<Document>(bytes, Json) : null;
        if (rule is not { SchemaVersion: 1 } || !NativeBattleEnemyLevelRules.IsValidModelLevel(rule.Model, rule.Level))
        {
            throw new InvalidDataException("Fixed enemy levels require schema version 1, an addressable enemy model and a positive level within the supported range.");
        }
        return rule;
    }
}
