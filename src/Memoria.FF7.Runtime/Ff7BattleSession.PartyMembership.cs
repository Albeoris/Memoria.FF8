namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    // Physical slots stay stable for models, guest ownership and field return.
    // The battle AI and rewards see only members still present at the relevant callback.
    private Ff7BattleAiActor[] ActiveAiActors()
    {
        int count = state.Actors.Length;
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            if (actor.RemovedFromParty)
            {
                count--;
            }
        }
        Ff7BattleAiActor[] actors = new Ff7BattleAiActor[count];
        int index = 0;
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            if (!actor.RemovedFromParty)
            {
                actors[index++] = actor.Actor;
            }
        }
        return actors;
    }

    private void ApplyPendingPartyRemoval()
    {
        byte pending = state.PendingPartyRemoval;
        state = state with { PendingPartyRemoval = 0 };
        for (int slot = 0; slot < 3; slot++)
        {
            if ((pending & (1 << slot)) != 0)
            {
                RemovePartyMember(slot);
            }
        }
    }

    private void RemovePartyMember(int slot)
    {
        if ((uint)slot >= 3)
        {
            throw new ArgumentOutOfRangeException(nameof(slot));
        }
        Ff7BattleActorState member = Actor(slot);
        if (member.RemovedFromParty)
        {
            return;
        }
        if (GetGuestAttack(slot) is IFf7BattleGuestProcess { ProcessActive: true } process)
        {
            process.CancelProcess();
        }
        CancelGuestMagicSequence(slot);
        state = state with
        {
            Queue = Ff7BattleCommandQueue.CancelActor(state.Queue, slot),
            BeatRush = state.BeatRush?.Slot == slot ? null : state.BeatRush,
            CaitSlots = state.CaitSlots.Owner == slot ? default : state.CaitSlots
        };
        // This is a membership change, not a KO. Do not run damage or status callbacks.
        bool restoreModel = member.VincentForm.HasValue;
        if (member.VincentForm is { } form)
        {
            member = form.Restore(member);
        }
        state.Actors[ActorIndex(slot)] = member with
        {
            Actor = member.Actor with { Conditions = 0, Statuses = 0 },
            RemovedFromParty = true,
            Gauge = 0,
            AwaitingTurn = false,
            Defending = false,
            Timers = default,
            ReflectionCount = null,
            ParameterStatus = null,
            CaitTransform = null
        };
        ReleaseInvalidManipulations();
        if (state.ActorModels.Length != 0)
        {
            if (!HasRemovalPresentation(slot))
            {
                SetActorModelVisibility(slot, false);
            }
            if (restoreModel)
            {
                RestoreVincentModel(slot);
            }
        }
        RefreshNativeAiMasks();
    }

    private bool HasRemovalPresentation(int slot)
    {
        return state.Action is { Applied: true, Animation: >= 0 } action && (action.Command.TargetMask & 1 << slot) != 0 &&
            state.Sounds?.PreparedImpacts.Any(impact => impact.Target == slot && impact.Source == action.Command.ActorSlot) == true;
    }

    private void FinishPartyRemovalPresentation(ushort targets)
    {
        if (state.ActorModels.Length == 0 || (targets & 7) == 0)
        {
            return;
        }
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            if (actor.RemovedFromParty && (targets & 1 << actor.Actor.Slot) != 0)
            {
                SetActorModelVisibility(actor.Actor.Slot, false);
            }
        }
    }

    public static Ff7BattleActorState SettledActor(Ff7BattleSnapshot snapshot, Ff7BattleActorState actor)
    {
        // The origin save must receive KO and HP from the same post-battle projection.
        // Departure clears battle statuses even when a guest already had zero HP.
        if (TrySplitTransform(snapshot, actor, out Ff7BattleAiActor native))
        {
            return actor with { Actor = native };
        }
        if (actor.RemovedFromParty && native.HitPoints == 0)
        {
            return actor with { Actor = native with { Statuses = Ff7NativeBattleActionResolver.Death } };
        }
        return actor;
    }

    private static void ValidatePartyMembership(Ff7BattleSnapshot snapshot)
    {
        int activeParty = 0;
        foreach (Ff7BattleActorState member in snapshot.Actors)
        {
            int slot = member.Actor.Slot;
            if (member.RemovedFromParty)
            {
                if (slot >= 3 || member.AwaitingTurn || member.Gauge != 0 || member.Actor.Statuses != 0 || member.Actor.Conditions != 0 ||
                    snapshot.Queue.Slots.Any(entry => entry?.Command.ActorSlot == slot) || snapshot.Queue.Ready.Any(command => command?.ActorSlot == slot))
                {
                    throw new InvalidDataException("A removed party member cannot own an active actor or queued turn.");
                }
            }
            else if (slot < 3)
            {
                activeParty |= 1 << slot;
            }
        }
        if ((snapshot.PendingPartyRemoval & ~activeParty) != 0)
        {
            throw new InvalidDataException("A pending removal must identify an active party member.");
        }
    }
}
