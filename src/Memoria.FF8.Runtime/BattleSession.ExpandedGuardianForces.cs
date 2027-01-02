using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    public bool CanSelectExpandedGuardianForce(string actorId, int guardianForceId)
    {
        BattleCombatant actor = GetActor(actorId);
        if (IsGuardianFormBlockingSummons(actorId) || GetGuardianForm(actorId) is not null || guardianForceCasts.ContainsKey(actorId) ||
            IsPlayerCommandSealed(actor, 3) || !IsGuardianForceAvailableForSummon(guardianForceId))
        {
            return false;
        }
        BattleActionDefinition action = FindAction(BattleAbility.GuardianForce, guardianForceId);
        return actor.IsPlayer && actor.EquipmentIds.Contains(guardianForceId) && action.Available &&
            (action.GuardianSummon is not { } summon || summon.CanSelectAttack(definition.LimitProgress?.AngeloFlags ?? 0, attack => IsGuardianAttackEffective(action, attack))) &&
            SupportsExpandedAction(action) && actor.GuardianForceCompatibility is { Count: >= 16 and <= NativeCharacterVitals.MaximumGuardianForceCount } bank && guardianForceId < bank.Count && definition.NativeBattleSpeed is not null &&
            CanNativeBattleActorAct(actor) && (actor.NativeStatus0 & 0x35) == 0 && (actor.NativeStatus1 & 0x14000) == 0;
    }

    private bool IsGuardianForceChargeDispatchable(BattleGuardianForceCast cast)
    {
        BattleCombatant actor = byId[cast.ActorId];
        return (actor.NativeCombatantFlags & 0x400) == 0 &&
            ((actor.NativeStatus1 & 0x80000000) == 0 || cast.RemainingTicks == 0 && !HasGuardianFormInScene);
    }

    private void DispatchExpandedGuardianForceCharges()
    {
        foreach (BattleGuardianForceCast cast in guardianForceCasts.Values.ToArray())
        {
            if (!IsGuardianForceChargeDispatchable(cast))
            {
                continue;
            }
            BattleCombatant actor = GetActor(cast.ActorId);
            bool summoning = (actor.NativeStatus1 & 0x80000000) != 0;
            BattleActionDefinition action = FindAction(BattleAbility.GuardianForce, cast.Command.ActionId);
            if (summoning && cast.Command.GuardianFormInvocation is not null)
            {
                if (ActiveAction is null && !ExpandedTimedLimitOwnsInput && actions.Count == 0)
                {
                    BattlePresentationProcess process = Presentation ?? throw new InvalidOperationException("A completed GF form charge requires its battle presentation process.");
                    BeginExpandedHostedGuardianFormEntry(process, actor, cast);
                    return;
                }
                continue;
            }
            BattleCombatant[] candidates = summoning ? ExpandedGuardianForceTargetGroup(action) : [];
            if (summoning && candidates.Length != 0)
            {
                BattleCombatant target = candidates.FirstOrDefault(candidate => candidate.Id == cast.Command.TargetId) ?? candidates[0];
                actions.Enqueue(cast.Command with { TargetId = target.Id });
                Log("GuardianForceReady", actor.Id, target.Id, cast.Command.ActionId, "GF charge completed.");
            }
            else
            {
                CancelGuardianForceCharge(actor, cast);
            }
            ReleaseGuardianForceCharge(actor);
        }
    }

    private BattleCombatant[] ExpandedGuardianForceTargetGroup(BattleActionDefinition action)
    {
        byte flags = action.NativeAction!.TargetFlags!.Value;
        IReadOnlyList<BattleCombatant> candidates = Roster((flags & 0x40) == 0 ? BattleSide.Allies : BattleSide.Enemies);
        return candidates.Where(candidate => candidate.IsActive && !candidate.Untargetable && HasValidTargetLifeState(action, candidate)).ToArray();
    }

    private bool IsGuardianAttackEffective(BattleActionDefinition owner, BattleNativeAction attack)
    {
        if (attack.SummonEffect?.Kind != GuardianEffectKind.Howl)
        {
            return !IsUnavailableInvincibilityFinisher(attack);
        }
        BattleActionDefinition action = GuardianEffectRules.Project(owner, attack);
        foreach (BattleCombatant target in ExpandedGuardianForceTargetGroup(action))
        {
            if (attack.AttackType == 3)
            {
                if (ReadRemovableRecoveryStatuses(target.Id, action) != default)
                {
                    return true;
                }
                continue;
            }
            uint statuses = NativeBattleStatusBits(target);
            if ((statuses & attack.Statuses1) == 0 && !NativeMagicContactBlocked(attack, NativeSavedStatusBits(target), statuses) &&
                !BlocksAuthoredStatus(target, statuses, attack.Statuses1, battle: true) && !BlocksAngelWingStatus(target, attack.Statuses1, battle: true))
            {
                return true;
            }
        }
        return false;
    }

    private BattleActionPresentation? SelectGuardianAttackTargets(BattleCombatant actor, BattleActionPresentation command, BattleActionDefinition action)
    {
        BattleNativeAction native = action.NativeAction!;
        BattleCombatant[] candidates = ExpandedGuardianForceTargetGroup(action);
        if (RestrictsInvincibilityRecipients && GrantsInvincibility(native))
        {
            candidates = candidates.Where(target => CanReceiveInvincibility(target, native)).ToArray();
        }
        if (candidates.Length == 0)
        {
            return null;
        }
        byte flags = native.TargetFlags!.Value;
        BattleCombatant target = GuardianEffectRules.ChoosesRandomTarget(native)
            ? candidates[NextRandomByte() % candidates.Length]
            : candidates.FirstOrDefault(candidate => candidate.Id == command.TargetId) ?? candidates[0];
        BattleTargetRequest request = CreatePlayerTargetRequest(actor, target, flags);
        if (RestrictsInvincibilityRecipients && GrantsInvincibility(native) && request.Selection is BattleTargetSelection.SideGroup)
        {
            request = new(new BattleTargetSelection.Explicit(candidates.Select(TargetActorReference).ToImmutableArray()), request.Eligibility, request.AllowsKnockedOutAllies, request.Replacement);
        }
        return command with { TargetId = target.Id, TargetRequest = request };
    }

    private bool StageFollowingGuardianAttack(BattleActionPresentation command, ref int next)
    {
        if (command.Ability != BattleAbility.GuardianForce || FindAction(command.Ability, command.ActionId).GuardianSummon is not { } summon)
        {
            return false;
        }
        BattleCombatant actor = GetActor(command.ActorId);
        while (summon.CanContinue(next) && actor.IsAlive && enemies.Any(IsNativeBattleCapable))
        {
            int start = expandedOperationCursor.Operations.Length;
            CommitExpandedActionAtIndex(command, next, out next);
            if (expandedOperationCursor.Operations.Length > start)
            {
                return true;
            }
        }
        return false;
    }

    private void ValidateExpandedGuardianForceCharge(BattleCombatant actor, BattleGuardianForceCast cast)
    {
        BattleAttackCommand command = cast.Command;
        BattleActionDefinition action = FindAction(BattleAbility.GuardianForce, command.ActionId);
        if (!actor.IsPlayer || !actor.Abilities.Contains(BattleAbility.GuardianForce) || actor.GuardianForceCompatibility is not { Count: >= 16 and <= NativeCharacterVitals.MaximumGuardianForceCount } bank || command.ActionId >= bank.Count ||
            definition.NativeBattleSpeed is null || !SupportsExpandedAction(action) || !byId.ContainsKey(command.TargetId) ||
            command.NativeQueuedCommand != 254 ||
            guardianForceCasts.Values.Count(other => other.Command.ActionId == command.ActionId) != 1)
        {
            throw new InvalidDataException("Saved expanded GF charge lacks its logical caster, target or original GF action.");
        }
    }
}
