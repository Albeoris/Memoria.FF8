using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class CombatFormulaResources
{
    public const string Contract = "native-combat-formulas-v1";
    public const string Directory = "tables/combat-formulas/";
    public static ResourceKey Key { get; } = new("tables/combat-formulas");

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<BattleExtensionKind>(allowIntegerValues: false) }
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, BattleFormulaRules? Rules, BattleDamageExtension[]? Extensions, Binding[]? Bindings);
    private sealed record Binding([property: JsonRequired] string Family, [property: JsonRequired] int Id, [property: JsonRequired] string RecordSha256, [property: JsonRequired] string Extension)
    {
        internal (int Section, int Index, int Size) Resolve()
        {
            if (Id is < 0 or > ushort.MaxValue || RecordSha256 is not { Length: 64 } || !RecordSha256.All(char.IsAsciiHexDigit))
            {
                throw new InvalidDataException("A damage binding requires an action ID and the selected record's SHA-256.");
            }
            return Family switch
            {
                "magic" => (1, Id, 60),
                "guardian" => (2, Id, 132),
                "enemy" => (3, Id, 20),
                "item" when Id is > 0 and < 33 => (7, Id, 24),
                "item" when Id is >= 199 and <= 254 => (7, Id - 199 + 33, 24),
                "blueMagic" => (19, Id, 16),
                _ => throw new InvalidDataException($"Unsupported combat formula target {Family}/{Id}.")
            };
        }
    }

    private static Document Parse(byte[] bytes)
    {
        Document? data = JsonSerializer.Deserialize<Document>(bytes, Json);
        if (data is not { SchemaVersion: 1 } || data.Extensions is { Length: > 128 } || data.Bindings is { Length: > 1024 }
            || data.Rules is null && data.Extensions is not { Length: > 0 } && data.Bindings is not { Length: > 0 })
        {
            throw new InvalidDataException("A combat formula document needs schema version 1 and bounded contributions.");
        }
        data.Rules?.Validate();
        return data;
    }

    public static void Validate(byte[] bytes)
    {
        Document document = Parse(bytes);
        foreach (BattleDamageExtension extension in document.Extensions ?? [])
        {
            if (extension is null)
            {
                throw new InvalidDataException("A damage extension cannot be null.");
            }
            extension.Validate();
        }
        foreach (Binding binding in document.Bindings ?? [])
        {
            if (binding is null || string.IsNullOrWhiteSpace(binding.Extension))
            {
                throw new InvalidDataException("A damage binding must reference a named extension.");
            }
            _ = binding.Resolve();
        }
    }

    public static byte[] Compose(IReadOnlyList<byte[]> contributions, byte[] kernel)
    {
        Dictionary<string, BattleDamageExtension> extensions = new(StringComparer.Ordinal);
        Dictionary<(int Section, int Index), Binding> bindings = [];
        BattleFormulaRules rules = new();
        int[] sections = NativeKernelDirectory.Read(kernel);
        foreach (byte[] bytes in contributions)
        {
            Document document = Parse(bytes);
            if (document.Rules is { } next)
            {
                rules = new()
                {
                    Cover = Single(rules.Cover, next.Cover, nameof(next.Cover)),
                    Evasion = Single(rules.Evasion, next.Evasion, nameof(next.Evasion)),
                    EnemyPoison = Single(rules.EnemyPoison, next.EnemyPoison, nameof(next.EnemyPoison)),
                    PartyPoison = Single(rules.PartyPoison, next.PartyPoison, nameof(next.PartyPoison)),
                    MissingHpHealing = Single(rules.MissingHpHealing, next.MissingHpHealing, nameof(next.MissingHpHealing)),
                    Revival = Single(rules.Revival, next.Revival, nameof(next.Revival))
                };
            }
            foreach (BattleDamageExtension extension in document.Extensions ?? [])
            {
                if (extension is null)
                {
                    throw new InvalidDataException("Missing damage extension.");
                }
                extension.Validate();
                if (!extensions.TryAdd(extension.Id, extension))
                {
                    throw new InvalidDataException($"Several contributions define damage extension '{extension.Id}'.");
                }
            }
            foreach (Binding binding in document.Bindings ?? [])
            {
                if (binding is null || string.IsNullOrWhiteSpace(binding.Extension))
                {
                    throw new InvalidDataException("Missing damage extension binding.");
                }
                (int section, int index, int size) = binding.Resolve();
                int start = sections[section] + size * index;
                if (start + size > sections[section + 1] || !Convert.ToHexString(SHA256.HashData(kernel.AsSpan(start, size))).Equals(binding.RecordSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"The selected {binding.Family}/{binding.Id} record does not match the damage binding.");
                }
                if (kernel[start + (section is 1 or 19 ? 7 : 6)] <= 36)
                {
                    throw new InvalidDataException($"The selected {binding.Family}/{binding.Id} record is not an extension.");
                }
                if (!bindings.TryAdd((section, index), binding))
                {
                    throw new InvalidDataException($"Ambiguous formula for {binding.Family}/{binding.Id}.");
                }
            }
        }
        foreach (Binding binding in bindings.Values)
        {
            if (!extensions.ContainsKey(binding.Extension))
            {
                throw new InvalidDataException($"Unknown damage extension '{binding.Extension}' for {binding.Family}/{binding.Id}.");
            }
        }
        if (extensions.Count > 128 || bindings.Count > 1024)
        {
            throw new InvalidDataException("Too many active damage extensions or bindings.");
        }
        return JsonSerializer.SerializeToUtf8Bytes(new Document(1, rules, extensions.Values.ToArray(), bindings.Values.ToArray()), Json);
    }

    private static T? Single<T>(T? first, T? second, string name) where T : class
    {
        if (first is not null && second is not null)
        {
            throw new InvalidDataException($"Multiple combat rule contributions for '{name}'.");
        }
        return first ?? second;
    }

    public static BattleFormulaRules? ReadRules(ResourceService resources)
    {
        return resources.ReadOptionalEncoded(Key) is { } data ? Parse(data).Rules : null;
    }

    internal static IReadOnlyDictionary<(int Section, int Index), BattleDamageExtension>? ReadExtensions(ResourceService resources)
    {
        if (resources.ReadOptionalEncoded(Key) is not { } bytes)
        {
            return null;
        }
        Document document = Parse(bytes);
        Dictionary<string, BattleDamageExtension> extensions = (document.Extensions ?? []).ToDictionary(item => item.Id, StringComparer.Ordinal);
        Dictionary<(int, int), BattleDamageExtension> result = [];
        foreach (Binding binding in document.Bindings ?? [])
        {
            (int section, int index, _) = binding.Resolve();
            result.Add((section, index), extensions[binding.Extension]);
        }
        return result;
    }
}
