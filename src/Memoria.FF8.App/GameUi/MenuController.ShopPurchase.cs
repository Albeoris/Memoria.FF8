using System.Globalization;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private string shopOrderItemId = "";
    private int shopOrderQuantity = 1;
    private int shopOrderUnitPrice;

    internal int ShopPurchaseMaximum(MenuItem item)
    {
        if (item.Price is not int price || price < 0 || Data.Currency is not long gil || gil < 0)
        {
            return 0;
        }
        int capacity = Math.Max(0, item.MaximumQuantity - item.Quantity);
        return price == 0 ? capacity : (int)Math.Min(capacity, gil / price);
    }

    private MenuItem? ShopOrderItem => Data.Items.FirstOrDefault(item => item.Id == shopOrderItemId);
    private static int? ShopOrderPrice(MenuItem? item, bool selling) => selling ? item?.SalePrice : item?.Price;
    private string ShopPurchaseHelp => FormatSystemText("shop.purchase.quantity-help", "{0}/{1}: one. {2}/{3}: ten.", CurrentBindingText(ControlAction.MoveLeft), CurrentBindingText(ControlAction.MoveRight), CurrentBindingText(CurrentControlDevice == ControlDevice.Controller ? ControlAction.RotateLeft : ControlAction.UiPageUp), CurrentBindingText(CurrentControlDevice == ControlDevice.Controller ? ControlAction.RotateRight : ControlAction.UiPageDown));

    private int ShopOrderMaximum(MenuItem item, bool selling)
    {
        if (selling)
        {
            return item.CanSell && item.SalePrice >= 0 ? item.Quantity : 0;
        }
        return ShopPurchaseMaximum(item);
    }

    private void RegisterShopPurchaseScreen()
    {
        Register(new MenuScreenDefinition
        {
            Id = "shop-purchase",
            Title = "Shop · Buy",
            Help = "Choose a quantity, then confirm the purchase.",
            Entries = c =>
            [
                new MenuEntry("shop-purchase-quantity", c.FormatSystemText("shop.purchase.quantity", "Quantity   {0}", c.shopOrderQuantity), c.ShopPurchaseHelp, Action: new("shop-purchase-edit")),
                new MenuEntry("shop-purchase-confirm", c.SystemText("shop.purchase.confirm", "Buy"), c.SystemText("shop.purchase.confirm-help", "Buy the selected quantity."), Action: new("shop-purchase-confirm"), Enabled: c.ShopOrderItem is { } item && c.shopOrderQuantity > 0 && c.shopOrderQuantity <= c.ShopPurchaseMaximum(item)),
                new MenuEntry("shop-purchase-cancel", c.SystemText("shop.purchase.cancel", "Cancel"), c.SystemText("shop.purchase.cancel-help", "Return without buying."), Action: new("menu-back"))
            ],
            BuildContent = (c, root) => root.Children.Add(c.BuildShopPurchase())
        });
    }

    private UiElement BuildShopPurchase()
    {
        bool selling = ScreenId == "shop-sale";
        MenuItem? item = ShopOrderItem;
        int maximum = item is null ? 0 : ShopOrderMaximum(item, selling);
        int price = ShopOrderPrice(item, selling) ?? 0;
        shopOrderQuantity = Math.Clamp(shopOrderQuantity, 1, Math.Max(1, maximum));
        var page = Grid([1.8f * Math.Max(1, TextScale), 5.8f, 0.65f], [3, 1.7f], 5);
        string help = Message.Length > 0 ? Message : ShopPurchaseHelp;
        Place(page, SecondaryHeader(Data.ShopHeading ?? Data.Location, item?.Name ?? "", help), 0, 0, 1, 2);
        UiStack choices = new() { Gap = 14 * TextScale };
        choices.Children.Add(Label(FormatSystemText("shop.purchase.unit-price", "Unit price: {0} G", price), 23));
        choices.Children.Add(new UiNumericSlider
        {
            Id = ScreenId + "-quantity",
            Text = SystemText("shop.purchase.quantity-label", "Quantity"),
            Min = 1,
            Max = Math.Max(1, maximum),
            Step = 1,
            Value = shopOrderQuantity,
            ValueFormat = "0",
            FontSize = 24 * TextScale,
            ContentMeasured = true,
            PointerSize = 20 * TextScale,
            ValueWidth = 72 * TextScale,
            ValueChanged = value => SetShopOrderQuantity((int)value),
            FocusChanged = focused => SelectConfigRow(focused, 0)
        });
        choices.Children.Add(Label(FormatSystemText("shop.purchase.total", "Total: {0} G", (long)shopOrderQuantity * price), 26));
        for (int index = 1; index < Entries.Count; index++)
        {
            choices.Children.Add(BuildSettingsActionRow(Entries[index], index));
        }
        Place(page, Panel(null, choices), 1);
        UiElement details = selling
            ? BuildShopSaleDetails(item)
            : Readouts([SystemText("shop.purchase.owned", "Owned"), item?.Quantity.ToString(CultureInfo.InvariantCulture) ?? "--", FormatSystemText("shop.purchase.maximum", "Can buy: {0}", maximum)], 24);
        Place(page, Panel(null, details), 1, 1);
        Place(page, Panel(null, Label(FormatSystemText("shop.purchase.balance", "Gil: {0} G", Data.Currency ?? 0), 24)), 2, 1);
        return page;
    }

    private UiElement BuildShopSaleDetails(MenuItem? item)
    {
        var details = Grid([1, 2], [1], 4);
        Place(details, Readouts([SystemText("shop.purchase.owned", "Owned"), item?.Quantity.ToString(CultureInfo.InvariantCulture) ?? "--"], 23), 0);
        UiLabel description = Label(item?.Description ?? "", 22, UiTextFlow.Wrap);
        description.FitTextToBounds = true;
        Place(details, description, 1);
        return details;
    }

    private void SetShopOrderQuantity(int value)
    {
        int maximum = ShopOrderItem is { } item ? ShopOrderMaximum(item, ScreenId == "shop-sale") : 0;
        int quantity = Math.Clamp(value, 1, Math.Max(1, maximum));
        if (quantity != shopOrderQuantity)
        {
            shopOrderQuantity = quantity;
            _view = null;
            SoundRequested?.Invoke(MenuSound.Move);
        }
    }

    private bool NavigateShopPurchase(MenuInput input)
    {
        if (ScreenId is "shop-buy" or "shop-sell" && input is MenuInput.PageLeft or MenuInput.PageRight && _screens.ContainsKey("shop-sale"))
        {
            BuildView().Key(input == MenuInput.PageLeft ? UiKey.PageUp : UiKey.PageDown);
            return true;
        }
        if (ScreenId is not ("shop-purchase" or "shop-sale"))
        {
            return false;
        }
        switch (input)
        {
            case MenuInput.Left:
            case MenuInput.Right:
            case MenuInput.PageLeft:
            case MenuInput.PageRight:
            case MenuInput.PageUp:
            case MenuInput.PageDown:
                SetShopOrderQuantity(shopOrderQuantity + (input is MenuInput.Left or MenuInput.PageLeft or MenuInput.PageUp ? -1 : 1) * (input is MenuInput.Left or MenuInput.Right ? 1 : 10));
                break;
            case MenuInput.Up:
            case MenuInput.Down:
            case MenuInput.Tab:
            case MenuInput.ReverseTab:
                Select(SelectedIndex + (input is MenuInput.Up or MenuInput.ReverseTab ? -1 : 1), Entries.Count);
                break;
            case MenuInput.Confirm:
                Activate(SelectedIndex == 0 ? 1 : SelectedIndex);
                break;
            case MenuInput.Cancel:
                Back();
                break;
        }
        return true;
    }

    private bool ExecuteShopPurchaseAction(MenuAction action)
    {
        if (action.Kind is "shop-purchase-open" or "shop-sale-open")
        {
            bool sale = action.Kind == "shop-sale-open";
            string destination = sale ? "shop-sale" : "shop-purchase";
            MenuItem? item = Data.Items.FirstOrDefault(item => item.Id == action.SubjectId);
            if (ScreenId == (sale ? "shop-sell" : "shop-buy") && _screens.ContainsKey(destination) && item is not null && ShopOrderMaximum(item, sale) > 0)
            {
                shopOrderItemId = item.Id;
                shopOrderQuantity = 1;
                shopOrderUnitPrice = ShopOrderPrice(item, sale)!.Value;
                Push(destination);
            }
            return true;
        }
        if (action.Kind is not ("shop-purchase-edit" or "shop-purchase-confirm" or "shop-sale-confirm"))
        {
            return false;
        }
        bool selling = action.Kind == "shop-sale-confirm";
        if (action.Kind == "shop-purchase-edit" || ScreenId != (selling ? "shop-sale" : "shop-purchase"))
        {
            return true;
        }
        _liveData = null;
        MenuItem? selected = ShopOrderItem;
        int maximum = selected is null ? 0 : ShopOrderMaximum(selected, selling);
        int? currentPrice = ShopOrderPrice(selected, selling);
        if (selected is null || maximum == 0 || shopOrderQuantity > maximum || currentPrice != shopOrderUnitPrice)
        {
            if (currentPrice is int price)
            {
                shopOrderUnitPrice = price;
            }
            SetShopOrderQuantity(shopOrderQuantity);
            SetSystemMessage(() => selling ? SystemText("ff7.shop.sale-changed", "The available quantity or price changed. Review the sale.") : SystemText("shop.purchase.changed", "The available quantity or price changed. Review the purchase."));
            SetActionSound(MenuSound.Error);
            return true;
        }
        actionRejected = false;
        actionSound = null;
        Execute(new(selling ? "shop-sell" : "shop-buy", selected.Id, Value: shopOrderQuantity.ToString(CultureInfo.InvariantCulture)));
        if (!actionRejected && actionSound != MenuSound.Error)
        {
            BackCore(false);
            if (selling)
            {
                _selections[ScreenId] = Math.Min(SelectedIndex, Math.Max(0, Entries.Count - 1));
            }
        }
        return true;
    }
}
