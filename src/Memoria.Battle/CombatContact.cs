namespace Memoria.Battle;

/// <summary>Source units for proportional damage. Keep the ratio exact until target HP is known.</summary>
public readonly record struct CombatFraction(int Numerator, int Denominator)
{
    public int Of(int value)
    {
        if (Numerator < 0 || Denominator <= 0)
        {
            throw new InvalidDataException("A damage fraction requires a nonnegative numerator and a positive denominator.");
        }
        return checked((int)((long)value * Numerator / Denominator));
    }
}

/// <summary>A single contact. Power is calibrated damage power, actual fixed HP, or a percentage for fractions and revival.</summary>
public sealed record CombatContact(SpellEffect Effect, CombatTargeting Targets, int Power, int Chance)
{
    /// <summary>Contacts with an explicit HP amount bypass stat-based damage formulas.</summary>
    public int? DirectAmount => Effect.Operation switch
    {
        CombatOperation.Inflict or CombatOperation.Remove => 0,
        CombatOperation.FixedDamage => Power,
        _ => null
    };

    public int? DamageLimit { get; init; }
    public CombatFraction? Fraction { get; init; }
    public int Accuracy { get; init; } = 100;
    public bool ForceCritical { get; init; }
    public bool Physical { get; init; }
    public bool UsesWeaponElement { get; init; }
    public byte? ElementPercent { get; init; }
    public bool AlwaysHits { get; init; }
    public bool Reflectable { get; init; }
    public bool RequiresReach { get; init; }
    public bool IgnoreDefense { get; init; }
    public int TargetLevelMultiple { get; init; }
    public Func<int, int, int>? MagicDamage { get; init; }
}
