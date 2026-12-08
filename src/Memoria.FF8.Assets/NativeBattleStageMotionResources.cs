using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleStageMotionResources
{
    public const string Contract = "native-battle-stage-motion-v1";
    public const string DocumentPath = "tables/battle-stage-motion.json";
    public static ResourceKey Key { get; } = new("tables/battle-stage-motion");

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] NativeBattleStageMotion Motion);

    public static ResourceKey Validate(byte[] bytes)
    {
        _ = ReadDocument(bytes);
        return Key;
    }

    internal static NativeBattleStageMotion? Read(ResourceService resources)
    {
        byte[]? bytes = resources.ReadOptionalEncoded(Key);
        return bytes is null ? null : ReadDocument(bytes);
    }

    private static NativeBattleStageMotion ReadDocument(byte[] bytes)
    {
        Document? rule = bytes.Length <= 4096 ? JsonSerializer.Deserialize<Document>(bytes, Json) : null;
        if (rule is not { SchemaVersion: 1, Motion: not null })
        {
            throw new InvalidDataException("A battle stage motion table requires schema version 1 and explicit callback operands.");
        }
        rule.Motion.Validate();
        return rule.Motion;
    }
}
