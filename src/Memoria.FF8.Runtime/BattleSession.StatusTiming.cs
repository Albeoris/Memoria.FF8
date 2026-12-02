namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private const uint NativeRegenMask = 0x10;
    private const uint NativeCurseMask = 0x200;
    private const int NativeRegenTimer = 4;
    private const int NativeCurseTimer = 9;

    private void InitializeTimedStatusRules(BattleCombatant actor)
    {
        if (definition.StatusTimingPolicy?.AutoRegen is { } rule && rule.Applies(actor))
        {
            actor.NativeStatus1 = (actor.NativeStatus1 & ~rule.ReplacesBattleStatusMask) | NativeRegenMask;
            actor.NativeStatusTimers[NativeRegenTimer] = rule.Duration;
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
    }

    private void ApplyActionFatigue(BattleCombatant actor, BattleActionPresentation command, BattleNativeAction action, bool physical)
    {
        if (definition.StatusTimingPolicy?.Fatigue is not { } rule || actor.NativeActorIndex is not int index || index >= NativeBattleSlots.AllyCount
            || !actor.IsPlayer || (NativeBattleStatusBits(actor) & NativeCurseMask) != 0
            || !rule.Applies(command.NativeQueuedCommand ?? action.Command, action.ActionId, physical))
        {
            return;
        }
        bool assigned = rule.AssignedGuardianForce is int gf && actor.MagicRecordId is int row
            && magicVitals is not null && (magicVitals.Records[row].Junction.GuardianForces & (1 << gf)) != 0;
        int scale = assigned ? rule.AssignedGuardianForceDurationScale!.Value : rule.DurationScale;
        byte speed = (definition.NativeStatusRules?.BattleSpeed ?? definition.NativeBattleSpeed)
            ?? throw new NotSupportedException("Fatigue requires the saved battle speed.");
        actor.NativeStatus1 |= NativeCurseMask;
        actor.NativeStatusTimers[NativeCurseTimer] = checked((short)(2 * (speed + 4) * scale));
        RefreshNativePresentationStatus(actor);
    }

    private uint ProtectTimedBattleStatuses(BattleCombatant actor, ushort savedMask, uint mask, bool preservePermanent)
    {
        BattleStatusTimingPolicy? policy = definition.StatusTimingPolicy;
        if (policy?.PreserveCurseWhenIncapacitated == true && (NativeSavedStatusBits(actor) & ~savedMask & 5) != 0)
        {
            mask &= ~NativeCurseMask;
        }
        if (preservePermanent && policy?.AutoRegen?.Applies(actor) == true)
        {
            mask &= ~NativeRegenMask;
        }
        return mask;
    }
}
