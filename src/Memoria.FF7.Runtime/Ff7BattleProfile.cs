using Memoria.Battle;

namespace Memoria.FF7.Runtime;

public static partial class Ff7BattleProfile
{
    public static CombatProfile Profile => new(Conditions, AvailableElements);

    public static ConditionMap Conditions { get; } = new(
        (Ff7NativeBattleActionResolver.Death, CombatCondition.Death),
        (Ff7NativeBattleActionResolver.Sleep, CombatCondition.Sleep),
        (Ff7NativeBattleActionResolver.Poison, CombatCondition.Poison),
        (Ff7NativeBattleStatuses.Sadness, CombatCondition.Sadness),
        (Ff7NativeBattleStatuses.Fury, CombatCondition.Fury),
        (Ff7NativeBattleStatuses.Confusion, CombatCondition.Confuse),
        (Ff7NativeBattleStatuses.Silence, CombatCondition.Silence),
        (Ff7NativeBattleStatuses.Haste, CombatCondition.Haste),
        (Ff7NativeBattleActionResolver.Slow, CombatCondition.Slow),
        (Ff7NativeBattleStatuses.Stop, CombatCondition.Stop),
        (Ff7NativeBattleStatuses.Frog, CombatCondition.Frog),
        (Ff7NativeBattleStatuses.Small, CombatCondition.Mini),
        (Ff7NativeBattleStatuses.SlowNumb, CombatCondition.GradualPetrify),
        (Ff7NativeBattleStatuses.Petrify, CombatCondition.Petrify),
        (Ff7NativeBattleStatuses.Regen, CombatCondition.Regen),
        (Ff7NativeBattleStatuses.Barrier, CombatCondition.Protect),
        (Ff7NativeBattleStatuses.MagicBarrier, CombatCondition.Shell),
        (Ff7NativeBattleStatuses.Reflect, CombatCondition.Reflect),
        (Ff7NativeBattleStatuses.Shield, CombatCondition.Shield),
        (Ff7NativeBattleStatuses.DeathSentence, CombatCondition.Doom),
        (Ff7NativeBattleStatuses.Manipulate, CombatCondition.Manipulate),
        (Ff7NativeBattleStatuses.Berserk, CombatCondition.Berserk),
        (Ff7NativeBattleStatuses.Peerless, CombatCondition.Invincible),
        (Ff7NativeBattleStatuses.Paralysis, CombatCondition.Paralysis),
        (Ff7NativeBattleActionResolver.Darkness, CombatCondition.Blind),
        (Ff7NativeBattleStatuses.DualDrain, CombatCondition.DualDrain),
        (Ff7NativeBattleStatuses.DeathForce, CombatCondition.DeathForce),
        (Ff7NativeBattleStatuses.Resist, CombatCondition.Resist),
        (Ff7NativeBattleStatuses.LuckyGirl, CombatCondition.LuckyGirl),
        (Ff7NativeBattleStatuses.Imprisoned, CombatCondition.Imprisoned));

    public static CombatTargeting Targets(byte flags, bool revive = false)
    {
        TargetScope scope = (flags & 0x40) != 0 ? TargetScope.Everyone
            : (flags & 0x80) != 0 ? TargetScope.Random
            : (flags & 8) != 0 ? TargetScope.SelectableGroup
            : (flags & 4) != 0 ? TargetScope.Group
            : TargetScope.Single;
        return new(scope, (flags & 2) == 0, (flags & 0x10) == 0, revive);
    }

    public static byte Targets(CombatTargeting targets, bool selectable = false)
    {
        if (targets.Scope == TargetScope.Self)
        {
            return 0;
        }
        int flags = targets.Scope switch
        {
            TargetScope.Single => 0,
            TargetScope.Group => 4,
            TargetScope.SelectableGroup => 8,
            TargetScope.Everyone => 0x40,
            TargetScope.Random => 0x84,
            _ => throw new NotSupportedException("A caster-only action requires explicit caster selection.")
        };
        return (byte)(flags | (selectable ? 1 : 0) | (targets.Allies ? 0 : 2) | (targets.EitherSide ? 0 : 0x10));
    }

    public const byte AddedEffectChance = 5;

    public static int StatusChance(int change) => Math.Clamp((change & 63) * 4 - 1, 0, 100);

    public static byte StatusThreshold(int chance) => chance <= 0 ? (byte)0 : chance >= 100 ? (byte)63 : (byte)Math.Clamp((chance + 4) / 4, 0, 25);

    public static CombatAffinities Affinities(Ff7EquipmentEffects equipment)
    {
        return new(Elements(equipment.AttackElements), Elements(equipment.WeakElements), Elements(equipment.HalfElements), Elements(equipment.NullElements), Elements(equipment.AbsorbElements),
            Conditions.Read(equipment.AttackStatuses), Conditions.Read(equipment.ImmuneStatuses), Conditions.Read(equipment.InitialStatuses), Conditions.Read(equipment.PermanentStatuses))
        {
            OnHitChance = equipment.AttackStatuses != 0 ? StatusChance(AddedEffectChance) : 0
        };
    }

    public static Ff7EquipmentEffects Equipment(CombatAffinities value)
    {
        return new(Elements(value.Attack), Elements(value.Weak), Elements(value.Half), Elements(value.Immune), Elements(value.Absorb),
            (uint)Conditions.Write(value.OnHit), (uint)Conditions.Write(value.Prevented), (uint)Conditions.Write(value.Initial), (uint)Conditions.Write(value.Permanent), null);
    }

    public const CombatElement AvailableElements = (CombatElement)0x1FF;

    public static CombatElement Elements(ushort mask) => mask == ushort.MaxValue ? CombatElement.None : (CombatElement)mask & AvailableElements;

    public static ushort Elements(CombatElement mask) => (ushort)(mask & AvailableElements);
}
