using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

public static class NativeBattlePresentationRateResources
{
    public const string Contract = "native-battle-presentation-30hz-v1";
    public const string DocumentPath = "tables/battle-presentation-rate.json";
    public static ResourceKey Key { get; } = new("tables/battle-presentation-rate");

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] int HostRate);

    public static ResourceKey Validate(byte[] bytes)
    {
        _ = ReadDocument(bytes);
        return Key;
    }

    internal static int? Read(ResourceService resources)
    {
        byte[]? bytes = resources.ReadOptionalEncoded(Key);
        return bytes is null ? null : ReadDocument(bytes);
    }

    private static int ReadDocument(byte[] bytes)
    {
        Document? rule = bytes.Length <= 1024 ? JsonSerializer.Deserialize<Document>(bytes, Json) : null;
        if (rule is not { SchemaVersion: 1, HostRate: 30 })
        {
            throw new InvalidDataException("A battle presentation rate table requires schema version 1 and a 30 Hz host rate.");
        }
        return rule.HostRate;
    }
}
