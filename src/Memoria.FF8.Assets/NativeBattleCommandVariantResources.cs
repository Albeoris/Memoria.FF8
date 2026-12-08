using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleCommandVariantResources
{
    public const string Contract = "native-battle-command-variants-v1";
    public const string DocumentPath = "tables/battle-command-variants.json";
    public static ResourceKey Key { get; } = new("tables/battle-command-variants");

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        Converters = { new JsonStringEnumConverter<NativeBattleCommandVariantKind>(allowIntegerValues: false) }
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] Entry[] Variants);
    private sealed record Entry([property: JsonRequired] byte Command, [property: JsonRequired] ushort ActionId, [property: JsonRequired] NativeBattleCommandVariantKind Kind, byte? Sequence, int? DamagePercent, int? HitAdjustment, string? RequiredAbility);

    public static NativeBattleCommandVariant[] Read(byte[] bytes)
    {
        Document? document = bytes.Length <= 8192 ? JsonSerializer.Deserialize<Document>(bytes, Json) : null;
        if (document is not { SchemaVersion: 1, Variants: { Length: > 0 and <= 15 } variants } || variants.Any(row => row is null) || variants.Select(row => row.Command).Distinct().Count() != variants.Length)
        {
            throw new InvalidDataException("Native command variants require schema version 1 and distinct additional command slots.");
        }
        return variants.Select(row =>
        {
            NativeBattleCommandVariant rule = new(row.Command, row.ActionId, row.Kind) { Sequence = row.Sequence, DamagePercent = row.DamagePercent, HitAdjustment = row.HitAdjustment, RequiredAbility = row.RequiredAbility };
            rule.Validate();
            return rule;
        }).ToArray();
    }

    public static ResourceKey Validate(byte[] bytes)
    {
        _ = Read(bytes);
        return Key;
    }

    public static NativeBattleCommandVariant[]? Read(ResourceService resources)
    {
        return resources.ReadOptionalEncoded(Key) is { } bytes ? Read(bytes) : null;
    }
}
