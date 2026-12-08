namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private bool OwnsDevourLimit(BattleCombatant actor)
    {
        return definition.DevourRules is not null && actor.IsPlayer && actor.ModelId == 3 &&
            AssignedNativeLimitFamilies(actor).Any(entry => entry.Family == BattleLimitFamily.BlueMagic);
    }

    private static bool IsDevourCommand(BattleNativeAction action)
    {
        return action is { Command: 7, DispatchCommand: 7, KernelSection: 10, AttackType: 19, HitCount: 1, CrisisLevel: null, PresentationOnly: false, TargetFlags: byte flags } && (flags & 0x73) == 0x50;
    }

    private BattleNativeAction? FindDevourLimitAction(BattleCombatant actor)
    {
        return OwnsDevourLimit(actor) ? definition.NativeActions.SingleOrDefault(IsDevourCommand) : null;
    }

    public BattleActionDefinition? GetDevourLimitChoice(string actorId)
    {
        BattleCombatant actor = GetActor(actorId);
        if (actor.NativeLimit?.Command != 15 || FindDevourLimitAction(actor) is not { } native)
        {
            return null;
        }
        return CreateNativePlayerActionChoice(BattleAbility.LimitBreak, native, native.TargetFlags!.Value, native.Name) with
        {
            Available = SupportsExpandedOrdinaryCommand(actor, native)
        };
    }

    private void ValidateDevourCrisis(BattleNativeAction? action, byte? crisis)
    {
        if (crisis is > 4 || crisis is not null && (definition.DevourRules?.Chance is null || action?.AttackType != 19))
        {
            throw new InvalidDataException("A saved Devour crisis byte requires its installed chance rule and native action.");
        }
    }
}
