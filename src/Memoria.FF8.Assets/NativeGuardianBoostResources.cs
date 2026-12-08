using System.Text.Json;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeGuardianBoostResources
{
    public const string Contract = "native-guardian-boost-v1";
    public static ResourceKey Key { get; } = new("gameplay/guardian-boost");

    public static NativeGuardianBoostProfile? Read(ResourceService resources)
    {
        if (resources.ReadOptionalEncoded(Key) is not { } bytes)
        {
            return null;
        }
        NativeGuardianBoostProfile profile = JsonSerializer.Deserialize<NativeGuardianBoostProfile>(bytes) ?? throw new InvalidDataException("The selected GF Boost profile is empty.");
        profile.Validate();
        return profile;
    }
}
