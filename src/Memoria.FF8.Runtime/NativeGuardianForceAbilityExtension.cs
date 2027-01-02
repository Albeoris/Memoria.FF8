using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public enum NativeGuardianForceAbilityKind
{
    Junction,
    Command,
    Stat,
    Character,
    Party,
    Guardian,
    Menu
}

public sealed record NativeGuardianForceAbilityExtension(string Id, int Ability, NativeGuardianForceAbilityKind Kind, byte AbilityPoints, byte Parameter, byte Value, byte Data, string? Name, string? Description)
{
    public const int FirstAbility = 128;
    public const int EndAbility = byte.MaxValue;

    [JsonIgnore]
    public uint Flags => (uint)(Parameter | Value << 8 | Data << 16);

    public static bool IsStableIdentity(string? id)
    {
        return SavedStockIdentity.IsNamespaced(id);
    }

    public static void Validate(ImmutableArray<NativeGuardianForceAbilityExtension> extensions)
    {
        if (extensions.IsDefaultOrEmpty)
        {
            return;
        }
        foreach (NativeGuardianForceAbilityExtension extension in extensions)
        {
            if (extension is { Kind: NativeGuardianForceAbilityKind.Command } && EngineGuardianAbilities.FindStandaloneCommand(extension.Parameter) is { } command && extension.Id != command.Key)
            {
                throw new InvalidDataException($"Guardian ability '{extension.Id}' cannot occupy the command of '{command.Key}'.");
            }
        }
        if (extensions.Length > EndAbility - FirstAbility || extensions.Any(extension => extension is null || !IsStableIdentity(extension.Id) || extension.Ability is < FirstAbility or >= EndAbility || !Enum.IsDefined(extension.Kind) || string.IsNullOrWhiteSpace(extension.Name)) || extensions.Select(extension => extension.Id).Distinct(StringComparer.Ordinal).Count() != extensions.Length || extensions.Select(extension => extension.Ability).Distinct().Count() != extensions.Length)
        {
            throw new InvalidDataException("GF ability extensions need a unique stable identity, reserved storage slot, typed behavior and native display label.");
        }
    }
}
