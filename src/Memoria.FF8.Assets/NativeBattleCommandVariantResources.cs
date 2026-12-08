using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleCommandVariantResources
{
    public const string Contract = "native-battle-command-variants-v1";
    public const string RearFacingCapability = "native-rear-facing-commands-v1";
    public const string Directory = "tables/battle-command-variants/";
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
    private sealed record Entry([property: JsonRequired] byte Command, [property: JsonRequired] ushort ActionId, [property: JsonRequired] NativeBattleCommandVariantKind Kind, byte? Sequence, int? DamagePercent, int? HitAdjustment, string? RequiredAbility, NativeRearFacingRule? RearFacing);

    public static NativeBattleCommandVariant[] Read(byte[] bytes)
    {
        Document? document = bytes.Length <= 8192 ? JsonSerializer.Deserialize<Document>(bytes, Json) : null;
        if (document is not { SchemaVersion: 1, Variants: { Length: > 0 and <= 15 } variants } || variants.Any(row => row is null) || variants.Select(row => row.Command).Distinct().Count() != variants.Length)
        {
            throw new InvalidDataException("Native command variants require schema version 1 and distinct additional command slots.");
        }
        return variants.Select(row =>
        {
            NativeBattleCommandVariant rule = new(row.Command, row.ActionId, row.Kind) { Sequence = row.Sequence, DamagePercent = row.DamagePercent, HitAdjustment = row.HitAdjustment, RequiredAbility = row.RequiredAbility, RearFacing = row.RearFacing };
            rule.Validate();
            return rule;
        }).ToArray();
    }

    public static ResourceKey Validate(byte[] bytes) => Validate(DocumentPath, bytes);

    public static ResourceKey Validate(string path, byte[] bytes)
    {
        NativeBattleCommandVariant[] variants = Read(bytes);
        if (!path.StartsWith(Directory, StringComparison.OrdinalIgnoreCase) && !path.Contains($"/{Directory}", StringComparison.OrdinalIgnoreCase))
        {
            return Key;
        }
        if (variants is [NativeBattleCommandVariant variant] && HasDocumentPath(path, $"{Directory}{variant.Command}.json"))
        {
            return CommandKey(variant.Command);
        }
        throw new InvalidDataException("A command-specific variant file must contain one rule for its named command slot.");
    }

    public static NativeBattleCommandVariant[]? Read(ResourceService resources)
    {
        Dictionary<byte, NativeBattleCommandVariant> selected = resources.ReadOptionalEncoded(Key) is { } bytes ? Read(bytes).ToDictionary(row => row.Command) : [];
        for (byte command = 1; command <= 38; command++)
        {
            if (command != 1 && (command is < 23 or 28))
            {
                continue;
            }
            if (resources.ReadOptionalEncoded(CommandKey(command)) is { } separate)
            {
                NativeBattleCommandVariant[] rules = Read(separate);
                if (rules is not [NativeBattleCommandVariant rule] || rule.Command != command)
                {
                    throw new InvalidDataException("The selected command-specific variant does not match its slot.");
                }
                selected[command] = rule;
            }
        }
        return selected.Count == 0 ? null : selected.Values.ToArray();
    }

    private static bool HasDocumentPath(string path, string document) => path.Equals(document, StringComparison.OrdinalIgnoreCase) || path.EndsWith($"/{document}", StringComparison.OrdinalIgnoreCase);

    private static ResourceKey CommandKey(byte command) => new($"{Directory}{command}");
}
