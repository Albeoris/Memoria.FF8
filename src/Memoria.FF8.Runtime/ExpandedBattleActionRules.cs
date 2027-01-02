namespace Memoria.FF8.Runtime;

public static class ExpandedBattleActionRules
{
    public static bool SupportsContacts(BattleNativeAction action)
    {
        return action.HitCount > 0 && !action.PresentationOnly && action.CrisisLevel is null &&
            (action.AttackType is 1 or 2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 11 or 15 or 18 or 20 or 21 or 22 or 25 or 26 or 27 or 28 or 29 or 30 or 32 or 33 or 34 or 35 or 36 ||
             action is { Command: 2 or 6, KernelSection: 1, AttackType: 12, HitCount: 1, Power: 0, Element: 0, StatusAttack: 0, Statuses0: 0, Statuses1: 0 } ||
             action.Extension is not null || action.Formula?.Damage == BattleActionDamageFormula.Magic) &&
            ((action.Statuses1 & 0x10000) == 0 || action.Formula?.Statuses == BattleActionStatusOperation.Remove || IsMagicEjection(action));
    }

    public static bool SupportsEnemyContacts(BattleNativeAction action)
    {
        return SupportsContacts(action) || action is { Command: 8 or 236, AttackType: 0, Power: 0, Statuses0: 0, Statuses1: 0, AttackFlags: 3, HitCount: 1 } ||
            action is { Command: 8, KernelSection: 3, AttackType: 0, Power: 0, Element: 0, StatusAttack: 0, Statuses0: 0, Statuses1: 0, AttackFlags: 0 or 1, HitCount: 1, PresentationOnly: false, CrisisLevel: null } ||
            action is { Command: 8, KernelSection: 3, AttackType: 16, Power: > 0, Element: 0, Statuses0: 0, Statuses1: 0, HitCount: 1, PresentationOnly: false, CrisisLevel: null } ||
            IsEnemyEjection(action);
    }

    private static bool IsEnemyEjection(BattleNativeAction action)
    {
        // Pure Eject follows the shared status/contact path even when the native graphics have no expanded binding.
        return action is { Command: 8, KernelSection: 3, AttackType: 1 or 2, Power: 0, Element: 0, StatusAttack: > 0, Statuses0: 0, Statuses1: 0x10000 or 0x4010000, HitCount: 1, PresentationOnly: false, CrisisLevel: null };
    }

    private static bool IsMagicEjection(BattleNativeAction action)
    {
        return action is { Command: 2 or 247, KernelSection: 1, AttackType: 2, Power: 0, Element: 0, HitCount: 1, AttackFlags: 0x23, StatusAttack: > 0, Statuses0: 0, Statuses1: 0x10000, PresentationOnly: false, CrisisLevel: null };
    }

    public static bool SupportsDrawnEnemyMagic(BattleNativeAction action)
    {
        return action is { Command: 2, KernelSection: 1, ActionId: > 0, TargetFlags: byte flags } && (flags & 0x30) != 0x30 &&
            (SupportsContacts(action) || SupportsMagicCure(action));
    }

    public static bool SupportsMagicCure(BattleNativeAction action)
    {
        // Esuna and Full-cure erase Eject along with other statuses. They never apply Eject.
        return action is { Command: 2 or 247, KernelSection: 1, HitCount: 1, PresentationOnly: false, CrisisLevel: null } &&
            action is { AttackType: 3, Statuses1: 0x100520D } or { AttackType: 32, Statuses1: 0x100560D };
    }

    public static bool SupportsCompelledAction(BattleAbility ability, BattleNativeAction action)
    {
        return SupportsPlayerAction(ability, action) || action.HitCount == 1 && !action.PresentationOnly && action.CrisisLevel is null &&
            (ability, action.Command, action.KernelSection, action.AttackType) is (BattleAbility.Magic, 2, 1, 3 or 32) or (BattleAbility.Item, 4, 7, 4 or 32) &&
            action.TargetFlags is byte flags && (flags & 0x30) != 0x30 && (flags & 1) == 0 && (action.Statuses1 & 0x10000) != 0;
    }

    public static bool SupportsPlayerAction(BattleAbility ability, BattleNativeAction action)
    {
        return (ability, action.Command) is (BattleAbility.Magic, 2) or (BattleAbility.Item, 4) or (BattleAbility.Technique, 1) &&
            action.TargetFlags is byte flags && (flags & 0x30) != 0x30 && ((flags & 1) == 0 || action.AttackType is 5 or 6) &&
            (SupportsContacts(action) || SupportsMagicCure(action));
    }
}
