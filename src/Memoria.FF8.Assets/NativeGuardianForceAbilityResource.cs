using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed record NativeGuardianForceInitialAbilityExtension(int GuardianForce, int Ability);

public sealed record NativeGuardianForceAbilityResource(string KernelSha256, string InitializationSha256, ImmutableArray<NativeGuardianForceAbilityExtension> Extensions, ImmutableArray<byte> Removed, ImmutableArray<NativeGuardianForceInitialAbilityExtension> InitialExtensions, ImmutableArray<byte> CanonicalInitializationGuardianForces, NativeGuardianForceAbilityIdentityMap SourceMap)
{
    public static ResourceKey Key { get; } = new("tables/canonical-gf-abilities");

    public static NativeGuardianForceAbilityResource? Read(ResourceService resources)
    {
        return resources.ReadOptionalEncoded(Key) is { } bytes ? JsonSerializer.Deserialize<NativeGuardianForceAbilityResource>(bytes) ?? throw new InvalidDataException("The canonical GF ability resource is empty.") : null;
    }

    public void Validate(byte[] kernel, byte[] initialization)
    {
        NativeGuardianForceAbilityExtension.Validate(Extensions);
        (SourceMap ?? throw new InvalidDataException("The canonical GF ability resource requires its explicit source identity map.")).Validate();
        if (!Convert.ToHexString(SHA256.HashData(kernel)).Equals(KernelSha256, StringComparison.OrdinalIgnoreCase) || !Convert.ToHexString(SHA256.HashData(initialization)).Equals(InitializationSha256, StringComparison.OrdinalIgnoreCase) || Extensions.IsDefault || Extensions.Any(entry => EngineGuardianAbilities.IsKnown(entry.Id)) || Removed.IsDefault || Removed.Any(ability => ability is 0 or >= 116) || Removed.Distinct().Count() != Removed.Length || InitialExtensions.IsDefault || InitialExtensions.Any(entry => entry is null || entry.GuardianForce is < 0 or >= 16 || Extensions.All(extension => extension.Ability != entry.Ability)) || InitialExtensions.Distinct().Count() != InitialExtensions.Length || CanonicalInitializationGuardianForces.IsDefault || CanonicalInitializationGuardianForces.Any(id => id >= 16) || CanonicalInitializationGuardianForces.Distinct().Count() != CanonicalInitializationGuardianForces.Length)
        {
            throw new InvalidDataException("The canonical GF ability resource disagrees with the selected kernel, initialization or extension registry.");
        }
    }
}
