namespace Memoria.FF7.Runtime;

public enum Ff7BattleGuestReaction
{
    Counter,
    AutoPotion,
    AngeloRush,
    AngeloRecover,
    AngeloReverse
}

public interface IFf7BattleGuestContactReactions
{
    bool CanCounter(ushort savedStatuses, uint battleStatuses, bool physical);
    ushort SelectAutoPotion(ushort savedStatuses, uint battleStatuses, int hitPoints, int maximumHp);
}

public sealed partial class Ff7BattleSession
{
    private void QueueGuestContactReaction(Ff7BattleQueuedCommand command, Ff7BattleActorState previous, Ff7BattleDamageAction action, Ff7BattleActionReceipt result, bool firstHit, Ff7BattleGuestReaction reaction)
    {
        int slot = previous.Actor.Slot;
        if (!firstHit || command.ActorSlot < 0 || command.ActorSlot == slot || result.Damage.Missed || GetGuestAttack(slot) is not IFf7BattleGuestContactReactions reactions ||
            !CanAct(Actor(slot)) || GetGuestAttack(slot) is IFf7BattleGuestProcess { ProcessActive: true })
        {
            return;
        }
        ushort saved = GetOriginSavedStatuses(slot);
        uint battle = GetOriginBattleStatuses(slot);
        bool physical = action.NativePhysicalCategory ?? action.UsePhysicalStats;
        if (reaction == Ff7BattleGuestReaction.Counter && command.ActorSlot >= 4 && reactions.CanCounter(saved, battle, physical))
        {
            Ff7BattleQueuedCommand counter = new(1, slot, (byte)Ff7BattleCommand.Attack, 0, (ushort)(1 << command.ActorSlot)) { GuestAttack = true, GuestReaction = Ff7BattleGuestReaction.Counter };
            state = state with { Queue = Ff7BattleCommandQueue.Enqueue(state.Queue, counter) };
        }
        else if (reaction == Ff7BattleGuestReaction.AutoPotion && !action.TargetsMagicPoints && result.Target.Hp < previous.Actor.HitPoints && GetGuestAttack(slot) is IFf7BattleGuestItems { HasOriginItems: true } items)
        {
            ushort item = reactions.SelectAutoPotion(saved, battle, checked((int)result.Target.Hp), checked((int)result.Target.MaxHp));
            if (item != 0)
            {
                Ff7BattleQueuedCommand potion = new(1, slot, (byte)Ff7BattleCommand.Item, item, (ushort)(1 << slot)) { GuestAttack = true, GuestAbility = item, GuestReaction = Ff7BattleGuestReaction.AutoPotion };
                Ff7BattleCommandQueueState queue = Ff7BattleCommandQueue.Enqueue(state.Queue, potion);
                items.ReserveItem(new(RequestId, Tick, slot, slot, item) { AutoPotion = true });
                state = state with { Queue = queue };
            }
        }
    }
}
