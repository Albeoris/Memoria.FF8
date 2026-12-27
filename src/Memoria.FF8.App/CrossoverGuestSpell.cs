using Memoria.Battle;
using Memoria.Battle.Profiles;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal static class CrossoverGuestSpell
{
    internal static SpellTemplate? FromFf7(Ff7BattleAttack attack)
    {
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(attack);
        if (action.TargetsMagicPoints || action.UsePhysicalStats || attack.AdditionalEffect != byte.MaxValue || (attack.TargetFlags & 0x80) != 0)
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
        CombatOperation? operation = action.Formula switch
        {
            0x25 when action.Healing => CombatOperation.Heal,
            0x22 when !action.Healing => CombatOperation.Damage,
            0x23 or 0x83 when !action.Healing => CombatOperation.CurrentHpFraction,
            0x04 or 0x24 when !action.Healing => CombatOperation.MaximumHpFraction,
            0x26 when !action.Healing => CombatOperation.FixedDamage,
            _ => null
        };
        return operation.HasValue ? new(new(operation.Value, elements, conditions), attack.Power) : null;
    }

    internal static SpellTemplate? FromFf8(BattleActionDefinition ability)
    {
        if (ability is not { Ability: BattleAbility.Magic, NativeAction: { } action, Available: true } || action.Extension != null || action.Formula != null || action.HitCount > 1)
        {
            return null;
        }
        if (ability.Effect == BattleActionEffect.Revive)
        {
            return new(new(CombatOperation.Revive), action.AttackType == 6 ? 100 : action.Power);
        }
        ulong flags = Ff8BattleProfile.Pack(action.Statuses0, action.Statuses1);
        if ((flags & ~Ff8BattleProfile.Conditions.NativeMask) != 0 || (action.Statuses0 & ~byte.MaxValue) != 0)
        {
            return null;
        }
        CombatCondition conditions = Ff8BattleProfile.Conditions.Read(flags);
        CombatOperation? operation = ability.Effect switch
        {
            BattleActionEffect.Heal => CombatOperation.Heal,
            BattleActionEffect.Damage when conditions.HasFlag(CombatCondition.Drain) => CombatOperation.DrainHp,
            BattleActionEffect.Damage => CombatOperation.Damage,
            BattleActionEffect.Status when conditions != 0 => CombatOperation.Inflict,
            BattleActionEffect.RemoveStatus when conditions != 0 => CombatOperation.Remove,
            BattleActionEffect.Native when action.AttackType == 8 => CombatOperation.CurrentHpFraction,
            _ => null
        };
        return operation.HasValue ? new(new(operation.Value, Ff8BattleProfile.Elements(action.Element), conditions & ~CombatCondition.Drain), action.Power) : null;
    }

    internal static SpellEffect? FromFf9(BattleAttack attack, uint statuses)
    {
        // Program selects the operation in the source interpreter, independent of the ability and visual identities.
        CombatOperation? operation = attack.Program switch
        {
            9 => CombatOperation.Damage,
            10 => CombatOperation.Heal,
            11 or 14 or 103 or 108 or 109 when statuses != 0 => CombatOperation.Inflict,
            12 when statuses != 0 => CombatOperation.Remove,
            13 => CombatOperation.Revive,
            15 => CombatOperation.DrainMp,
            16 => CombatOperation.DrainHp,
            17 => CombatOperation.MaximumHpFraction,
            91 => CombatOperation.CurrentHpFraction,
            26 => CombatOperation.FixedDamage,
            _ => null
        };
        if (operation is CombatOperation.Heal or CombatOperation.Revive)
        {
            return new(operation.Value);
        }
        return operation.HasValue ? new(operation.Value, Ff9BattleProfile.Elements(attack.Element), Ff9BattleProfile.Conditions.Read(statuses)) : null;
    }
}
