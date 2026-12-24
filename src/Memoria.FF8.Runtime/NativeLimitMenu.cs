using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeLimitBranch([property: JsonRequired] byte Command, string Condition = "always")
{
    internal bool IsAvailable(ushort spells)
    {
        return Condition switch
        {
            "always" => true,
            "learned" => spells != 0,
            "unlearned" => spells == 0,
            _ => throw new InvalidDataException($"Unsupported Limit menu condition '{Condition}'.")
        };
    }
}

public sealed record NativeLimitMenu([property: JsonRequired] byte ActorModel, [property: JsonRequired] ImmutableArray<NativeLimitBranch> Branches)
{
    internal void Validate()
    {
        if (ActorModel > 10 || Branches.IsDefaultOrEmpty || Branches.Length > 4 || Branches.Any(branch => branch is null || branch.Command is not (7 or 15 or >= 23 and <= 27 or >= 29 and <= 34) || branch.Condition is not ("always" or "learned" or "unlearned")) ||
            Branches.Select(branch => branch.Command).Distinct().Count() != Branches.Length)
        {
            throw new InvalidDataException("A Blue Magic menu requires an actor and up to four distinct installed command branches with valid learning conditions.");
        }
    }
}

public sealed record NativeLimitLevelColor([property: JsonRequired] int Start, int? End);

public sealed record NativeLimitLevels([property: JsonRequired] byte ActorModel, [property: JsonRequired] byte Maximum, [property: JsonRequired] ImmutableSortedDictionary<int, byte> Items, [property: JsonRequired] ImmutableSortedDictionary<int, NativeLimitLevelColor> Colors, string? Label)
{
    internal void Validate()
    {
        if (ActorModel > 10 || Maximum is < 1 or > 3 || Items is null || Items.Count == 0 || Items.Any(row => row.Key is < 0 or >= 16 || row.Value is 0 or byte.MaxValue) ||
            Colors is null || Colors.Any(row => row.Key is < 0 or > 3 || row.Value is null || row.Value.Start is < 0 or > 0xFFFFFF || row.Value.End is < 0 or > 0xFFFFFF) || Label is { Length: > 512 })
        {
            throw new InvalidDataException("A selectable Blue Magic level requires an actor, levels 1–3, spell-to-item bindings and RGB colors.");
        }
    }
}

public sealed record BattleLimitLevelChoice(byte Level, byte Maximum, byte Item, string ItemName, int Owned, string? Label, NativeLimitLevelColor? Color);
