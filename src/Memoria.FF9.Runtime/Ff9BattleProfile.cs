using Memoria.Battle;

namespace Memoria.FF9.Runtime;

public static partial class Ff9BattleProfile
{
    public static CombatProfile Profile => new(Conditions, Elements(byte.MaxValue));

    public static ConditionMap Conditions { get; } = new(
        ((uint)BattleCondition.Petrify, CombatCondition.Petrify),
        ((uint)BattleCondition.Venom, CombatCondition.Venom),
        ((uint)BattleCondition.Virus, CombatCondition.Virus),
        ((uint)BattleCondition.Silence, CombatCondition.Silence),
        ((uint)BattleCondition.Blind, CombatCondition.Blind),
        ((uint)BattleCondition.Trouble, CombatCondition.Trouble),
        ((uint)BattleCondition.Zombie, CombatCondition.Zombie),
        ((uint)BattleCondition.EasyKill, CombatCondition.EasyKill),
        ((uint)BattleCondition.Death, CombatCondition.Death),
        ((uint)BattleCondition.LowHp, CombatCondition.LowHp),
        ((uint)BattleCondition.Confuse, CombatCondition.Confuse),
        ((uint)BattleCondition.Berserk, CombatCondition.Berserk),
        ((uint)BattleCondition.Stop, CombatCondition.Stop),
        ((uint)BattleCondition.AutoLife, CombatCondition.AutoLife),
        ((uint)BattleCondition.Trance, CombatCondition.Trance),
        ((uint)BattleCondition.Defend, CombatCondition.Defend),
        ((uint)BattleCondition.Poison, CombatCondition.Poison),
        ((uint)BattleCondition.Sleep, CombatCondition.Sleep),
        ((uint)BattleCondition.Regen, CombatCondition.Regen),
        ((uint)BattleCondition.Haste, CombatCondition.Haste),
        ((uint)BattleCondition.Slow, CombatCondition.Slow),
        ((uint)BattleCondition.Float, CombatCondition.Float),
        ((uint)BattleCondition.Shell, CombatCondition.Shell),
        ((uint)BattleCondition.Protect, CombatCondition.Protect),
        ((uint)BattleCondition.Heat, CombatCondition.Heat),
        ((uint)BattleCondition.Freeze, CombatCondition.Freeze),
        ((uint)BattleCondition.Vanish, CombatCondition.Vanish),
        ((uint)BattleCondition.Doom, CombatCondition.Doom),
        ((uint)BattleCondition.Mini, CombatCondition.Mini),
        ((uint)BattleCondition.Reflect, CombatCondition.Reflect),
        ((uint)BattleCondition.Jump, CombatCondition.Jump),
        ((uint)BattleCondition.GradualPetrify, CombatCondition.GradualPetrify));

    public static CombatTargeting Targets(Formats.BattleAttack attack)
    {
        TargetScope scope = attack.Cursor switch
        {
            0 or 1 or 2 => TargetScope.Single,
            3 or 4 or 5 => TargetScope.SelectableGroup,
            6 or 7 or 8 or 11 => TargetScope.Group,
            12 => TargetScope.Everyone,
            13 => TargetScope.Self,
            _ => throw new NotSupportedException("The selected command requires a special cursor.")
        };
        bool eitherSide = attack.Cursor is 0 or 3 or 6 or 12;
        bool allies = eitherSide ? attack.DefaultCursor : attack.Cursor is 1 or 4 or 7 or 13;
        return new(scope, allies, eitherSide, attack.TargetsDead);
    }

    public static uint Targets(CombatTargeting targets)
    {
        int side = targets.EitherSide ? 0 : targets.Allies ? 1 : 2;
        int cursor = targets.Scope switch
        {
            TargetScope.Single => side,
            TargetScope.SelectableGroup => side + 3,
            TargetScope.Group or TargetScope.Random => side + 6,
            TargetScope.Everyone => 12,
            TargetScope.Self => 13,
            _ => throw new ArgumentOutOfRangeException(nameof(targets))
        };
        return (uint)cursor | (targets.Allies ? 16u : 0u) | (targets.Revive ? 0xA0000000u : 0u);
    }

    public static CombatElement Elements(byte mask) => (CombatElement)((mask & 15) | (mask & 0xF0) << 2);

    public static byte Elements(CombatElement mask) => (byte)(((int)mask & 15) | ((int)mask & 0x3C0) >> 2);
}
