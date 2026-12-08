using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeElementalDefenseRow([property: JsonRequired] byte Id, [property: JsonRequired] ImmutableArray<short> Percentages);
public sealed record NativeElementalDefenseTier([property: JsonRequired] byte Id, [property: JsonRequired] byte MinimumLevel, [property: JsonRequired] ImmutableArray<short> Percentages);

public sealed record NativeElementalDefenseTable([property: JsonRequired] ImmutableArray<NativeElementalDefenseRow> Spells, [property: JsonRequired] ImmutableArray<NativeElementalDefenseTier> GuardianForces, [property: JsonRequired] ImmutableArray<NativeElementalDefenseRow> Characters)
{
    public const int ElementCount = 8;

    public void Validate()
    {
        if (Spells.IsDefault || GuardianForces.IsDefault || Characters.IsDefault || Spells.IsEmpty && GuardianForces.IsEmpty && Characters.IsEmpty
            || Spells.Any(row => row is null || row.Percentages.IsDefault || row.Percentages.Length != ElementCount) || Spells.DistinctBy(row => row.Id).Count() != Spells.Length
            || Characters.Any(row => row is null || row.Id >= 8 || row.Percentages.IsDefault || row.Percentages.Length != ElementCount) || Characters.DistinctBy(row => row.Id).Count() != Characters.Length
            || GuardianForces.Any(row => row is null || row.Id >= 16 || row.MinimumLevel == 0 || row.Percentages.IsDefault || row.Percentages.Length != ElementCount)
            || GuardianForces.DistinctBy(row => (row.Id, row.MinimumLevel)).Count() != GuardianForces.Length)
        {
            throw new InvalidDataException("Elemental defense requires unique source records with eight signed element percentages.");
        }
    }

    public NativeElementalDefenseRow? FindSpell(int id) => Spells.FirstOrDefault(row => row.Id == id);
    public NativeElementalDefenseRow? FindCharacter(int id) => Characters.FirstOrDefault(row => row.Id == id);
    public NativeElementalDefenseTier? FindGuardianForce(int id, int level) => GuardianForces.Where(row => row.Id == id && row.MinimumLevel <= level).MaxBy(row => row.MinimumLevel);
}
