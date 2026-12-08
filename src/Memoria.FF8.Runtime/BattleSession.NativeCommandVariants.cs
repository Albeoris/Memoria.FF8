namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private Func<BattleModelOwner, byte, bool>? readHostedWeaponSequence;

    private NativeBattleCommandVariant? FindNativeCommandVariant(byte command, ushort actionId, NativeBattleCommandVariantKind kind)
    {
        return definition.NativeCommandVariants?.FirstOrDefault(candidate => candidate.Command == command && candidate.ActionId == actionId && candidate.Kind == kind);
    }

    private NativeBattleCommandVariant? FindNativeWeaponVariant(BattleActionPresentation command, BattleNativeAction native)
    {
        return FindNativeCommandVariant(command.NativeQueuedCommand ?? native.Command, command.NativeAction?.ActionId ?? native.ActionId, NativeBattleCommandVariantKind.WeaponAttack);
    }

    private bool UsesNativeWeaponVariant(byte command)
    {
        return definition.NativeCommandVariants?.Any(candidate => candidate.Kind == NativeBattleCommandVariantKind.WeaponAttack && candidate.Command == command) == true;
    }

    private bool IsNativeWeaponCommand(byte command) => command is 1 or 12 or 28 || UsesNativeWeaponVariant(command);

    public string? NativeRepeatedAttackName(string actorId)
    {
        BattleCombatant actor = GetActor(actorId);
        return FindNativeRepeatedAttack(actor, 1, 0)?.Ability.Name;
    }

    private (NativeBattleCommandVariant Rule, NativeGuardianForceAbilityExtension Ability)? FindNativeRepeatedAttack(BattleCombatant actor, byte command, ushort actionId)
    {
        if (actor is not { IsPlayer: true, NativeActorIndex: >= 0 and < 3, GuardianFormVitals: null, MagicRecordId: int row } ||
            magicVitals is null || magicVitals.Definitions.AbilityExtensions.IsDefaultOrEmpty || FindNativeCommandVariant(command, actionId, NativeBattleCommandVariantKind.RepeatedWeaponAttack) is not { Sequence: byte sequence } rule ||
            magicVitals.Definitions.AbilityExtensions.FirstOrDefault(entry => entry.Kind == NativeGuardianForceAbilityKind.Character && entry.Id == rule.RequiredAbility) is not { } ability)
        {
            return null;
        }
        uint equipped = magicVitals.Records[row].Junction.Abilities;
        if (!Enumerable.Range(0, 4).Any(index => (byte)(equipped >> (8 * index)) == ability.Ability))
        {
            return null;
        }
        BattleModelOwner owner = CreatePresentationModelOwner(actor);
        bool hasSequence = expandedPresentationProcess?.HasStandingWeaponSequence(owner, sequence) ?? readHostedWeaponSequence?.Invoke(owner, sequence) ?? false;
        return hasSequence ? (rule, ability) : null;
    }

    private bool IsRepeatedWeaponAttackHeader(NativeBattleActionHeaderPreparation header)
    {
        return FindNativeCommandVariant(header.Command, header.Action, NativeBattleCommandVariantKind.RepeatedWeaponAttack)?.Sequence == header.Sequence;
    }
}
