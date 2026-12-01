using System.Collections.Frozen;
using System.Text.Json;

namespace Memoria.FF8.Mods;

public sealed record HardcoreModRequirement(string PackageId, string Name, string Reason, bool LockDefaults, string? DescriptionKey);

internal static class DifficultyModPolicy
{
    private static readonly FrozenDictionary<string, HardcoreModRequirement> HardcoreRequirements = ReadHardcoreRequirements();

    public static IReadOnlyCollection<HardcoreModRequirement> RequiredPackages => HardcoreRequirements.Values;

    public static string? LockReason(bool hardcore, string packageId)
    {
        return hardcore ? HardcoreRequirements.GetValueOrDefault(packageId)?.Reason : null;
    }

    public static bool LocksDefaults(bool hardcore, string packageId)
    {
        return hardcore && HardcoreRequirements.GetValueOrDefault(packageId)?.LockDefaults == true;
    }

    private static FrozenDictionary<string, HardcoreModRequirement> ReadHardcoreRequirements()
    {
        using Stream source = typeof(DifficultyModPolicy).Assembly.GetManifestResourceStream("Memoria.DifficultyMods") ?? throw new InvalidOperationException("The bundled difficulty policy is missing.");
        var policy = JsonSerializer.Deserialize<Dictionary<string, HardcoreModRequirement[]>>(source, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? throw new InvalidDataException("The bundled difficulty policy is invalid.");
        return policy["Hardcore"].ToFrozenDictionary(requirement => requirement.PackageId, StringComparer.OrdinalIgnoreCase);
    }
}
