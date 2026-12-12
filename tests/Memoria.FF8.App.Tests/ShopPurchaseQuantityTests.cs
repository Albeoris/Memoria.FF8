using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class ShopPurchaseQuantityTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void BothHostsRouteMappedKeyboardAndGamepadThroughQuantityAndAtomicConfirmation(bool ff7, bool gamepad)
    {
        List<MenuAction> purchases = [];
        using MenuNavigationOwnershipTests.HostRoute route = new(ff7, gamepad, Shop(10000, 100, 0, 100), purchases.Add);
        route.Menu.Open("shop-buy");
        route.Sample(0);
        route.Sample(10, confirm: true);
        Assert.Equal("shop-purchase", route.Menu.ScreenId);
        Assert.Empty(purchases);
        route.Sample(11);
        route.Sample(12, horizontal: 1);
        Assert.Equal(2, Slider(route.Menu).Value);
        route.Sample(13);
        route.Sample(14, page: 1);
        Assert.Equal(12, Slider(route.Menu).Value);
        route.Sample(15);
        route.Sample(16, confirm: true);
        Assert.Equal("12", Assert.Single(purchases).Value);
        Assert.Equal("shop-buy", route.Menu.ScreenId);
        route.Sample(500, confirm: true);
        Assert.Single(purchases);
        Assert.Equal("shop-buy", route.Menu.ScreenId);
    }

    [Theory]
    [InlineData("ff7-shop/item/1", Ff7ShopStockKind.Item, 1)]
    [InlineData("ff7-shop/materia/53/-1", Ff7ShopStockKind.Materia, 53)]
    public void Ff7RowsKeepTheirOwningCapacityAndPublishOneNativeBatch(string id, Ff7ShopStockKind kind, int nativeId)
    {
        MenuData data = Shop(10000, 100, 0, 3);
        data.Items[0].Id = id;
        data.SupportedActions.Add("shop-buy");
        List<Ff7ShopTransaction> purchases = [];
        Ff7ShopState state = new(100, 7, Ff7ShopPhase.Interactive, 0, 0);
        MenuController menu = new(() => data, action => purchases.Add(Ff7ShopMenuProjection.Transaction(state, action)));
        menu.Open("shop-buy");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.PageRight);
        Assert.Equal(3, Slider(menu).Value);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(new(1, Ff7ShopTransactionKind.Buy, kind, nativeId, 3), Assert.Single(purchases));
    }

    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void MappedNavigationChoosesAnExactQuantityAndOneConfirmationPublishesOnePurchase(MenuPresentation presentation)
    {
        MenuData data = Shop(10000, 25, 2, 100);
        List<MenuAction> purchases = [];
        MenuController menu = new(() => data, purchases.Add) { Presentation = presentation };
        menu.Open("shop-buy");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("shop-purchase", menu.ScreenId);
        Assert.Empty(purchases);
        for (int step = 0; step < 3; step++)
        {
            menu.Navigate(MenuInput.PageRight);
        }
        for (int step = 0; step < 6; step++)
        {
            menu.Navigate(MenuInput.Right);
        }
        Assert.Equal(37, Slider(menu).Value);
        Assert.Contains(Descendants(menu.BuildView().Root).OfType<UiLabel>(), label => label.Text == "Total: 925 G");
        Assert.Empty(purchases);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(new MenuAction("shop-buy", "item-1", Value: "37"), Assert.Single(purchases));
        Assert.Equal("shop-buy", menu.ScreenId);
        menu.Execute(new("shop-purchase-confirm"));
        Assert.Single(purchases);
    }

    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void PointerSliderAndBuyButtonUseTheSameBoundedDraft(MenuPresentation presentation)
    {
        List<MenuAction> purchases = [];
        MenuData data = Shop(1000, 100, 96, 100);
        MenuController menu = new(() => data, purchases.Add) { Presentation = presentation };
        menu.Open("shop-buy");
        menu.Navigate(MenuInput.Confirm);
        UiView view = menu.BuildView();
        UiNumericSlider slider = Slider(menu);
        Assert.Equal(4, slider.Max);
        float trackRight = slider.ValueBounds.Right - slider.ValueWidth - slider.ValueGap;
        view.Pointer(trackRight - 1, slider.Bounds.Y + slider.Bounds.Height / 2, true);
        Assert.Equal(4, Slider(menu).Value);
        Assert.Empty(purchases);
        view = menu.BuildView();
        UiElement buy = Assert.Single(Descendants(view.Root), element => element.Id == "shop-purchase-confirm");
        view.Pointer(buy.Bounds.X + buy.Bounds.Width / 2, buy.Bounds.Y + buy.Bounds.Height / 2, true);
        Assert.Equal("4", Assert.Single(purchases).Value);
        Assert.Equal("shop-buy", menu.ScreenId);
    }

    [Theory]
    [InlineData(250, 100, 0, 100, 2)]
    [InlineData(10000, 100, 98, 100, 2)]
    [InlineData(10000, 100, 98, 99, 1)]
    [InlineData(0, 0, 97, 100, 3)]
    [InlineData(99, 100, 0, 100, 0)]
    [InlineData(10000, 100, 100, 100, 0)]
    public void PurchaseLimitsRespectGilAndTheOwnersInventoryCapacity(long gil, int price, int owned, int capacity, int expected)
    {
        MenuData data = Shop(gil, price, owned, capacity);
        MenuController menu = new(() => data, _ => Assert.Fail("Adjusting a quantity must not purchase."));
        menu.Open("shop-buy");
        Assert.Equal(expected > 0, Assert.Single(menu.Entries).Enabled);
        menu.Navigate(MenuInput.Confirm);
        if (expected > 0)
        {
            Assert.Equal(expected, Slider(menu).Max);
            menu.Navigate(MenuInput.PageRight);
            Assert.Equal(expected, Slider(menu).Value);
            menu.Navigate(MenuInput.PageLeft);
            Assert.Equal(1, Slider(menu).Value);
        }
        else
        {
            Assert.Equal("shop-buy", menu.ScreenId);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancelDiscardsTheDraftWithoutPublishingOrChangingTheBuyListSelection(bool pointer)
    {
        MenuData data = Shop(10000, 100, 0, 100);
        MenuController menu = new(() => data, _ => Assert.Fail("Cancel must not publish a purchase."));
        menu.Open("shop-buy");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.PageRight);
        if (pointer)
        {
            UiView view = menu.BuildView();
            UiElement cancel = Assert.Single(Descendants(view.Root), element => element.Id == "shop-purchase-cancel");
            view.Pointer(cancel.Bounds.X + cancel.Bounds.Width / 2, cancel.Bounds.Y + cancel.Bounds.Height / 2, true);
        }
        else
        {
            menu.Navigate(MenuInput.Cancel);
        }
        Assert.Equal("shop-buy", menu.ScreenId);
        Assert.Equal("item-1", menu.SelectedEntry!.Id);
        Assert.Equal(10000, data.Currency);
        Assert.Equal(0, data.Items[0].Quantity);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(1, Slider(menu).Value);
    }

    [Fact]
    public void ConfirmationRefreshesTheQuoteAndRequiresReviewBeforeAChangedPurchase()
    {
        MenuData current = Shop(1000, 100, 0, 100);
        List<MenuAction> purchases = [];
        MenuController menu = new(() => current, purchases.Add);
        menu.Open("shop-buy");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.PageRight);
        Assert.Equal(10, Slider(menu).Value);
        current = Shop(300, 150, 0, 100);
        menu.Navigate(MenuInput.Confirm);
        Assert.Empty(purchases);
        Assert.Equal("shop-purchase", menu.ScreenId);
        Assert.Equal(2, Slider(menu).Value);
        Assert.Contains("changed", menu.Message, StringComparison.Ordinal);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("2", Assert.Single(purchases).Value);
    }

    [Fact]
    public void RefreshedCapacityKeepsTheVisibleQuantityAndTotalConsistent()
    {
        MenuData current = Shop(1000, 100, 0, 100);
        MenuController menu = new(() => current, _ => Assert.Fail("Repainting must not purchase."));
        menu.Open("shop-buy");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.PageRight);
        current = Shop(1000, 100, 98, 100);
        menu.InvalidateLiveData();
        Assert.Equal(2, Slider(menu).Value);
        Assert.Contains(Descendants(menu.BuildView().Root).OfType<UiLabel>(), label => label.Text == "Total: 200 G");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitHostErrorKeepsThePurchaseDraftForRetry(bool pointer)
    {
        MenuData data = Shop(1000, 100, 0, 100);
        MenuController menu = null!;
        int attempts = 0;
        menu = new(() => data, _ =>
        {
            attempts++;
            if (attempts == 1)
            {
                menu.SetActionSound(MenuSound.Error);
            }
        });
        List<MenuSound> sounds = [];
        menu.SoundRequested += sounds.Add;
        menu.Open("shop-buy");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Right);
        Buy();
        Assert.Equal("shop-purchase", menu.ScreenId);
        Assert.Equal(2, Slider(menu).Value);
        Assert.Equal(MenuSound.Error, sounds[^1]);
        Buy();
        Assert.Equal(2, attempts);
        Assert.Equal("shop-buy", menu.ScreenId);
        Assert.Equal(MenuSound.Confirm, sounds[^1]);

        void Buy()
        {
            if (!pointer)
            {
                menu.Navigate(MenuInput.Confirm);
                return;
            }
            UiView view = menu.BuildView();
            UiElement buy = Assert.Single(Descendants(view.Root), element => element.Id == "shop-purchase-confirm");
            view.Pointer(buy.Bounds.X + buy.Bounds.Width / 2, buy.Bounds.Y + buy.Bounds.Height / 2, true);
        }
    }

    [Fact]
    public void DirectPurchaseRetryClearsThePreviousHostErrorBeforeCommitting()
    {
        MenuData data = Shop(1000, 100, 0, 100);
        MenuController menu = null!;
        int attempts = 0;
        menu = new(() => data, _ =>
        {
            if (++attempts == 1)
            {
                menu.SetActionSound(MenuSound.Error);
            }
        });
        menu.Open("shop-buy");
        menu.Navigate(MenuInput.Confirm);
        menu.Execute(new("shop-purchase-confirm"));
        Assert.Equal("shop-purchase", menu.ScreenId);
        menu.Execute(new("shop-purchase-confirm"));
        Assert.Equal(2, attempts);
        Assert.Equal("shop-buy", menu.ScreenId);
    }

    [Fact]
    public void RejectedNativePurchaseKeepsItsDraftOpenAndPreservesTheRejection()
    {
        MenuData data = Shop(1000, 100, 0, 100);
        MenuController? menu = null;
        menu = new(() => data, _ => menu!.PresentActionRejection("Unavailable"));
        menu.Open("shop-buy");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Right);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("shop-purchase", menu.ScreenId);
        Assert.Equal("Unavailable", menu.Message);
        Assert.Equal(2, Slider(menu).Value);
        Assert.Equal(1000, data.Currency);
        Assert.Equal(0, data.Items[0].Quantity);
    }

    [Fact]
    public void DemoUsesTheSelectedQuantityAndTheSameCurrencyAndStockLimits()
    {
        MenuController menu = new();
        menu.Open("shop-buy", demo: true);
        MenuItem item = menu.Data.Items.First(item => item.Price > 0 && menu.ShopPurchaseMaximum(item) >= 3);
        menu.SelectEntry("shop-buy", item.Id);
        long balance = menu.Data.Currency!.Value;
        int owned = item.Quantity;
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Right);
        menu.Navigate(MenuInput.Right);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(owned + 3, item.Quantity);
        Assert.Equal(balance - 3L * item.Price, menu.Data.Currency);
        Assert.Equal("shop-buy", menu.ScreenId);
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("de")]
    [InlineData("it")]
    [InlineData("es")]
    [InlineData("ja")]
    [InlineData("ru")]
    public void QuantityAndTotalHaveAuthoredTranslations(string language)
    {
        Assert.NotEqual("Quantity", SystemTextCatalog.Translate(null, "shop.purchase.quantity-label", "Quantity", language));
        string total = SystemTextCatalog.Translate(null, "shop.purchase.total", "Total: {0} G", language);
        Assert.Contains("{0}", total, StringComparison.Ordinal);
        Assert.NotEmpty(total);
    }

    private static MenuData Shop(long gil, int price, int owned, int capacity)
    {
        MenuData data = new() { Currency = gil, Location = "Shop" };
        data.Items.Add(new() { Id = "item-1", Name = "Potion", Price = price, Quantity = owned, MaximumQuantity = capacity });
        data.SupportedActions.Add("shop-buy:item-1");
        return data;
    }

    private static UiNumericSlider Slider(MenuController menu) => Assert.Single(Descendants(menu.BuildView().Root).OfType<UiNumericSlider>());

    private static IEnumerable<UiElement> Descendants(UiElement element)
    {
        yield return element;
        foreach (UiElement child in element.Children)
        {
            foreach (UiElement descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }
}
