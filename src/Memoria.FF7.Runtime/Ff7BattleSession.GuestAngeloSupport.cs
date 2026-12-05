namespace Memoria.FF7.Runtime;

public interface IFf7BattleGuestAngeloSupport
{
    Ff7BattleGuestReaction? SelectAngeloSupport(bool knockedOut, bool criticalHp, ushort savedStatuses, uint battleStatuses);
}

public sealed partial class Ff7BattleSession
{
    private bool HasQueuedAngeloReverse => state.Queue.Slots.Any(entry => entry?.Command.GuestReaction == Ff7BattleGuestReaction.AngeloReverse);

    private void QueueGuestAngeloSupport(Ff7BattleQueuedCommand command, Ff7BattleActorState previous, Ff7BattleDamageAction action, Ff7BattleActionReceipt result, bool firstHit)
    {
        int slot = previous.Actor.Slot;
        if (command.ActorSlot < 4 || previous.Actor.HitPoints == 0 ||
            GetGuestAttack(slot) is not IFf7BattleGuestAngeloSupport support)
        {
            return;
        }
        Ff7BattleAiActor actor = Actor(slot).Actor;
        bool knockedOut = actor.HitPoints == 0;
        if (!knockedOut && (!firstHit || result.Damage.Damage <= 0 || action.TargetsMagicPoints || !CanAct(Actor(slot))))
        {
            return;
        }
        bool criticalHp = actor.HitPoints < actor.MaxHitPoints >> 2;
        if (support.SelectAngeloSupport(knockedOut, criticalHp, GetOriginSavedStatuses(slot), GetOriginBattleStatuses(slot)) is not { } reaction)
        {
            return;
        }
        ushort ability = reaction switch
        {
            Ff7BattleGuestReaction.AngeloRush => 0xF00B,
            Ff7BattleGuestReaction.AngeloRecover => 0xF00C,
            Ff7BattleGuestReaction.AngeloReverse => 0xF00D,
            _ => throw new InvalidDataException("The guest returned an invalid Angelo reaction.")
        };
        int targetSlot = reaction == Ff7BattleGuestReaction.AngeloRush ? command.ActorSlot : slot;
        if (reaction == Ff7BattleGuestReaction.AngeloRush && !IsAlive(Actor(targetSlot)))
        {
            return;
        }
        Ff7BattleQueuedCommand actionCommand = new(1, slot, (byte)Ff7BattleCommand.Magic, ability, (ushort)(1 << targetSlot)) { GuestAttack = true, GuestAbility = ability, GuestReaction = reaction };
        state = state with { Queue = Ff7BattleCommandQueue.Enqueue(state.Queue, actionCommand) };
    }

    private bool CanDispatchAngeloWhileKnockedOut(Ff7BattleQueuedCommand command)
    {
        return command.GuestReaction == Ff7BattleGuestReaction.AngeloReverse && GetGuestAttack(command.ActorSlot) is IFf7BattleGuestAngeloSupport &&
            Actor(command.ActorSlot).Actor.HitPoints == 0;
    }
}
