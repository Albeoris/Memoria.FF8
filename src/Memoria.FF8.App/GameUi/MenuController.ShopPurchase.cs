using System.Globalization;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private string shopPurchaseItemId = "";
    private int shopPurchaseQuantity = 1;
    private int shopPurchaseUnitPrice;

    internal int ShopPurchaseMaximum(MenuItem item)
    {
        if (item.Price is not int price || price < 0 || Data.Currency is not long gil || gil < 0)
        {
            return 0;
        }
        int capacity = Math.Max(0, item.MaximumQuantity - item.Quantity);
        return price == 0 ? capacity : (int)Math.Min(capacity, gil / price);
    }

    private MenuItem? ShopPurchaseItem => Data.Items.FirstOrDefault(item => item.Id == shopPurchaseItemId);
    private string ShopPurchaseHelp => FormatSystemText("shop.purchase.quantity-help", "{0}/{1}: one. {2}/{3}: ten.", CurrentBindingText(ControlAction.MoveLeft), CurrentBindingText(ControlAction.MoveRight), CurrentBindingText(CurrentControlDevice == ControlDevice.Controller ? ControlAction.RotateLeft : ControlAction.UiPageUp), CurrentBindingText(CurrentControlDevice == ControlDevice.Controller ? ControlAction.RotateRight : ControlAction.UiPageDown));

    private void RegisterShopPurchaseScreen()
    {
        Register(new MenuScreenDefinition
        {
            Id = "shop-purchase",
            Title = "Shop · Buy",
            Help = "Choose a quantity, then confirm the purchase.",
            Entries = c =>
            [
                new MenuEntry("shop-purchase-quantity", c.FormatSystemText("shop.purchase.quantity", "Quantity   {0}", c.shopPurchaseQuantity), c.ShopPurchaseHelp, Action: new("shop-purchase-edit")),
                new MenuEntry("shop-purchase-confirm", c.SystemText("shop.purchase.confirm", "Buy"), c.SystemText("shop.purchase.confirm-help", "Buy the selected quantity."), Action: new("shop-purchase-confirm"), Enabled: c.ShopPurchaseItem is { } item && c.shopPurchaseQuantity > 0 && c.shopPurchaseQuantity <= c.ShopPurchaseMaximum(item)),
                new MenuEntry("shop-purchase-cancel", c.SystemText("shop.purchase.cancel", "Cancel"), c.SystemText("shop.purchase.cancel-help", "Return without buying."), Action: new("menu-back"))
            ],
            BuildContent = (c, root) => root.Children.Add(c.BuildShopPurchase())
        });
    }

    private UiElement BuildShopPurchase()
    {
        MenuItem? item = ShopPurchaseItem;
        int maximum = item is null ? 0 : ShopPurchaseMaximum(item);
        shopPurchaseQuantity = Math.Clamp(shopPurchaseQuantity, 1, Math.Max(1, maximum));
        var page = Grid([1.8f * Math.Max(1, TextScale), 5.8f, 0.65f], [3, 1.7f], 5);
        string help = Message.Length > 0 ? Message : ShopPurchaseHelp;
        Place(page, SecondaryHeader(Data.ShopHeading ?? Data.Location, item?.Name ?? "", help), 0, 0, 1, 2);
        UiStack choices = new() { Gap = 14 * TextScale };
        choices.Children.Add(Label(FormatSystemText("shop.purchase.unit-price", "Unit price: {0} G", item?.Price ?? 0), 23));
        choices.Children.Add(new UiNumericSlider
        {
            Id = "shop-purchase-quantity",
            Text = SystemText("shop.purchase.quantity-label", "Quantity"),
            Min = 1,
            Max = Math.Max(1, maximum),
            Step = 1,
            Value = Math.Clamp(shopPurchaseQuantity, 1, Math.Max(1, maximum)),
            ValueFormat = "0",
            FontSize = 24 * TextScale,
            ContentMeasured = true,
            PointerSize = 20 * TextScale,
            ValueWidth = 72 * TextScale,
            ValueChanged = value => SetShopPurchaseQuantity((int)value),
            FocusChanged = focused => SelectConfigRow(focused, 0)
        });
        choices.Children.Add(Label(FormatSystemText("shop.purchase.total", "Total: {0} G", (long)shopPurchaseQuantity * (item?.Price ?? 0)), 26));
        for (int index = 1; index < Entries.Count; index++)
        {
            choices.Children.Add(BuildSettingsActionRow(Entries[index], index));
        }
        Place(page, Panel(null, choices), 1);
        Place(page, Panel(null, Readouts([SystemText("shop.purchase.owned", "Owned"), item?.Quantity.ToString(CultureInfo.InvariantCulture) ?? "--", FormatSystemText("shop.purchase.maximum", "Can buy: {0}", maximum)], 24)), 1, 1);
        Place(page, Panel(null, Label(FormatSystemText("shop.purchase.balance", "Gil: {0} G", Data.Currency ?? 0), 24)), 2, 1);
        return page;
    }

    private void SetShopPurchaseQuantity(int value)
    {
        int maximum = ShopPurchaseItem is { } item ? ShopPurchaseMaximum(item) : 0;
        int quantity = Math.Clamp(value, 1, Math.Max(1, maximum));
        if (quantity != shopPurchaseQuantity)
        {
            shopPurchaseQuantity = quantity;
            _view = null;
            SoundRequested?.Invoke(MenuSound.Move);
        }
    }

    private bool NavigateShopPurchase(MenuInput input)
    {
        if (ScreenId != "shop-purchase")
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
                SetShopPurchaseQuantity(shopPurchaseQuantity + (input is MenuInput.Left or MenuInput.PageLeft or MenuInput.PageUp ? -1 : 1) * (input is MenuInput.Left or MenuInput.Right ? 1 : 10));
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
        if (action.Kind == "shop-purchase-open")
        {
            MenuItem? item = Data.Items.FirstOrDefault(item => item.Id == action.SubjectId);
            if (ScreenId == "shop-buy" && item is not null && ShopPurchaseMaximum(item) > 0)
            {
                shopPurchaseItemId = item.Id;
                shopPurchaseQuantity = 1;
                shopPurchaseUnitPrice = item.Price!.Value;
                Push("shop-purchase");
            }
            return true;
        }
        if (action.Kind is not ("shop-purchase-edit" or "shop-purchase-confirm"))
        {
            return false;
        }
        if (action.Kind == "shop-purchase-edit" || ScreenId != "shop-purchase")
        {
            return true;
        }
        _liveData = null;
        MenuItem? selected = ShopPurchaseItem;
        int maximum = selected is null ? 0 : ShopPurchaseMaximum(selected);
        if (selected is null || maximum == 0 || shopPurchaseQuantity > maximum || selected.Price != shopPurchaseUnitPrice)
        {
            if (selected?.Price is int price)
            {
                shopPurchaseUnitPrice = price;
            }
            SetShopPurchaseQuantity(shopPurchaseQuantity);
            SetSystemMessage(() => SystemText("shop.purchase.changed", "The available quantity or price changed. Review the purchase."));
            SetActionSound(MenuSound.Error);
            return true;
        }
        actionRejected = false;
        actionSound = null;
        Execute(new("shop-buy", selected.Id, Value: shopPurchaseQuantity.ToString(CultureInfo.InvariantCulture)));
        if (!actionRejected && actionSound != MenuSound.Error)
        {
            BackCore(false);
        }
        return true;
    }
}
