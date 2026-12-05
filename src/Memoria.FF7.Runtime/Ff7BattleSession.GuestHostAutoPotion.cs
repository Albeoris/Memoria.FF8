namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private Ff7BattleAutoPotionItem? FindHostAutoPotion(int actorSlot, int originItem)
    {
        // Native counterparts by class: Potion, Hi-Potion, X-Potion and Elixir.
        ushort? hostItem = originItem switch
        {
            1 => 0,
            3 => 1,
            5 => 2,
            9 => 5,
            _ => null
        };
        if (hostItem is not ushort item || state.Economy?.Inventory is not { } inventory || !CanUseHostAutoPotion(actorSlot, item))
        {
            return null;
        }
        for (int index = 0; index < inventory.Length; index++)
        {
            Ff7BattleInventorySlot row = inventory[index];
            if (row.ItemId != item || row.Quantity == 0)
            {
                continue;
            }
            int reserved = state.Queue.Slots.Count(entry => entry?.Command.HostAutoPotionInventorySlot == index);
            if (row.Quantity > reserved)
            {
                return new(item, index);
            }
        }
        return null;
    }

    private bool CanUseHostAutoPotion(int actorSlot, ushort item)
    {
        Ff7BattleActorState actor = Actor(actorSlot);
        if (GetGuestAttack(actorSlot) is not IFf7BattleGuestContactReactions || !CanAct(actor) || !IsAlive(actor) ||
            Ff7OriginSavedStatusRules.IsZombie(GetOriginSavedStatuses(actorSlot)) || ReadBattleItem(item) is not { TargetFlags: 1, AdditionalEffect: byte.MaxValue } record ||
            !Ff7NativeBattleStatuses.CanUseCommand(actor.Actor.Statuses, (byte)Ff7BattleCommand.Item, item, conditions: actor.Actor.Conditions) ||
            !Ff7NativeBattleActionResolver.CanTarget(BattleContactVitals(actor), record))
        {
            return false;
        }
        byte formula = item switch
        {
            0 or 1 => 0x26,
            2 => 0x24,
            5 => 0x08,
            _ => byte.MaxValue
        };
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(record);
        return record.DamageCalculation == formula && ClassifyRecovery(action, record) == Ff7BattleRecoveryKind.HitPoints &&
            Ff7NativeBattleStatuses.ReadRecordMask(record) == 0;
    }

    private bool OwnsHostAutoPotion(Ff7BattleQueuedCommand command)
    {
        return command.HostAutoPotionInventorySlot is int index && state.Economy?.Inventory[index] is { Quantity: > 0 } row && row.ItemId == command.Argument &&
            CanUseHostAutoPotion(command.ActorSlot, command.Argument);
    }
}
