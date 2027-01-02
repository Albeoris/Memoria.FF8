using System.Globalization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal static class BattleItemArrangementMenu
{
    internal const int RowsPerPage = 4;
    internal const string Exchange = "battle-item-exchange";

    internal static void Populate(MenuData data, NativeEconomy economy, IEnumerable<byte> additionalItems, Func<int, string?> name, Func<int, UiImageSource?> icon)
    {
        if (!data.MenuRules.ArrangeExtendedBattleItems || economy.Items.Length != NativeEconomy.ExtendedItemSlotCount || data.CommandSeals.HasFlag(NativeCommandSeal.Item))
        {
            return;
        }

        data.SupportedActions.Add(Exchange);
        foreach (byte item in NativeBattleItemStockRules.Arrangement(economy, additionalItems))
        {
            data.BattleItemRows.Add(new MenuItem
            {
                Id = item.ToString(CultureInfo.InvariantCulture),
                Name = name(item) ?? $"Item {item}",
                Quantity = economy.Items.Where(stock => stock.ItemId == item).Sum(stock => stock.Count),
                Icon = icon(item)
            });
        }
    }

    internal static NativeEconomy Apply(NativeEconomy economy, NativeMenuRules rules, IEnumerable<byte> additionalItems, MenuAction action)
    {
        if (!rules.ArrangeExtendedBattleItems || economy.Items.Length != NativeEconomy.ExtendedItemSlotCount || action.Kind != Exchange)
        {
            throw new InvalidOperationException("The selected menu rules do not enable battle item arrangement.");
        }
        byte first = byte.Parse(action.SubjectId, CultureInfo.InvariantCulture);
        byte second = byte.Parse(action.TargetId, CultureInfo.InvariantCulture);
        return NativeBattleItemStockRules.Exchange(economy, additionalItems, first, second);
    }
}
