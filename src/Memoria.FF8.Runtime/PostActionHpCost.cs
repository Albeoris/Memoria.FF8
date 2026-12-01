using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>Debits the player caster after an installed action completes.</summary>
public sealed record PostActionHpCost(
    [property: JsonRequired] byte Command,
    [property: JsonRequired] ushort ActionId,
    [property: JsonRequired] int MaximumHpDivisor,
    [property: JsonRequired] int Numerator,
    [property: JsonRequired] int Denominator)
{
    public void Validate()
    {
        if (Command == 0 || MaximumHpDivisor is < 1 or > 1000 || Numerator is < 1 or > 1000 ||
            Denominator is < 1 or > 1000 || Numerator > MaximumHpDivisor * Denominator)
        {
            throw new InvalidDataException("A post-action HP cost requires a player command and a bounded fraction of maximum HP.");
        }
    }

    internal int Calculate(int maximumHp)
    {
        return checked((int)((long)(maximumHp / MaximumHpDivisor) * Numerator / Denominator));
    }
}
