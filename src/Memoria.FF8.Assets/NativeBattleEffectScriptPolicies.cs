using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleEffectScriptPolicies
{
    public const string Contract = "native-effect-particle-script-v1";
    public const string Directory = "tables/effect-scripts/";

    private static readonly IReadOnlySet<ushort> RegisteredEffects = new HashSet<ushort> { NativeBattleEffect301Profile.Effect };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] ushort Effect, [property: JsonRequired] bool RestartOnEntry);

    public static ResourceKey Validate(byte[] bytes) => Validate(bytes, RegisteredEffects);

    internal static ResourceKey Validate(byte[] bytes, IReadOnlySet<ushort> registeredEffects) => Key(Read(bytes, registeredEffects).Effect);

    internal static bool RestartsOnEntry(ResourceService resources, ushort effect)
    {
        if (resources.ReadOptionalEncoded(Key(effect)) is not { } bytes)
        {
            return false;
        }
        Document selected = Read(bytes, RegisteredEffects);
        if (selected.Effect != effect)
        {
            throw new InvalidDataException("The selected particle script policy does not match the requested effect.");
        }
        return selected.RestartOnEntry;
    }

    private static ResourceKey Key(ushort effect) => new($"tables/native-effect-script/{effect}");

    private static Document Read(byte[] bytes, IReadOnlySet<ushort> registeredEffects)
    {
        Document? document = JsonSerializer.Deserialize<Document>(bytes, Json);
        if (document is not { SchemaVersion: 1 } || !registeredEffects.Contains(document.Effect))
        {
            throw new InvalidDataException("The selected particle script override must name an effect with a registered entry cursor owner.");
        }
        return document;
    }
}
