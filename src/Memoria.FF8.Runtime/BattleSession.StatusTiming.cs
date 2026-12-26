namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private const uint NativeRegenMask = 0x10;
    private const uint NativeCurseMask = 0x200;
    private bool UsesDoubleStatusAlias => definition.StatusTimingPolicy?.DoubleStatus is not null;

    private uint ProjectDoubleStatus(uint statuses)
    {
        return UsesDoubleStatusAlias ? BattleDoubleStatusRule.Project(statuses) : statuses;
    }

    private bool BlocksAuthoredStatus(BattleCombatant recipient, uint current, uint incoming, bool battle)
    {
        BattleStatusTimingPolicy? policy = definition.StatusTimingPolicy;
        if (BlocksGuardianStatus(recipient, incoming, battle) || policy?.StatusProtection?.Blocks(current, incoming, battle) == true)
        {
            return true;
        }
        if (battle && policy is { EnemyStatusProtections.IsDefaultOrEmpty: false })
        {
            foreach (BattleEnemyStatusProtectionRule rule in policy.EnemyStatusProtections)
            {
                if (rule.Blocks(recipient, incoming))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private bool BlocksAuthoredStatus(BattleCombatant recipient, uint current, NativeStatusId incoming)
    {
        int bit = (int)incoming;
        return BlocksAuthoredStatus(recipient, current, 1u << (bit < 16 ? bit : bit - 16), bit >= 16);
    }

    private const int NativeRegenTimer = 4;
    private const int NativeCurseTimer = 9;

    private bool BlocksGuardianStatus(BattleCombatant actor, uint mask, bool battle)
    {
        return GuardianBattleRules.BlocksStatus(definition.ChronoGuard, definition.DeathGuard, (NativeSavedStatusBits(actor) & 0x40) != 0, mask, battle);
    }

    private void ApplyGuardianStatusProtection(BattleCombatant actor)
    {
        if (definition.ChronoGuard)
        {
            actor.NativeStatus1 &= ~0xEu;
        }
        if (BlocksGuardianStatus(actor, 0x400, battle: true))
        {
            actor.NativeStatus1 &= ~0x400u;
        }
    }

    private short? AutoRegenDuration(BattleCombatant actor)
    {
        if (definition.StatusTimingPolicy?.AutoRegen is { } rule && rule.Applies(actor))
        {
            return rule.Duration;
        }
        return actor.AutoRegen ? NativeTimedStatusDuration(actor, NativeRegenTimer) : null;
    }

    private void InitializeTimedStatusRules(BattleCombatant actor)
    {
        ApplyGuardianStatusProtection(actor);
        if (definition.StatusTimingPolicy?.AutoRegen is { } rule && rule.Applies(actor))
        {
            actor.NativeStatus1 &= ~rule.ReplacesBattleStatusMask;
        }
        if (AutoRegenDuration(actor) is short duration)
        {
            actor.NativeStatus1 |= NativeRegenMask;
            actor.NativeStatusTimers[NativeRegenTimer] = duration;
        }
        if (definition.StatusTimingPolicy?.AutoStatuses is { IsDefaultOrEmpty: false } statuses)
        {
            foreach (BattleAutoStatusRule entry in statuses)
            {
                if (entry.Applies(actor))
                {
                    actor.NativeStatus1 |= entry.BattleStatusMask;
                }
            }
        }
        if (definition.StatusTimingPolicy?.AutoBerserk?.Applies(actor) == true)
        {
            actor.NativeStatus0 |= BattleCombatant.AutoBerserkMarker;
        }
        if (definition.StatusTimingPolicy?.DoubleStatus?.AppliesAutomatically(actor) == true)
        {
            actor.NativeStatus1 |= BattleDoubleStatusRule.Alias;
            actor.NativeStatusTimers[11] = -1111;
        }
    }

    private void ApplyActionFatigue(BattleCombatant actor, BattleActionPresentation command, BattleNativeAction action, bool physical)
    {
        if (definition.StatusTimingPolicy?.Fatigue is not { } rule || actor.NativeActorIndex is not int index || index >= NativeBattleSlots.AllyCount || !actor.IsPlayer)
        {
            return;
        }
        // The trigger callback publishes its resolved strike command instead of the queued Limit header.
        byte commandId = action.Command is 243 or 248 or 251 or 253 ? action.Command : command.NativeQueuedCommand ?? action.Command;
        if (!rule.Commands.Contains(commandId))
        {
            return;
        }
        bool cursed = (NativeBattleStatusBits(actor) & NativeCurseMask) != 0;
        if (rule.ExemptionClearsCurse(commandId, action.ActionId, physical) is bool clear)
        {
            if (clear && cursed)
            {
                actor.NativeStatus1 &= ~NativeCurseMask;
                RefreshNativePresentationStatus(actor);
            }
            return;
        }
        if (cursed)
        {
            return;
        }
        bool assigned = rule.AssignedGuardianForce is int gf && GuardianForceIsAssignedToActor(actor, gf);
        int scale = assigned ? rule.AssignedGuardianForceDurationScale!.Value : rule.DurationScale;
        byte speed = (definition.NativeStatusRules?.BattleSpeed ?? definition.NativeBattleSpeed)
            ?? throw new NotSupportedException("Fatigue requires the saved battle speed.");
        actor.NativeStatus1 |= NativeCurseMask;
        actor.NativeStatusTimers[NativeCurseTimer] = checked((short)(2 * (speed + 4) * scale));
        RefreshNativePresentationStatus(actor);
    }

    private byte ResolveNativeStatusChance(BattleCombatant actor, BattleNativeAction action)
    {
        return definition.StatusTimingPolicy?.GuardianStatusChance is { } rule && GuardianForceIsAssignedToActor(actor, rule.GuardianForce)
            ? rule.Apply(action) : action.StatusAttack;
    }

    private void SetNativeReflectionReactionHold(BattleCombatant actor, bool held)
    {
        if (!definition.Tuning.UseExpandedEnemyTypes)
        {
            actor.NativeCombatantFlags = held ? actor.NativeCombatantFlags | 0x4000u : actor.NativeCombatantFlags & ~0x4000u;
        }
    }

    private bool GuardianForceIsAssignedToActor(BattleCombatant actor, int guardianForce)
    {
        return actor.IsPlayer && actor.NativeActorIndex is >= 0 and < NativeBattleSlots.AllyCount && actor.MagicRecordId is int row && magicVitals is not null &&
            (magicVitals.Records[row].Junction.GuardianForces & (1 << guardianForce)) != 0;
    }

    private uint ProtectTimedBattleStatuses(BattleCombatant actor, ushort savedMask, uint mask, bool preservePermanent)
    {
        BattleStatusTimingPolicy? policy = definition.StatusTimingPolicy;
        if (policy?.PreserveCurseWhenIncapacitated == true && (NativeSavedStatusBits(actor) & ~savedMask & 5) != 0)
        {
            mask &= ~NativeCurseMask;
        }
        if (preservePermanent && (actor.AutoRegen || policy?.AutoRegen?.Applies(actor) == true))
        {
            mask &= ~NativeRegenMask;
        }
        return mask;
    }
}
