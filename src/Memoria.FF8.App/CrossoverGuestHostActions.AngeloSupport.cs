using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions : IFf7BattleGuestAngeloSupport
{
    public Ff7BattleGuestReaction? SelectAngeloSupport(uint hitPoints, uint maximumHp, ushort savedStatuses, uint battleStatuses)
    {
        if (!CanUseLimitFamily(BattleLimitFamily.Combine) || (sourceBattleFlags & 0x10) != 0 || originLimitProgress is not { } learned ||
            !encounter.Working.GuardianForces.Any(gf => (gf.Flags & 1) != 0))
        {
            return null;
        }
        if (hitPoints == 0)
        {
            return (battleStatuses & 0x10000) == 0 && (learned.AngeloFlags & 4) != 0 && ProcessRandomByte() <= 32 ? Ff7BattleGuestReaction.AngeloReverse : null;
        }
        if ((savedStatuses & 5) != 0 || (battleStatuses & 0x4009) != 0)
        {
            return null;
        }
        if ((learned.AngeloFlags & 2) != 0 && BattleCombatant.IsBelowQuarterHitPointThreshold(checked((int)hitPoints), checked((int)maximumHp), encounter.InclusiveLowHitPointThreshold) && ProcessRandomByte() <= 16)
        {
            return Ff7BattleGuestReaction.AngeloRecover;
        }
        return (learned.AngeloFlags & 1) != 0 && ProcessRandomByte() <= 16 ? Ff7BattleGuestReaction.AngeloRush : null;
    }

    private CrossoverGuestAbility? ReadAngeloSupportAbility(ushort ability)
    {
        if (ability is not (0xF00B or 0xF00C or 0xF00D))
        {
            return null;
        }
        BattleNativeAction action = assets.NativeActions.Single(action => action.Command == 240 && action.ActionId == (ability & 255));
        if (action is not { KernelSection: 9, HitCount: 1 } ||
            !(action is { ActionId: 11, AttackType: 1, TargetFlags: 0x59 } or { ActionId: 12, AttackType: 32, TargetFlags: 0x19 } or { ActionId: 13, AttackType: 5, TargetFlags: 0x19 }))
        {
            throw new InvalidDataException("The selected Angelo reaction has no original support action.");
        }
        return new(ability, 240, "Limit", action.Name ?? throw new InvalidDataException("The source action has no battle name."), action, 1, null);
    }
}
