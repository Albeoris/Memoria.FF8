namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    public bool CanChoosePlayerCommand(string actorId)
    {
        BattleCombatant actor = GetActor(actorId);
        if (Outcome != BattleOutcome.Active || HasPendingExpandedTerminal || !NativeEntryReady || !actor.IsPlayer ||
            GetGuardianForm(actorId) is { } form && (form.Phase != BattleGuardianFormPhase.Active || form.RemainingTicks == 0))
        {
            return false;
        }
        return !ExpandedTimedLimitOwnsInput && !RequiresNativeCompelledCommand(actor) && IsReadyForPlayerCommand(actor);
    }

    private bool IsReadyForPlayerCommand(BattleCombatant actor)
    {
        if (!CanNativeBattleActorAct(actor) || actor.Atb != AtbMaximum)
        {
            return false;
        }
        if (!actor.IsBusy)
        {
            return true;
        }
        // Participant callbacks and automatic reactions preserve the player's unspent gauge and command ownership.
        // Scheduling still treats these as busy work; an actual selected command remains exclusive.
        if (nativeTimedAction?.Command.ActorId == actor.Id || guardianForceCasts.ContainsKey(actor.Id) ||
            nativeShotProcesses.ContainsKey(actor.Id) || nativeDuelProcesses.ContainsKey(actor.Id) || nativeRenzokukenProcesses.ContainsKey(actor.Id) ||
            HasExpandedHostedGuardianFormEntry && GetGuardianForm(actor.Id) is { Phase: BattleGuardianFormPhase.Entering })
        {
            return false;
        }
        bool automaticWork = false;
        if (ActiveAction is { } active && active.ActorId == actor.Id)
        {
            if (active.ExpandedAiCallback is null && active.NativePlayerReaction is null)
            {
                return false;
            }
            automaticWork = true;
        }
        foreach (BattleAttackCommand command in actions)
        {
            if (command.ActorId != actor.Id)
            {
                continue;
            }
            if (command.ExpandedAiCallback is null && command.NativePlayerReaction is null)
            {
                return false;
            }
            automaticWork = true;
        }
        return automaticWork;
    }

    public bool IsCommandReady(string actorId) => IsReadyForCommand(GetActor(actorId));

    private bool IsReadyForCommand(BattleCombatant actor) => actor.IsPlayer ? IsReadyForPlayerCommand(actor) : actor.IsReady;

    public IReadOnlyList<BattleCombatant> ReadyPlayerCommandOrder => allies.Where(actor => CanChoosePlayerCommand(actor.Id)).ToArray();

    public BattleCombatant? FindReadyPlayerCommandActor(string? preferredActorId)
    {
        if (preferredActorId is not null && byId.TryGetValue(preferredActorId, out BattleCombatant? preferred) && CanChoosePlayerCommand(preferred.Id))
        {
            return preferred;
        }
        foreach (BattleCombatant actor in allies)
        {
            if (CanChoosePlayerCommand(actor.Id))
            {
                return actor;
            }
        }
        return null;
    }

    public void SelectPlayerCommandActor(string actorId)
    {
        if (PendingSlotsDeal is not null)
        {
            return;
        }
        if (!CanChoosePlayerCommand(actorId))
        {
            throw new InvalidOperationException("Player command selection requires an actually registered ready actor.");
        }
        if (GetActor(actorId).NativeLimit is not null)
        {
            RefreshNativeLimit(actorId);
        }
    }
}
