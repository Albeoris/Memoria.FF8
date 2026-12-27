using Memoria.Battle;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public static partial class Ff9BattleProfile
{
    public static BattleGuestCommand Unavailable(string name, int cost, string reason)
    {
        return new BattleGuestCommand(name, new BattleAttack(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), cost, UnavailableReason: reason);
    }

    public static BattleGuestCommand BindContact(string name, int cost, CombatContact? contact)
    {
        if (contact is null)
        {
            return Unavailable(name, cost, "This command requires its source battle system.");
        }

        SpellEffect effect = contact.Effect;
        BattleCondition statuses = (BattleCondition)Conditions.Write(effect.Conditions);
        if (effect.Operation == CombatOperation.Remove ? statuses == 0 : Conditions.Read((uint)statuses) != effect.Conditions)
        {
            return Unavailable(name, cost, "This status has no FFIX counterpart.");
        }
        byte element = Elements(effect.Elements);
        bool fraction = effect.Operation is CombatOperation.MaximumHpFraction or CombatOperation.CurrentHpFraction;
        if (Elements(element) != effect.Elements && !(fraction && effect.Elements == CombatElement.Gravity))
        {
            return Unavailable(name, cost, "This element has no FFIX counterpart.");
        }
        int power = contact.Power;
        int rate = contact.Chance;
        int program = effect.Operation switch
        {
            CombatOperation.Revive => 13,
            CombatOperation.Remove => 12,
            CombatOperation.Inflict => rate == 100 ? 103 : 11,
            CombatOperation.DrainHp => 16,
            CombatOperation.DrainMp => 15,
            CombatOperation.Heal when statuses == 0 => 10,
            CombatOperation.Damage when contact.Physical => contact.AlwaysHits ? 100 : 8,
            CombatOperation.Damage => 9,
            CombatOperation.CurrentHpFraction when statuses == 0 => 91,
            CombatOperation.MaximumHpFraction when statuses == 0 => 17,
            CombatOperation.FixedDamage when statuses == 0 => 26,
            _ => 0
        };
        if (program == 0)
        {
            return Unavailable(name, cost, "This spell requires a source damage or recovery operation.");
        }
        if (effect.Operation == CombatOperation.Revive)
        {
            statuses |= BattleCondition.Death;
        }
        int? fixedDamage = null;
        if (effect.Operation == CombatOperation.FixedDamage)
        {
            // The two native bytes cannot encode every guest's fixed HP amount.
            int amount = Math.Max(0, power);
            fixedDamage = amount;
            power = amount / 100;
            rate = amount % 100;
        }
        uint targeting = Targets(contact.Targets);
        byte category = (byte)((contact.Physical ? 8 : 2 | 16) | (contact.Reflectable ? 1 : 0));
        BattleAttack attack = new(targeting, (byte)program, (byte)Math.Clamp(power, 0, 255), element, (byte)Math.Clamp(rate, 0, 100), category, 0, (byte)Math.Min(cost, 255), 0, 0, 0);
        return new BattleGuestCommand(name, attack, cost, statuses)
        {
            RandomTarget = contact.Targets.Scope == TargetScope.Random,
            RequiresReach = contact.RequiresReach,
            TargetLevelMultiple = contact.TargetLevelMultiple,
            IgnoreDefense = contact.IgnoreDefense,
            MagicDamage = contact.MagicDamage,
            FixedDamage = fixedDamage,
            DamageLimit = contact.DamageLimit
        };
    }
}
