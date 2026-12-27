using Memoria.Battle;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public static partial class Ff9BattleProfile
{
    public static SpellEffect? DescribeSpell(BattleAttack attack, uint statuses)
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
