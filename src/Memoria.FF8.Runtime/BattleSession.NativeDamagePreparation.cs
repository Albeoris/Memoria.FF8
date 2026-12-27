using Memoria.Battle;

namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private (int Power, BattleNativeAction Action) PrepareNativeFormulaOperands(BattleCombatant actor, BattleNativeAction action)
    {
        int power = ReadGuardianWeaponPower(actor, action);
        NativeBattleDamagePreparation? rules = definition.NativeDamagePreparation;
        if (rules is null || !actor.IsPlayer || action.KernelSection is not (1 or 7))
        {
            return (power, action);
        }
        if (action.KernelSection == 1)
        {
            foreach (NativeBattleGuardianMagicOperand rule in rules.GuardianMagic)
            {
                if (power != rule.BasePower || !GuardianForceIsAssignedToActor(actor, rule.GuardianForce))
                {
                    continue;
                }
                power += rule.AddPower;
                action = action with
                {
                    Statuses1 = rule.BattleStatusLow is { } status ? (action.Statuses1 & 0xFFFFFF00u) | status : action.Statuses1,
                    StatusAttack = rule.StatusAttack ?? action.StatusAttack
                };
            }
        }
        var weaponRules = action.KernelSection == 1 ? rules.MagicWeaponPower : rules.ItemWeaponPower;
        NativeBattlePreparedWeaponPower? weapon = weaponRules.FirstOrDefault(rule => power == rule.BasePower && rule.Weapon.Matches(actor));
        return (power + (weapon?.AddPower ?? 0), action);
    }

    private (int Damage, bool Blocked) ReadNativePercentageDamage(BattleCombatant actor, BattleCombatant target, BattleNativeAction action, int power, int level, CombatContact? source = null)
    {
        NativeBattleDamagePreparation? rules = definition.NativeDamagePreparation;
        if (BlocksPercentageDamage(target))
        {
            return (0, true);
        }
        bool maximum = action.AttackType == 20 || (!actor.IsPlayer && rules?.MaximumHp.Any(rule => rule.AttackType == action.AttackType && (NativeSavedStatusBits(actor) & rule.CasterSavedStatus) != 0) == true);
        int hitPoints = maximum ? target.MaximumHp : target.CurrentHp;
        int damage = source is { Effect.Operation: CombatOperation.CurrentHpFraction or CombatOperation.MaximumHpFraction }
            ? (source.Fraction ?? new CombatFraction(source.Power, 100)).Of(hitPoints)
            : action.AttackType == 20
                ? unchecked(level * hitPoints) / ((action.PowerModifier ?? 0) - (action.LevelModifier ?? 0) + 100)
                : unchecked(power * hitPoints) / 16;
        return (rules?.ApplyPercentageResistance(damage, action.AttackType, NativeSavedStatusBits(target), !target.IsPlayer) ?? damage, false);
    }
    private bool BlocksPercentageDamage(BattleCombatant target)
    {
        return (target.NativeCombatantFlags & 0x10000) != 0 && definition.NativeDamagePreparation?.BypassPercentageImmunity != true;
    }
}
