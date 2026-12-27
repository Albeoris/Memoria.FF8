namespace Memoria.Battle;

/// <summary>Serializable gauge state. A partially spent gauge can still be active.</summary>
public readonly record struct CombatGauge(byte Value, bool Active);

/// <summary>The participant's source owns the rules. The encounter owns the current state and random stream.</summary>
public sealed record CombatGaugeRules(
    CombatGauge Initial,
    Func<CombatGauge, CombatCondition, int, int, Func<int>, CombatGauge> ReceiveHit,
    Func<CombatGauge, bool, CombatGauge> Spend,
    Func<CombatGauge, byte> Exit,
    Func<CombatGauge, CombatGauge> KnockOut)
{
    public CombatCondition ActiveCondition { get; init; }
    public Func<CombatGauge, CombatGauge>? Consume { get; init; }
    public Func<CombatGauge, CombatCondition, int, int>? WeaponPower { get; init; }
}
