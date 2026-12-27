using Memoria.Battle;
using Memoria.Battle.Profiles;

namespace Memoria.FF8.Runtime;

public static partial class Ff8CombatActions
{
    public static SpellTemplate? DescribeSpell(BattleActionDefinition ability)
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
}
