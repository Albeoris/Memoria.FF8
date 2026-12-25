using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>Original saved record GF WORD+88, command/ability bytes+80..87 and magic junction bytes+92..111.</summary>
public sealed record NativeCharacterJunction([property: JsonRequired] uint GuardianForces, [property: JsonRequired] uint Commands, [property: JsonRequired] uint Abilities, [property: JsonRequired] byte[] MagicJunctions)
{
    public const int EquippedCommandCount = 3;

    [JsonIgnore]
    public IEnumerable<int> GuardianForceAssignments => Enumerable.Range(0, NativeCharacterVitals.MaximumGuardianForceCount).Where(id => (GuardianForces & (1u << id)) != 0);

    public void Validate()
    {
        if (MagicJunctions is not { Length: 20 })
        {
            throw new InvalidDataException("Native junction fields lack their original twenty magic bytes.");
        }
    }

    public NativeCharacterJunction Reset()
    {
        Validate();
        return this with { GuardianForces = 0, Commands = 0, Abilities = 0, MagicJunctions = new byte[20] };
    }

    public bool Equals(NativeCharacterJunction? other)
    {
        return other is not null && GuardianForces == other.GuardianForces && Commands == other.Commands && Abilities == other.Abilities && MagicJunctions.AsSpan().SequenceEqual(other.MagicJunctions);
    }

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(GuardianForces);
        hash.Add(Commands);
        hash.Add(Abilities);
        foreach (byte value in MagicJunctions)
        {
            hash.Add(value);
        }
        return hash.ToHashCode();
    }
}
