using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7ShopMenuTests
{
    [Fact]
    public void ShopShowsEnemySkillCountsAndNormalAp()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using Ff7Session initial = Ff7Session.NewGame(installation);
        Ff7Progress progress = initial.Progress with { Gil = 5000, Materia = [new(44, 0x800400, 1), new(49, 1024, 2), new(49, 32, 9)] };
        using Ff7Session session = Ff7Session.Restore(installation, initial.Capture() with { Progress = progress });
        session.Host.Execute(new FieldHostRequest(1L << 40, session.Host.Process.Actors.First().Entity, 6, 0, new FieldMenuCommand(8, 7)));
        MenuData menu = Ff7ShopMenuProjection.Create(session, "");
        Assert.EndsWith("2/24", menu.Items.Single(item => item.Id == "ff7-shop/materia/44/1").Description);
        Assert.EndsWith("AP 1024", menu.Items.Single(item => item.Id == "ff7-shop/materia/49/2").Description);
        MenuItem fire = menu.Items.Single(item => item.Id == "ff7-shop/materia/49/-1");
        Assert.Equal(2, fire.Quantity);
        Assert.Equal(1, new MenuController(() => menu).ShopPurchaseMaximum(fire));
        Assert.False(fire.CanSell);
    }

    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void ShopPreviewAndSelectedGearUseStockPricesEquippedCountsAndNativePurchaseLimit(MenuPresentation presentation)
    {
        MenuData data = Shop();
        data.Items.Add(new() { Id = "ff7-shop/item/145", Name = "Blade", Price = 300, Quantity = 95, EquippedQuantity = 2, MaximumQuantity = 97, Description = "A sword" });
        List<MenuAction> actions = [];
        MenuController menu = OpenShop(data, presentation, actions.Add);
        UiList preview = Assert.Single(Elements(menu).OfType<UiList>(), list => list.Id == "ff7-shop-preview");
        Assert.Equal(new[] { "Herb", "Blade" }, preview.Items);
        Assert.False(preview.Focusable);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Down);
        Assert.Equal("ff7-shop/item/145", menu.SelectedEntry!.Id);
        Assert.Contains("A sword", Labels(menu));
        Assert.Contains("Equipped   2", Labels(menu));
        Assert.Contains("Can buy: 2", Labels(menu));
        UiList stock = Assert.Single(Elements(menu).OfType<UiList>());
        Assert.Equal("300 G", stock.SecondaryItems![stock.SelectedIndex]);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("shop-purchase", menu.ScreenId);
        menu.Navigate(MenuInput.PageRight);
        Assert.Contains("Total: 600 G", Labels(menu));
        menu.Navigate(MenuInput.Cancel);
        Assert.Empty(actions);
        Assert.Equal("ff7-shop/item/145", menu.SelectedEntry!.Id);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Right);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(new MenuAction("shop-buy", "ff7-shop/item/145", Value: "2"), Assert.Single(actions));
        Assert.Equal("shop-buy", menu.ScreenId);
    }

    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void SaleUsesNativeInventoryOrderAndConfirmsOnlyTheChosenQuantity(MenuPresentation presentation)
    {
        MenuData data = Shop();
        data.Items.Add(new() { Id = "ff7-shop/item/3", Name = "Remedy", NativeItemSlot = 0, Quantity = 1, SalePrice = 80 });
        data.Items.Add(new() { Id = "ff7-shop/item/128", Name = "Sword", CanSell = false, Quantity = 1, SalePrice = 0 });
        List<MenuAction> actions = [];
        MenuController menu = OpenShop(data, presentation, action =>
        {
            actions.Add(action);
            data.Items[0].Quantity = 0;
        });
        menu.Navigate(MenuInput.Right);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(new[] { "Remedy", "Herb" }, menu.Entries.Select(entry => entry.Label));
        menu.Navigate(MenuInput.Down);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("shop-sale", menu.ScreenId);
        menu.Navigate(MenuInput.PageRight);
        Assert.Contains("Total: 275 G", Labels(menu));
        menu.Navigate(MenuInput.Cancel);
        Assert.Empty(actions);
        Assert.Equal("ff7-shop/item/0", menu.SelectedEntry!.Id);
        menu.Navigate(MenuInput.Confirm);
        UiNumericSlider slider = Assert.Single(Elements(menu).OfType<UiNumericSlider>());
        Assert.Equal(1, slider.Value);
        Assert.Equal(12, slider.Max);
        float trackRight = slider.ValueBounds.Right - slider.ValueWidth - slider.ValueGap;
        menu.BuildView().Pointer(trackRight - 1, slider.Bounds.Y + slider.Bounds.Height / 2, true);
        Assert.Contains("Total: 300 G", Labels(menu));
        Assert.Empty(actions);
        UiElement confirm = Assert.Single(Elements(menu), element => element.Id == "shop-sale-confirm");
        menu.BuildView().Pointer(confirm.Bounds.X + confirm.Bounds.Width / 2, confirm.Bounds.Y + confirm.Bounds.Height / 2, true);
        Assert.Equal(new MenuAction("shop-sell", "ff7-shop/item/0", Value: "12"), Assert.Single(actions));
        Assert.Equal("shop-sell", menu.ScreenId);
        Assert.Equal(0, menu.SelectedIndex);
        Assert.Equal("Remedy", menu.SelectedEntry!.Label);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("sell", menu.SelectedEntry!.Id);
    }

    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void ShopPagingChangesTheSelectedDescriptionAndAnEmptySaleListRemainsCancellable(MenuPresentation presentation)
    {
        MenuData data = Shop();
        data.Items.Clear();
        for (int id = 0; id < 32; id++)
        {
            data.Items.Add(new() { Id = $"ff7-shop/materia/{id}/-1", Name = $"Materia {id}", Description = $"Help {id}", Price = 100, CanSell = false });
        }
        MenuController menu = OpenShop(data, presentation, _ => Assert.Fail("Browsing stock cannot trade."));
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.PageRight);
        Assert.True(menu.SelectedIndex > 0);
        Assert.Contains($"Help {menu.SelectedIndex}", Labels(menu));
        menu.Navigate(MenuInput.PageLeft);
        Assert.Equal(0, menu.SelectedIndex);
        menu.Navigate(MenuInput.Cancel);
        menu.Navigate(MenuInput.Right);
        menu.Navigate(MenuInput.Confirm);
        Assert.Empty(menu.Entries);
        Assert.Contains("Nothing to sell.", Labels(menu));
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("shop-sell", menu.ScreenId);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("shop", menu.ScreenId);
    }

    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void MateriaSaleRetainsSlotAndRechecksPriceBeforeDispatch(MenuPresentation presentation)
    {
        MenuData data = Shop();
        data.Items.Clear();
        data.Items.Add(new() { Id = "ff7-shop/materia/49/2", Name = "Fire", Description = "AP 32", Quantity = 1, SalePrice = 32 });
        data.Items.Add(new() { Id = "ff7-shop/materia/49/17", Name = "Fire", Description = "AP 1024", Quantity = 1, SalePrice = 1024 });
        List<MenuAction> actions = [];
        MenuController menu = OpenShop(data, presentation, actions.Add);
        menu.Navigate(MenuInput.Down);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Down);
        Assert.Contains("AP 1024", Labels(menu));
        menu.Navigate(MenuInput.Confirm);
        Assert.Contains("AP 1024", Labels(menu));
        Assert.Equal(1, Assert.Single(Elements(menu).OfType<UiNumericSlider>()).Max);
        data.Items[1].SalePrice = 1200;
        menu.Navigate(MenuInput.Confirm);
        Assert.Empty(actions);
        Assert.Equal("shop-sale", menu.ScreenId);
        Assert.Contains("Total: 1200 G", Labels(menu));
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(new MenuAction("shop-sell", "ff7-shop/materia/49/17", Value: "1"), Assert.Single(actions));
        menu.Execute(new("shop-sale-confirm"));
        Assert.Single(actions);
    }

    [Fact]
    public void SharedShopUsesOwnerCapacityAndSalePermissionWithoutChangingFf8Defaults()
    {
        MenuData data = new() { Currency = 1000 };
        data.Items.Add(new() { Id = "ff7", Name = "Original item", Quantity = 99, Price = 1, MaximumQuantity = 99, CanSell = false });
        data.Items.Add(new() { Id = "ff8", Name = "Existing item", Quantity = 99, Price = 1 });
        MenuController menu = new(() => data);
        menu.Open("shop-buy");
        Assert.False(menu.Entries.Single(entry => entry.Id == "ff7").Enabled);
        Assert.True(menu.Entries.Single(entry => entry.Id == "ff8").Enabled);
        menu.Open("shop-sell");
        Assert.Equal("ff8", Assert.Single(menu.Entries).Id);
        Assert.True(new MenuItem().CanSell);
        Assert.Equal(100, new MenuItem().MaximumQuantity);
    }

    [Fact]
    public void MateriaRowsRetainExactNativeSlotRatherThanSelectingAnotherMatchingMateria()
    {
        Ff7ShopState state = new(100, 7, Ff7ShopPhase.Interactive, 0, 0);
        Ff7ShopTransaction transaction = Ff7ShopMenuProjection.Transaction(state, new("shop-sell", "ff7-shop/materia/53/17", Value: "1"));
        Assert.Equal(new(1, Ff7ShopTransactionKind.Sell, Ff7ShopStockKind.Materia, 53, 1, 17), transaction);
        Assert.Throws<InvalidDataException>(() => Ff7ShopMenuProjection.Transaction(state, new("shop-sell", "ff7-shop/materia/53", Value: "1")));
        Assert.Throws<InvalidDataException>(() => Ff7ShopMenuProjection.Transaction(state, new("shop-sell", "item-53", Value: "1")));
    }

    private static MenuData Shop()
    {
        MenuData data = new() { Currency = 1000, Location = "Market" };
        data.SupportedActions.UnionWith(["shop-buy", "shop-sell", "ff7-shop-exit"]);
        data.Items.Add(new() { Id = "ff7-shop/item/0", NativeItemSlot = 7, Name = "Herb", Price = 50, Quantity = 12, SalePrice = 25 });
        return data;
    }

    private static MenuController OpenShop(MenuData data, MenuPresentation presentation, Action<MenuAction> dispatch)
    {
        MenuController menu = new(() => data, dispatch) { Presentation = presentation };
        menu.RegisterFf7Shop();
        menu.Open("shop");
        return menu;
    }

    private static IEnumerable<string> Labels(MenuController menu) => Elements(menu).OfType<UiLabel>().Select(label => label.Text);
    private static IEnumerable<UiElement> Elements(MenuController menu) => Descendants(menu.BuildView().Root);

    private static IEnumerable<UiElement> Descendants(UiElement element)
    {
        yield return element;
        foreach (UiElement child in element.Children.SelectMany(Descendants))
        {
            yield return child;
        }
    }
}
