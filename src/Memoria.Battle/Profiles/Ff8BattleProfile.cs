namespace Memoria.Battle.Profiles;

/// <summary>The saved byte precedes the battle word in junction and resistance rows.</summary>
public static class Ff8BattleProfile
{
    public static CombatProfile Profile => new(Conditions, Elements(byte.MaxValue));

    public static ConditionMap Conditions { get; } = new(
        (1UL << 0, CombatCondition.Death),
        (1UL << 1, CombatCondition.Poison),
        (1UL << 2, CombatCondition.Petrify),
        (1UL << 3, CombatCondition.Blind),
        (1UL << 4, CombatCondition.Silence),
        (1UL << 5, CombatCondition.Berserk),
        (1UL << 6, CombatCondition.Zombie),
        (1UL << 8, CombatCondition.Sleep),
        (1UL << 9, CombatCondition.Haste),
        (1UL << 10, CombatCondition.Slow),
        (1UL << 11, CombatCondition.Stop),
        (1UL << 12, CombatCondition.Regen),
        (1UL << 13, CombatCondition.Protect),
        (1UL << 14, CombatCondition.Shell),
        (1UL << 15, CombatCondition.Reflect),
        (1UL << 16, CombatCondition.Aura),
        (1UL << 17, CombatCondition.Curse),
        (1UL << 18, CombatCondition.Doom),
        (1UL << 19, CombatCondition.Invincible),
        (1UL << 20, CombatCondition.GradualPetrify),
        (1UL << 21, CombatCondition.Float),
        (1UL << 22, CombatCondition.Confuse),
        (1UL << 23, CombatCondition.Drain),
        (1UL << 24, CombatCondition.Eject),
        (1UL << 25, CombatCondition.Double),
        (1UL << 26, CombatCondition.Triple),
        (1UL << 27, CombatCondition.Defend),
        (1UL << 32, CombatCondition.Vit0),
        (1UL << 33, CombatCondition.AngelWing));

    public static CombatTargeting Targets(byte flags, bool revive = false)
    {
        bool allies = (flags & 0x40) == 0;
        bool eitherSide = (flags & 0x0C) == 4;
        TargetScope scope = (flags & 0x30) switch
        {
            0x20 => TargetScope.Everyone,
            0x10 when allies && (flags & 0x0C) == 8 => TargetScope.Self,
            0 when (flags & 2) != 0 => TargetScope.Random,
            0 => TargetScope.Group,
            _ => TargetScope.Single
        };
        return new(scope, allies, eitherSide, revive);
    }

    public static byte Targets(CombatTargeting targets, byte original)
    {
        int side = (targets.Allies ? 0 : 0x40) | (targets.EitherSide ? 4 : 0);
        int flags = targets.Scope switch
        {
            TargetScope.Single or TargetScope.SelectableGroup => 0x10 | side,
            TargetScope.Group => side,
            TargetScope.Everyone => 0x20,
            TargetScope.Random => side | 2,
            TargetScope.Self => 0x18,
            _ => throw new ArgumentOutOfRangeException(nameof(targets))
        };
        return (byte)(flags | (original & 0x81));
    }

    public static ulong Pack(ushort saved, uint battle) => (saved & 0xFFu) | (ulong)battle << 8;

    public static CombatElement Elements(byte mask) => (CombatElement)((mask & 0x5F) | (mask & 0x20) << 2 | (mask & 0x80) << 1);

    public static byte Elements(CombatElement mask) => (byte)(((int)mask & 0x5F) | ((int)mask & 0x80) >> 2 | ((int)mask & 0x100) >> 1);
}
