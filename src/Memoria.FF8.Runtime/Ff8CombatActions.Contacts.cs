using Memoria.Battle;
using Memoria.Battle.Profiles;

namespace Memoria.FF8.Runtime;

public static partial class Ff8CombatActions
{
    public static bool IsHealing(byte type) => type is 3 or 4 or 5 or 6 or 21 or 25 or 32;
    public static bool IgnoresStatuses(byte type) => type is 27 or 28 or 29 or 35;
    public static bool Physical(byte type) => type is 1 or 7 or 9 or 18 or 36;
    public static bool Revival(byte type) => type is 5 or 6;
    public static bool Fraction(byte type) => type is 5 or 6 or 8 or 20 or 21 or 32;
    public static bool Guardian(byte type) => type is 11 or 15;
    public static bool UsesWeapon(byte command) => command is 28 or EngineGuardianAbilities.SightUnseeingCommand;

    public static int WeaponMultiplier(byte command)
    {
        return command switch
        {
            28 => NativeBattleOrdinaryCommandRules.DarksideMultiplier,
            EngineGuardianAbilities.SightUnseeingCommand => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(command))
        };
    }

    public static byte PhysicalPower(byte nativePower, int multiplier) => (byte)Math.Min(byte.MaxValue, 8 * nativePower * multiplier / 20);

    public static int? FixedAmount(BattleNativeAction action, int level)
    {
        return action.AttackType switch
        {
            4 => action.Power * 50,
            27 => Math.Max(0, action.Power * 100 - (action.Hit ?? 255)),
            29 => 1000 * (action.Power * level / 1000 + 1),
            35 => 1,
            _ => null
        };
    }

    public static int Power(BattleNativeAction action)
    {
        if (Revival(action.AttackType))
        {
            return action.AttackType == 5 ? 4 : 32;
        }
        if (Fraction(action.AttackType))
        {
            return action.Power * 2;
        }
        if (Physical(action.AttackType))
        {
            return PhysicalPower(action.Power, 2);
        }
        return action.AttackType == 28 ? 1 : action.Power * (IsHealing(action.AttackType) ? 5 : 8) / 18;
    }

    public static CombatContact? DescribeContact(BattleNativeAction action, BattleNativeAction weapon, bool gunblade, int level, int damagePercent, int? damageLimit, Func<int>? guardianBoost = null, Ff8ElementRule elementRule = default)
    {
        if (action.PresentationOnly || action.TargetFlags is not byte flags || action.HitCount == 0 || (flags & 0x30) == 0x30)
        {
            return null;
        }
        bool useWeapon = UsesWeapon(action.Command);
        BattleNativeAction source = useWeapon ? weapon : action;
        byte type = source.AttackType;
        if (!useWeapon && (type is not (1 or 2 or 3 or 5 or 6 or 7 or 8 or 9 or 11 or 15 or 20 or 21 or 22 or 26 or 27 or 29 or 32 or 35 or 36) ||
            type == 26 && action.Hit == 0 || NativeBattleParameterRules.Describe(action) != null))
        {
            return null;
        }

        bool healing = IsHealing(type);
        bool physical = useWeapon || Physical(type);
        bool revive = Revival(type);
        bool guardian = Guardian(type);
        int power = useWeapon ? PhysicalPower(source.Power, 2) : Power(source);
        int rate = useWeapon ? Math.Max(0, source.StatusAttack - 100) : Math.Min((int)source.StatusAttack, 100);
        ulong flagsToApply = IgnoresStatuses(type) || useWeapon && rate == 0 ? 0 : Ff8BattleProfile.Pack(source.Statuses0, source.Statuses1);
        if (!healing && (flagsToApply & ~Ff8BattleProfile.Conditions.NativeMask) != 0)
        {
            return null;
        }
        CombatCondition conditions = Ff8BattleProfile.Conditions.Read(flagsToApply);
        CombatOperation operation;
        CombatFraction? fraction = null;
        if (revive)
        {
            operation = CombatOperation.Revive;
            power = power * 100 / 32;
            conditions = CombatCondition.Death;
        }
        else if (FixedAmount(source, level) is int amount)
        {
            operation = CombatOperation.FixedDamage;
            power = amount;
        }
        else if (type is 7 or 8 or 20)
        {
            operation = type == 20 ? CombatOperation.MaximumHpFraction : CombatOperation.CurrentHpFraction;
            fraction = type == 20 ? new(level, (source.PowerModifier ?? 0) - (source.LevelModifier ?? 0) + 100) : new(source.Power, 16);
            power = fraction.Value.Of(100);
            rate = Math.Min(100, (int)(action.Hit ?? 100));
        }
        else if (conditions.HasFlag(CombatCondition.Drain))
        {
            operation = CombatOperation.DrainHp;
            conditions &= ~CombatCondition.Drain;
        }
        else if (power == 0 && conditions != 0)
        {
            operation = healing ? CombatOperation.Remove : CombatOperation.Inflict;
        }
        else if (power == 0 || Fraction(type))
        {
            return null;
        }
        else
        {
            operation = healing ? CombatOperation.Heal : CombatOperation.Damage;
        }

        CombatTargeting targets = Ff8BattleProfile.Targets(flags, revive);
        if (GuardianEffectRules.ChoosesRandomTarget(action))
        {
            targets = targets with { Scope = TargetScope.Random };
        }
        byte? elementPercent = physical ? source.ElementPercent : null;
        CombatElement element = healing || elementPercent == 0 ? CombatElement.None : Ff8BattleProfile.Elements(elementRule.Select(source.Element));
        return new CombatContact(new(operation, element, conditions), targets, power, rate)
        {
            AlwaysHits = useWeapon && gunblade || source.Hit == 255,
            Physical = physical,
            UsesWeaponElement = useWeapon,
            ElementPercent = elementPercent,
            Fraction = fraction,
            RequiresReach = physical,
            IgnoreDefense = type is 15 or 22 or 36,
            Reflectable = NativeBattleReflectionRules.CanReflect(action.Command, action.AttackFlags, type),
            TargetLevelMultiple = type == 26 ? action.Hit ?? byte.MaxValue : 0,
            DamageLimit = damageLimit,
            MagicDamage = guardian ? (defense, random) => NativeBattleDamage.GuardianForce(Math.Clamp(defense, 0, 255), source.Power, level, source.LevelModifier ?? 0, source.PowerModifier ?? 0, damagePercent, random, guardianBoost?.Invoke() ?? 100) : null
        };
    }
}
