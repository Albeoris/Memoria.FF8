namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private const int StrategicRedGiantMeltdown = 49;

    private bool UsesRedGiantRecoveryPolicy => EncounterId == 441 && strategicActionUses is not null;

    private bool CanUseStrategicTargetedResource(BattleCombatant actor, BattleActionDefinition action, BattleCombatant target)
    {
        return CanUseStrategicResource(actor.Id, action.Ability, action.Id) ||
            UsesRedGiantRecoveryPolicy && IsStrategicHpRecovery(action) &&
            CanRepeatStrategicRecovery(actor, action, BuildActionTargetRequest(actor, target, action));
    }

    private static bool IsStrategicHpRecovery(BattleActionDefinition action)
    {
        return IsNativeRevive(action) || action.NativeAction is { AttackType: 25 } or { AttackType: 3 or 4 or 21 or 32, Power: > 0 } ||
            action is { NativeAction: null, Effect: BattleActionEffect.Heal or BattleActionEffect.FullHeal };
    }

    private bool CanRepeatStrategicRecovery(BattleCombatant actor, BattleActionDefinition action, BattleTargetRequest request)
    {
        if (StrategicUse(actor.Id, action.Ability, action.Id, drawCast: false) is not { } use || IsStrategicUsePending(use))
        {
            return false;
        }
        bool revive = IsNativeRevive(action);
        bool hasRecipient = false;
        foreach (BattleCombatant recipient in ResolveBattleTargets(request, sampleRandom: false))
        {
            if (!recipient.IsPlayer || action.NativeAction is { } native && NativeActionReflects(recipient, native))
            {
                return false;
            }
            bool benefits = revive ? (ReadRemovableRecoveryStatuses(recipient.Id, action).Saved & 1) != 0 :
                recipient.IsAlive && recipient.CurrentHp < recipient.MaximumHp &&
                ForecastRecoveryMagic(actor, recipient, action) is { ExpectedDamage: > 0 };
            if (!benefits)
            {
                continue;
            }
            if (recipient.CurrentHp * 2L >= recipient.MaximumHp)
            {
                return false;
            }
            hasRecipient = true;
        }
        return hasRecipient;
    }

    private void RequireStrategicRecoveryAllowance(BattleCombatant actor, BattleActionDefinition action, BattleTargetRequest request, int casts)
    {
        if (UsesRedGiantRecoveryPolicy && IsStrategicHpRecovery(action) &&
            !CanUseStrategicResource(actor.Id, action.Ability, action.Id) &&
            (casts > 1 || !CanRepeatStrategicRecovery(actor, action, request)))
        {
            throw new InvalidOperationException("Repeating a recovery resource requires a suitable ally below half HP.");
        }
    }

    private BattleActionDefinition? ReadStrategicRedGiantMeltdown()
    {
        if (!UsesRedGiantRecoveryPolicy || strategicActionUses!.Any(use => use is { Ability: BattleAbility.Magic, ActionId: StrategicRedGiantMeltdown }) ||
            allies.Any(actor => IsStrategicUsePending(new(actor.Id, BattleAbility.Magic, StrategicRedGiantMeltdown))))
        {
            return null;
        }
        return definition.ActionDefinitions.FirstOrDefault(action => action is { Ability: BattleAbility.Magic, Id: StrategicRedGiantMeltdown, Available: true, NativeAction.AttackType: 2 } &&
            (action.NativeAction.AppliedBattleStatuses & (1u << ((int)NativeStatusId.Vit0 - 16))) != 0 && SupportsExpandedAction(action));
    }

    private BattleInput? PlanStrategicRedGiantMeltdown(BattleCombatant[] ready, BattleCombatant[] targets)
    {
        if (ReadStrategicRedGiantMeltdown() is not { } spell ||
            targets.FirstOrDefault(target => target.ModelId == 130 && !NativeActionReflects(target, spell.NativeAction!)) is not { } giant)
        {
            return null;
        }
        BattleCombatant? caster = ready.FirstOrDefault(actor => CanUseStrategicCommand(actor, BattleAbility.Magic, 2) &&
            GetAvailableMagicCasts(actor.Id, spell.Id) > 0 && IsValidSelectedActionTarget(actor, spell, giant));
        return caster is null ? null : StrategicAction(caster, giant, BattleAbility.Magic, spell.Id);
    }
}
