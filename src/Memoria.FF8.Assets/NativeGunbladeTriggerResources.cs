using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeGunbladeTriggerResources
{
    public const string Contract = "native-gunblade-triggers-v1";
    public const string DocumentPath = "tables/gunblade-triggers.json";
    public static ResourceKey Key { get; } = new("tables/gunblade-triggers");

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] NativeGunbladeTriggerProfile Profile);

    public static ResourceKey Validate(byte[] bytes)
    {
        _ = ReadDocument(bytes);
        return Key;
    }

    public static ResourceKey ValidateSelected(byte[] bytes, ResourceService resources)
    {
        NativeGunbladeTriggerProfile profile = ReadDocument(bytes);
        if (!profile.Effects.IsEmpty)
        {
            var selected = NativeBattleRenzokukenResourceReader.Read(GameDataResources.ReadNativeMemory(resources));
            foreach (NativeGunbladeEffectWindows effect in profile.Effects)
            {
                if (selected.FirstOrDefault(candidate => candidate.MagicId == effect.MagicId) is not { } resource)
                {
                    throw new InvalidDataException($"Gunblade effect {effect.MagicId} has no selected trigger sequence.");
                }
                _ = profile.Bind(profile.ModelId, effect.MagicId, new(resource.ShowBar, resource.Segments, resource.Timeline));
                _ = profile.BindContactFrames(resource);
            }
        }
        return Key;
    }

    internal static NativeGunbladeTriggerProfile? Read(ResourceService resources)
    {
        return resources.ReadOptionalEncoded(Key) is { } bytes ? ReadDocument(bytes) : null;
    }

    private static NativeGunbladeTriggerProfile ReadDocument(byte[] bytes)
    {
        if (bytes.Length > 65536 || JsonSerializer.Deserialize<Document>(bytes, Json) is not { SchemaVersion: 1, Profile: { } profile })
        {
            throw new InvalidDataException("A gunblade trigger table requires schema version 1 and a profile.");
        }
        profile.Validate();
        return profile;
    }
}
