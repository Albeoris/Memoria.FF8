using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static class CrossoverGuestShot
{
    internal static IEnumerable<BattleNativeAction> Choices(IEnumerable<BattleNativeAction> actions, CrossoverGuestItemInventory? items, byte? learned)
    {
        foreach (BattleNativeAction action in actions.Where(action => action.Command == 14))
        {
            if (NativeBattleShotWidgetState.Offered(items?.Slots ?? [], action.ActionId, learned ?? 0))
            {
                yield return action;
            }
        }
    }

    internal static BattleNativeAction Contact(IEnumerable<BattleNativeAction> actions, ushort id)
    {
        return actions.Single(action => action.Command == 237 && action.ActionId == id);
    }

    internal static short Timer(CrossoverFf8BattleKit kit, GameplayTuning tuning, byte crisis)
    {
        BattleNativeLimitDefinition rules = kit.ReadLimitFamily(BattleLimitFamily.Shot) ?? throw new InvalidOperationException("The selected actor has no Shot command.");
        return NativeBattleShotWidgetState.Timer(tuning, kit.Weapon, rules.ShotTimers[crisis - 1]);
    }

    internal static byte Count(CrossoverGuestItemInventory? items, ushort id)
    {
        return NativeBattleShotWidgetState.Count(items?.Slots ?? [], id);
    }

    internal static CrossoverGuestItemInventory Consume(CrossoverGuestItemInventory items, ushort id, long request, long tick, int actor, int target)
    {
        ushort ammunition = NativeBattleShotWidgetState.Ammunition(id);
        Ff7BattleGuestItemSelection selection = new(request, tick, actor, target, ammunition);
        return items.Reserve(selection).Complete(actor, target, ammunition, false);
    }

    internal static NativeBattleShotWidgetStep Poll(NativeBattleShotWidgetState widget, bool frame33, byte available, bool fire, bool close, Func<bool> commit)
    {
        bool requested = fire && available > 0;
        bool closing = close || available == 0;
        byte remaining = requested ? checked((byte)(available - 1)) : available;
        NativeBattleShotWidgetStep step = widget.Advance(frame33, requested, closing, remaining);
        return step.Fired && !commit() ? widget.Advance(frame33, fired: false, closing, available) : step;
    }
}
