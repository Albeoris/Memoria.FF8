using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal void RegisterFf7Shop()
    {
        Register(new()
        {
            Id = "shop",
            Title = "Shop",
            TitleText = controller => controller.SystemText("ff7.shop.title", "Shop"),
            Help = "Select a command.",
            HelpText = controller => controller.SystemText("ff7.menu.choose", "Select a command."),
            Entries = controller =>
            [
                new("buy", controller.SystemText("ff7.shop.buy", "Buy"), controller.SystemText("ff7.shop.buy.help", "Choose an item to purchase."), "shop-buy"),
                new("sell", controller.SystemText("ff7.shop.sell", "Sell"), controller.SystemText("ff7.shop.sell.help", "Choose an item to sell."), "shop-sell"),
                new("exit", controller.SystemText("ff7.shop.exit", "Exit"), controller.SystemText("ff7.menu.return.help", "Return to the game."), Action: new("ff7-shop-exit"))
            ],
            BuildContent = (controller, root) => root.Children.Add(controller.BuildFf7Shop())
        });
        Register(new()
        {
            Id = "shop-buy",
            Title = "Buy",
            TitleText = controller => controller.SystemText("ff7.shop.buy", "Buy"),
            Help = "Choose an item to purchase.",
            HelpText = controller => controller.SystemText("ff7.shop.buy.help", "Choose an item to purchase."),
            Entries = controller => controller.Ff7ShopEntries(false),
            BuildContent = (controller, root) => root.Children.Add(controller.BuildFf7Shop())
        });
        Register(new()
        {
            Id = "shop-sell",
            Title = "Sell",
            TitleText = controller => controller.SystemText("ff7.shop.sell", "Sell"),
            Help = "Choose an item to sell.",
            HelpText = controller => controller.SystemText("ff7.shop.sell.help", "Choose an item to sell."),
            Entries = controller => controller.Ff7ShopEntries(true),
            BuildContent = (controller, root) => root.Children.Add(controller.BuildFf7Shop())
        });
        Register(new()
        {
            Id = "shop-sale",
            Title = "Sell",
            TitleText = controller => controller.SystemText("ff7.shop.sell", "Sell"),
            Help = "Choose a quantity, then confirm the sale.",
            HelpText = controller => controller.SystemText("ff7.shop.sale-help", "Choose a quantity, then confirm the sale."),
            Entries = controller =>
            [
                new("shop-sale-quantity", controller.FormatSystemText("shop.purchase.quantity", "Quantity   {0}", controller.shopOrderQuantity), controller.ShopPurchaseHelp, Action: new("shop-purchase-edit")),
                new("shop-sale-confirm", controller.CurrentScreen.Title, controller.CurrentScreen.Help, Action: new("shop-sale-confirm"), Enabled: controller.ShopOrderItem is { } item && controller.shopOrderQuantity <= controller.ShopOrderMaximum(item, true)),
                new("shop-sale-cancel", controller.SystemText("shop.purchase.cancel", "Cancel"), controller.SystemText("ff7.shop.sell.help", "Choose an item to sell."), Action: new("menu-back"))
            ],
            BuildContent = (controller, root) => root.Children.Add(controller.BuildShopPurchase())
        });
    }

    private IEnumerable<MenuItem> Ff7ShopRows(bool selling)
    {
        if (!selling)
        {
            return Data.Items.Where(item => item.Price.HasValue);
        }
        return Data.Items.Where(item => ShopOrderMaximum(item, true) > 0).OrderBy(item => item.NativeItemSlot ?? int.MaxValue);
    }

    private IReadOnlyList<MenuEntry> Ff7ShopEntries(bool selling)
    {
        return Ff7ShopRows(selling).Select(item => new MenuEntry(item.Id, item.Name, item.Description, Action: new(selling ? "shop-sale-open" : "shop-purchase-open", item.Id), Enabled: ShopOrderMaximum(item, selling) > 0)
        {
            DisabledReason = SystemText("ff7.shop.unavailable", "Check the quantity, available stock and gil.")
        }).ToArray();
    }

    private UiElement BuildFf7Shop()
    {
        bool choosing = ScreenId == "shop";
        bool selling = choosing ? SelectedEntry?.Id == "sell" : ScreenId == "shop-sell";
        MenuItem[] rows = Ff7ShopRows(selling).ToArray();
        MenuItem? selected = rows.ElementAtOrDefault(choosing ? 0 : SelectedIndex);
        var page = Grid([0.85f, 5, 1.35f], [3, 1.85f], 4);
        if (choosing)
        {
            UiList commands = SecondaryCommands();
            commands.Orientation = UiOrientation.Horizontal;
            commands.Paginated = false;
            Place(page, Panel(null, commands), 0);
        }
        else
        {
            Place(page, Panel(null, Label(CurrentScreen.Title, 26)), 0);
        }
        Place(page, Panel(null, Label(FormatSystemText("shop.purchase.balance", "Gil: {0} G", Data.Currency ?? 0), 24)), 0, 1);

        string title = string.IsNullOrEmpty(Data.Location) ? SystemText("ff7.shop.title", "Shop") : Data.Location;
        if (selling && rows.Length == 0)
        {
            Place(page, Panel(title, Label(SystemText("ff7.shop.empty", "Nothing to sell."), 24, UiTextFlow.Wrap)), 1);
        }
        else
        {
            UiList stock = new()
            {
                Id = choosing ? "ff7-shop-preview" : "commands",
                Items = rows.Select(item => selling && !Ff7ShopMenuProjection.IsMateria(item) ? $"{item.Name}  ×{item.Quantity}" : item.Name).ToList(),
                SecondaryItems = rows.Select(item => FormatSystemText("ui.buildsecondaryshop.label.g.template", "{0} G", ShopOrderPrice(item, selling))).ToList(),
                AutoSecondaryWidth = true,
                SecondaryAlignment = UiAlignment.End,
                EnabledItems = rows.Select(item => ShopOrderMaximum(item, selling) > 0).ToList(),
                TextFlow = UiTextFlow.SingleLine,
                Paginated = true,
                RowHeight = 38 * TextScale,
                FontSize = 23 * TextScale,
                TextInset = 35 * TextScale,
                PointerSize = 20 * TextScale,
                ShowSelection = !choosing,
                Focusable = !choosing,
                SelectedIndex = choosing ? 0 : SelectedIndex
            };
            if (!choosing)
            {
                stock.SelectionChanged = index => Select(index, rows.Length);
                stock.Confirmed = Activate;
            }
            Place(page, Panel(title, stock), 1);
        }
        string help = choosing ? SelectedEntry?.Help ?? CurrentScreen.Help : selected?.Description ?? CurrentScreen.Help;
        if (!choosing && Message.Length > 0 && SelectedEntry?.Enabled == false)
        {
            help = Message;
        }
        UiLabel description = Label(help, 23, UiTextFlow.Wrap);
        description.FitTextToBounds = true;
        Place(page, Panel(null, description), 2, 0, 1, 2);
        if (selected is null)
        {
            Place(page, Panel(null, Label(choosing ? SelectedEntry?.Label ?? "" : CurrentScreen.Title, 28)), 1, 1);
        }
        else
        {
            string category = Ff7ShopMenuProjection.IsMateria(selected)
                ? SystemText("ff7.menu.materia", "Materia")
                : selected.EquippedQuantity.HasValue ? SystemText("ff7.sheet.equipment", "Equipment") : SystemText("ff7.menu.items", "Item");
            List<string> details = [selected.Name, $"{SystemText("shop.purchase.owned", "Owned")}   {selected.Quantity}"];
            if (selected.EquippedQuantity is int equipped)
            {
                details.Add($"{SystemText("ff7.shop.equipped", "Equipped")}   {equipped}");
            }
            if (!selling)
            {
                details.Add(FormatSystemText("shop.purchase.maximum", "Can buy: {0}", ShopPurchaseMaximum(selected)));
            }
            Place(page, Panel(category, Readouts(details, 23)), 1, 1);
        }
        return page;
    }
}
