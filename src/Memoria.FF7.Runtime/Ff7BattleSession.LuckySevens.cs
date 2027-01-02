namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private const byte LuckySevensLimit = 64;
    private const int LuckySevensMessageFrames = 47;

    // The party shares one quota. Enqueue at most one waiting attack per member so
    // the current HP, available targets and counter order are observed between hits.
    private void QueueLuckySevens()
    {
        if (state.LuckySevensStrikes >= LuckySevensLimit)
        {
            return;
        }
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            int slot = actor.Actor.Slot;
            if (slot >= 3)
            {
                break;
            }
            if (actor.Actor.HitPoints != Ff7NativeBattleDamage.LuckySevensHitPoints || actor.RemovedFromParty || ResidentPlayerStats(slot) is null || HasQueuedLuckyStrike(slot) || !HasLivingEnemy())
            {
                continue;
            }
            Ff7BattleQueuedCommand command = new(1, slot, (byte)Ff7BattleCommand.Attack, 0, 0) { LuckySevens = true };
            state = state with
            {
                Queue = Ff7BattleCommandQueue.Enqueue(state.Queue, command),
                LuckySevensStrikes = (byte)(state.LuckySevensStrikes + 1)
            };
            if (state.LuckySevensStrikes == LuckySevensLimit)
            {
                break;
            }
        }
    }

    private bool HasQueuedLuckyStrike(int slot)
    {
        foreach (Ff7BattleQueueEntry? entry in state.Queue.Slots)
        {
            if (entry?.Command is { LuckySevens: true } command && command.ActorSlot == slot)
            {
                return true;
            }
        }
        return false;
    }

    private static void ValidateLuckySevens(Ff7BattleSnapshot snapshot)
    {
        if (snapshot.LuckySevensStrikes > LuckySevensLimit || snapshot.LuckySevensMessageUntil < 0 || snapshot.LuckySevensMessageUntil - snapshot.Tick > LuckySevensMessageFrames * LogicUpdatesPerPresentation)
        {
            throw new InvalidDataException("Invalid Lucky Sevens counter or presentation interval.");
        }
        int pending = 0;
        int owners = 0;
        foreach (Ff7BattleQueueEntry? entry in snapshot.Queue.Slots)
        {
            if (entry?.Command is not { LuckySevens: true } command)
            {
                continue;
            }
            int bit = 1 << command.ActorSlot;
            pending++;
            if ((owners & bit) != 0 || pending > snapshot.LuckySevensStrikes)
            {
                throw new InvalidDataException("A Lucky Sevens attack must own a distinct pending slot and a reserved strike.");
            }
            owners |= bit;
        }
        if (snapshot.Action?.Command is { LuckySevens: true } && pending >= snapshot.LuckySevensStrikes)
        {
            throw new InvalidDataException("A running Lucky Sevens strike requires its own reservation.");
        }
    }
}
