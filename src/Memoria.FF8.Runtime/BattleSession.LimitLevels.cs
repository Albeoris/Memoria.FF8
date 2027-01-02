namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private NativeLimitLevels? ReadLimitLevels(BattleCombatant actor, ushort spell)
    {
        return actor.IsPlayer && definition.DevourRules?.Levels is { } levels && actor.ModelId == levels.ActorModel && levels.Items.ContainsKey(spell) ? levels : null;
    }

    private int CountLimitItems(byte item)
    {
        foreach (NativeItemStock stock in nativeItems)
        {
            if (stock.ItemId == item)
            {
                return stock.Count;
            }
        }
        return 0;
    }

    private byte SelectBlueMagicRow(BattleCombatant actor, ushort spell, byte crisis, byte requested)
    {
        if (ReadLimitLevels(actor, spell) is not { } levels)
        {
            return crisis;
        }
        byte item = levels.Items[spell];
        int owned = CountLimitItems(item);
        return checked((byte)(1 + Math.Min(owned, Math.Min(requested, levels.Maximum))));
    }

    public BattleLimitLevelChoice? GetLimitLevelChoice(string actorId, BattleNativeAction? action, byte requested)
    {
        if (action is not { Command: 15 } || ReadLimitLevels(GetActor(actorId), action.ActionId) is not { } levels)
        {
            return null;
        }
        byte item = levels.Items[action.ActionId];
        string itemName = NativeSpecialName(definition.NativeItemNames, item, "item");
        int owned = CountLimitItems(item);
        byte maximum = checked((byte)Math.Min(owned, levels.Maximum));
        byte selected = Math.Min(requested, maximum);
        return new(selected, maximum, item, itemName, owned, levels.Label, levels.Colors.GetValueOrDefault(selected));
    }

    private BattleActionPresentation ApplySelectedLimitLevel(BattleCombatant actor, BattleActionPresentation command)
    {
        if (command is not { Ability: BattleAbility.LimitBreak, NativeAction: { Command: 15, CrisisLevel: byte row } action } || ReadLimitLevels(actor, action.ActionId) is not { } levels)
        {
            return command;
        }
        // The queued kernel row owns the selection. Recheck stock after target and caster admission.
        if (row == 0 || row > levels.Maximum + 1)
        {
            throw new InvalidDataException("The queued spell level exceeds its configured range.");
        }
        byte actual = SelectBlueMagicRow(actor, action.ActionId, row, (byte)(row - 1));
        BattleNativeAction selected = actual == row ? action : FindInstalledNativeAction(15, action.ActionId, actual);
        for (int i = 1; i < actual; i++)
        {
            ConsumeNativeItem(levels.Items[action.ActionId]);
        }
        return command with { NativeAction = selected };
    }
}
