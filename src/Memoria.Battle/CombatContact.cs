namespace Memoria.Battle;

/// <summary>A single contact. Power is calibrated damage power, actual fixed HP, or a percentage for fractions and revival.</summary>
public sealed record CombatContact(SpellEffect Effect, CombatTargeting Targets, int Power, int Chance)
{
    public int? DamageLimit { get; init; }
    public int Accuracy { get; init; } = 100;
    public bool ForceCritical { get; init; }
    public bool Physical { get; init; }
    public bool AlwaysHits { get; init; }
    public bool Reflectable { get; init; }
    public bool RequiresReach { get; init; }
    public bool IgnoreDefense { get; init; }
    public int TargetLevelMultiple { get; init; }
    public Func<int, int, int>? MagicDamage { get; init; }
}
