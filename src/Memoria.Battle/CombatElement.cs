namespace Memoria.Battle;

[Flags]
public enum CombatElement : ushort
{
    None = 0,
    Fire = 1,
    Ice = 2,
    Lightning = 4,
    Earth = 8,
    Poison = 16,
    Gravity = 32,
    Water = 64,
    Wind = 128,
    Holy = 256,
    Shadow = 512
}

public readonly record struct CombatAffinities(CombatElement Attack, CombatElement Weak, CombatElement Half, CombatElement Immune, CombatElement Absorb, CombatCondition OnHit, CombatCondition Prevented, CombatCondition Initial, CombatCondition Permanent)
{
    public int OnHitChance { get; init; }

    /// <summary>Apply a junction's elemental share to the signed difference before the host's damage cap.</summary>
    public static int MixPhysicalDamage(int neutral, int elemental, byte percent)
    {
        return checked((int)(neutral + ((long)elemental - neutral) * percent / 100));
    }

    public int DamagePercent(CombatElement element)
    {
        if ((Absorb & element) != 0)
        {
            return -100;
        }
        if ((Immune & element) != 0)
        {
            return 0;
        }
        if ((Half & element) != 0)
        {
            return 50;
        }
        return (Weak & element) != 0 ? 200 : 100;
    }
}
