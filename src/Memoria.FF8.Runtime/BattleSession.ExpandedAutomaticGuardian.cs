namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private static bool IsExpandedAutomaticGuardian(BattleNativeAction? action, BattleNativePlayerReaction? reaction)
    {
        return reaction == BattleNativePlayerReaction.AutomaticGuardian && IsExpandedAutomaticGuardianAction(action);
    }

    private static bool IsExpandedAutomaticGuardianAction(BattleNativeAction? action)
    {
        return action is { Command: 245, KernelSection: 9, ActionId: 0 or 1 or 7 or 8 or 9 or 10, AttackType: 11 or 35, HitCount: 1, TargetFlags: byte flags } &&
            (flags & 0x72) == 0x40;
    }

    private bool PhoenixRecoveryUnlocked()
    {
        const byte phoenixUnlocked = 4;
        return (definition.NativeSavedBattleFlagsKnownMask & phoenixUnlocked) != 0 && (CurrentNativeSavedBattleFlags() & phoenixUnlocked) != 0;
    }

    private bool TryQueueExpandedPhoenixRecovery()
    {
        if (TryQueueStrategicPhoenixRecovery())
        {
            return true;
        }
        // 486450 reaches 483270 after the death callbacks, with a KO party row and a capable enemy.
        // NG-005: Original483270 excludes encounter317.
        if (definition.EncounterId == 317 || !PhoenixRecoveryUnlocked() || IsGuardianSummonOccupied ||
            !allies.Any(actor => actor.IsActive && actor.Slot.HasValue && (NativeSavedStatusBits(actor) & 5) == 1) ||
            !ExpandedAutomaticGuardianTargets().Any(IsNativeBattleCapable) || NextRandomByte() > 64)
        {
            return false;
        }
        QueueExpandedAutomaticGuardian(1);
        return true;
    }

    private bool TryQueueStrategicPhoenixRecovery()
    {
        if (!IsStrategicPartyWipe() || !ExpandedAutomaticGuardianTargets().Any(IsNativeBattleCapable))
        {
            return false;
        }
        strategicActionUses ??= [];
        BattleCombatant actor = NativeSupportActor();
        if (!CanUseStrategicResource(actor.Id, BattleAbility.GuardianForce, StrategicPhoenixGuardian))
        {
            return IsGuardianSummonOccupied;
        }
        if (!IsGuardianSummonOccupied)
        {
            QueueExpandedAutomaticGuardian(1, strategicPhoenix: true);
        }
        return true;
    }

    private bool IsStrategicPartyWipe()
    {
        if (!definition.StrategicPhoenixRecovery)
        {
            return false;
        }
        BattleCombatant[] party = allies.Where(actor => actor.IsActive && actor.Slot.HasValue).ToArray();
        return party.Length != 0 && party.All(actor => (NativeSavedStatusBits(actor) & 5) == 1);
    }

    private void AwardStrategicPhoenixGrowth()
    {
        foreach (BattleCombatant actor in allies.Where(actor => actor.IsActive && actor.Slot.HasValue))
        {
            BattleNativeCharacterGrowth growth = actor.NativeGrowth ?? throw new InvalidDataException("Strategic Phoenix recovery requires saved character growth for every party member.");
            actor.NativeGrowth = growth.Add("phoenix-recovery", 1, [1, 1, 1, 1, 1, 1], definition.Tuning.LevelBasedStatBonuses);
        }
    }

    private BattleCombatant[] ExpandedAutomaticGuardianTargets()
    {
        return enemies.Where(actor => actor.IsActive && actor.IsAlive && !actor.Untargetable).ToArray();
    }

    private void QueueExpandedAutomaticGuardian(byte id, bool strategicPhoenix = false)
    {
        BattleNativeAction action = FindInstalledNativeAction(245, id);
        if (!IsExpandedAutomaticGuardianAction(action))
        {
            throw new NotSupportedException("The automatic guardian lacks an expanded contact contract.");
        }
        BattleCombatant[] targets = ExpandedAutomaticGuardianTargets();
        if (targets.Length == 0)
        {
            return;
        }
        BattleCombatant actor = NativeSupportActor();
        BattleTargetRequest request = new(new BattleTargetSelection.SideGroup(BattleTargetSide.Enemies), BattleTargetEligibility.Living, false, BattleTargetReplacement.None);
        actions.Enqueue(new(actor.Id, targets[0].Id, request, BattleAbility.EnemyAbility, id)
        {
            StrategicPhoenix = strategicPhoenix,
            NativePlayerReaction = BattleNativePlayerReaction.AutomaticGuardian,
            NativeQueuedCommand = 245,
            NativeAction = action,
            NativeSequence = NativeBattleActionGraphics.ResolvePlayerSequence(245, 0, id, definition.NativeCommandSequences)
        });
        actor.IsBusy = true;
        Log("Queued", actor.Id, targets[0].Id, id, $"{actor.Name}: {action.Name} queued.");
    }
}
