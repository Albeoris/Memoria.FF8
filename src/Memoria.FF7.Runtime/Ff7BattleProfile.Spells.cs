using Memoria.Battle;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public static partial class Ff7BattleProfile
{
    public static SpellTemplate? DescribeSpell(Ff7BattleAttack attack)
    {
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(attack);
        if (action.TargetsMagicPoints || action.UsePhysicalStats || attack.AdditionalEffect != byte.MaxValue)
        {
            return null;
        }
        uint statuses = Ff7NativeBattleStatuses.ReadRecordMask(attack);
        int mode = Ff7NativeBattleStatuses.ReadRecordMode(attack);
        if ((statuses & ~Ff7BattleProfile.Conditions.NativeMask) != 0 || mode == 2 && statuses != 0)
        {
            return null;
        }
        if (Ff7NativeBattleActionResolver.IsRevival(attack))
        {
            return new(new(CombatOperation.Revive), attack.Power);
        }
        CombatCondition conditions = Ff7BattleProfile.Conditions.Read(statuses);
        CombatElement elements = Ff7BattleProfile.Elements(action.NativeElements);
        if (attack.Power == 0 && statuses != 0)
        {
            return new(new(mode == 1 ? CombatOperation.Remove : CombatOperation.Inflict, elements, conditions), 0);
        }
        if (attack.Power == 0 || mode == 1 && statuses != 0)
        {
            return null;
        }
        CombatOperation? operation = DamageOperation(action);
        return operation.HasValue ? new(new(operation.Value, elements, conditions), attack.Power) : null;
    }

    private static CombatOperation? DamageOperation(Ff7BattleDamageAction action)
    {
        return action.Formula switch
        {
            0x25 when action.Healing => CombatOperation.Heal,
            0x11 when action.UsePhysicalStats && !action.Healing => CombatOperation.Damage,
            0x22 when !action.Healing => CombatOperation.Damage,
            0x23 or 0x83 when !action.Healing => CombatOperation.CurrentHpFraction,
            0x04 or 0x24 when !action.Healing => CombatOperation.MaximumHpFraction,
            0x26 when !action.Healing => CombatOperation.FixedDamage,
            _ => null
        };
    }

    public static CombatContact? DescribeContact(Ff7BattleDamageAction action, Ff7BattleAttack? record, ushort elements, byte flags)
    {
        uint mask = Ff7NativeBattleStatuses.ReadRecordMask(record);
        int mode = Ff7NativeBattleStatuses.ReadRecordMode(record);
        if ((mask & ~Conditions.NativeMask) != 0 || mode == 2 && mask != 0 || record is { AdditionalEffect: not byte.MaxValue } ||
            action.ParameterOperation != null || action.SourceMissingHitPoints || action.SourceMaximumHitPointMultiplier != 0 || action.BaseDamage != null || action.FractionDenominator != 0)
        {
            return null;
        }
        CombatCondition conditions = Conditions.Read(mask);
        bool revival = action.RequiresKnockedOutTarget || record != null && Ff7NativeBattleActionResolver.IsRevival(record);
        int power = action.Power;
        int rate = mask == 0 ? 0 : record == null ? 100 : StatusChance(record.StatusChange);
        CombatFraction? fraction = null;
        CombatOperation operation;
        if (revival)
        {
            operation = CombatOperation.Revive;
            power = power * 100 / 32;
        }
        else if (power == 0 && mask != 0)
        {
            operation = mode == 1 || action.Healing ? CombatOperation.Remove : CombatOperation.Inflict;
        }
        else if (action.TargetsMagicPoints || mode == 1 && mask != 0 || power == 0 && action.FixedDamage == null || DamageOperation(action) is not { } damage)
        {
            return null;
        }
        else
        {
            operation = damage;
            if (operation is CombatOperation.MaximumHpFraction or CombatOperation.CurrentHpFraction)
            {
                fraction = new(power, 32);
                power = fraction.Value.Of(100);
                rate = Math.Min(100, (int)action.Accuracy);
            }
            else if (operation == CombatOperation.FixedDamage)
            {
                power = action.FixedDamage ?? power * 20;
            }
        }
        return new CombatContact(new(operation, Elements(elements), conditions), Targets(flags, revival), power, rate)
        {
            Fraction = fraction,
            Accuracy = action.Accuracy,
            ForceCritical = action.ForceCritical,
            Physical = action.UsePhysicalStats,
            AlwaysHits = action.AlwaysHits,
            Reflectable = action.Reflectable,
            RequiresReach = action.UsePhysicalStats && !action.LongRange,
            TargetLevelMultiple = action.RequiredTargetLevelMultiple,
            IgnoreDefense = action.IgnoreDefense
        };
    }
}
