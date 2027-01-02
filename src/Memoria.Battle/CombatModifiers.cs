namespace Memoria.Battle;

/// <summary>Source-owned persistent effects that have no matching condition in the encounter.</summary>
public readonly record struct CombatModifiers(Func<int, int>? HitRate, Func<int, int>? DamageTaken)
{
    public int Accuracy(int value) => HitRate?.Invoke(value) ?? value;
    public int Incoming(int amount) => amount > 0 && DamageTaken != null ? DamageTaken(amount) : amount;
}
