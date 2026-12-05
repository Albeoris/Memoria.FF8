namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private byte ExpandedAngeloLearned(BattleCombatant actor)
    {
        // 48FE20 LABEL83 divides by the acquired-GF count before dispatching any 240 formula.
        return actor is { IsPlayer: true, IsActive: true } && HasNativeLimitFamily(actor.Id, BattleLimitFamily.Combine) && HasAcquiredGuardianForce &&
            (definition.NativeSavedBattleFlagsKnownMask & 0x10) != 0 && !NativeAngeloDisabled()
            ? (byte)((definition.LimitProgress?.AngeloFlags ?? 0) & 15) : (byte)0;
    }

    private static bool IsExpandedAngeloAction(BattleNativeAction? action)
    {
        return action is { Command: 240, KernelSection: 9, HitCount: 1 } && (action switch
        {
            { ActionId: 11, AttackType: 1, TargetFlags: 0x59 } => true,
            { ActionId: 12, AttackType: 32, TargetFlags: 0x19 } => true,
            { ActionId: 13, AttackType: 5, TargetFlags: 0x19 } => true,
            { ActionId: 14, AttackType: 23, TargetFlags: 0x19 } => true,
            _ => false
        });
    }

    private static bool IsExpandedIndependentSupport(BattleNativeAction? action, BattleNativePlayerReaction? reaction)
    {
        return IsExpandedAutomaticGuardian(action, reaction) || IsExpandedAngeloAction(action) && reaction is
            BattleNativePlayerReaction.AngeloRush or BattleNativePlayerReaction.AngeloRecover or BattleNativePlayerReaction.AngeloReverse or BattleNativePlayerReaction.AngeloPeriodic;
    }

    private static bool IsExpandedAngeloTarget(BattleCombatant target, BattleNativeAction action)
    {
        return target.IsActive && !target.Untargetable && (action.ActionId == 11 ? !target.IsPlayer : target.IsPlayer) && target.IsAlive == (action.ActionId != 13);
    }

    private void RunExpandedAngeloReaction(BattleCombatant actor, byte stage)
    {
        if (stage == 3)
        {
            QueueExpandedAngelo(actor, actor, BattleNativePlayerReaction.AngeloReverse, 13);
            return;
        }
        if ((NativeSavedStatusBits(actor) & 5) != 0 || (NativeBattleStatusBits(actor) & 0x4009) != 0 || (actor.NativeCombatantFlags & 0x4000) != 0 ||
            actor.LastNativeHealing != 0 || actor.LastAttackerId is not string attackerId || GetActor(attackerId) is not { IsPlayer: false } attacker)
        {
            return;
        }
        byte learned = ExpandedAngeloLearned(actor);
        if ((learned & 2) != 0 && (NativeSavedStatusBits(actor) & 0x100) != 0 && NextRandomByte() <= 16)
        {
            QueueExpandedAngelo(actor, actor, BattleNativePlayerReaction.AngeloRecover, 12);
        }
        else if ((learned & 1) != 0 && NextRandomByte() <= 16)
        {
            QueueExpandedAngelo(actor, attacker, BattleNativePlayerReaction.AngeloRush, 11);
        }
    }

    private void QueueExpandedAngelo(BattleCombatant actor, BattleCombatant target, BattleNativePlayerReaction reaction, byte id)
    {
        BattleNativeAction action = FindInstalledNativeAction(240, id);
        if (!IsExpandedAngeloAction(action))
        {
            throw new NotSupportedException("The installed Angelo reaction lacks an expanded contact contract.");
        }
        if (!IsExpandedAngeloTarget(target, action))
        {
            return;
        }
        actions.Enqueue(new(actor.Id, target.Id, SelectBattleTarget(target, allowsKnockedOutAllies: id == 13), BattleAbility.EnemyAbility, id)
        {
            NativePlayerReaction = reaction,
            NativeQueuedCommand = 240,
            NativeAction = action,
            NativeSequence = NativeBattleActionGraphics.ResolvePlayerSequence(240, 0, id, definition.NativeCommandSequences)
        });
        actor.IsBusy = true;
        Log("Queued", actor.Id, target.Id, id, $"{actor.Name}: {action.Name} queued.");
    }

    private void RunExpandedPeriodicAngelo()
    {
        NativePeriodicAngeloActor[] actors = allies.Select((actor, index) => new NativePeriodicAngeloActor(index, actor.Slot?.Position ?? int.MaxValue,
            actor.IsActive && !actor.Untargetable, ExpandedAngeloLearned(actor), NativeSavedStatusBits(actor), NativeBattleStatusBits(actor))).ToArray();
        if (NativeBattleSupportPolicy.RollAngelo(actors, NextRandomByte) is { } selected)
        {
            nativeSupport = nativeSupport! with { SelectedAction = selected.ActionId };
            QueueExpandedAngelo(NativeSupportActor(), allies[selected.Target], BattleNativePlayerReaction.AngeloPeriodic, selected.ActionId);
        }
    }
}
