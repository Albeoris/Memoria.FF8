using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class Ff7MenuInputTests
{
    [Theory]
    [InlineData(MenuPresentation.Classic, false)]
    [InlineData(MenuPresentation.Vector, false)]
    [InlineData(MenuPresentation.Classic, true)]
    [InlineData(MenuPresentation.Vector, true)]
    public void ShopShouldersChangeQuantityByTenOncePerPress(MenuPresentation presentation, bool selling)
    {
        MenuData data = Stock();
        List<MenuAction> transactions = [];
        MenuController menu = new(() => data, transactions.Add) { Presentation = presentation };
        menu.RegisterFf7Shop();
        menu.Open(selling ? "shop-sell" : "shop-buy");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(selling ? "shop-sale" : "shop-purchase", menu.ScreenId);
        MenuInputDriver driver = new(menu);
        driver.Update(Buttons.RightShoulder);
        driver.Update(Buttons.RightShoulder);
        Assert.Equal("Quantity   11", menu.Entries[0].Label);
        driver.Update(Buttons.LeftShoulder);
        Assert.Equal("Quantity   1", menu.Entries[0].Label);
        driver.Update(Buttons.RightShoulder, Keys.PageDown);
        Assert.Empty(transactions);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(new MenuAction(selling ? "shop-sell" : "shop-buy", data.Items[0].Id, Value: "11"), Assert.Single(transactions));
    }

    [Theory]
    [InlineData("shop-buy")]
    [InlineData("shop-sell")]
    [InlineData("ff7-items")]
    [InlineData("ff7-key-items")]
    [InlineData("ff7-item-move")]
    [InlineData("ff7-item-swap")]
    [InlineData("ff7-magic-character")]
    [InlineData("ff7-materia-stock")]
    [InlineData("ff7-equip-choice")]
    public void ListPagingAndWheelFollowTheVisibleSelectionWithoutActivating(string screen)
    {
        MenuData data = Stock();
        MenuCharacter member = new() { Id = "caster", Name = "Caster", InParty = true };
        data.Characters.Add(member);
        MenuController menu = new(() => data, _ => Assert.Fail("Browsing must not dispatch actions."));
        menu.RegisterFf7Shop();
        if (screen.StartsWith("ff7-", StringComparison.Ordinal))
        {
            menu.Register(new()
            {
                Id = screen,
                Title = "List",
                Help = "Browse",
                Entries = _ => data.Items.Select(item => new MenuEntry(item.Id, item.Name, item.Description)).ToArray(),
                BuildContent = (controller, panel) => panel.Children.Add(screen switch
                {
                    "ff7-magic-character" => controller.BuildFf7Magic(member, data.Items.Select(item => (item.Name, (ushort)1)).ToArray(), ""),
                    "ff7-materia-stock" => controller.BuildFf7Materia(member, "", "", [], 0, ""),
                    "ff7-equip-choice" => controller.BuildFf7CharacterSheet(new(member, [])),
                    _ => controller.BuildFf7Items()
                })
            });
        }
        menu.Open(screen);
        MenuInputDriver driver = new(menu);
        driver.Update(Buttons.RightShoulder);
        Assert.True(menu.SelectedIndex > 1);
        Assert.StartsWith(data.Items[menu.SelectedIndex].Name, Commands().Items[menu.SelectedIndex]);
        driver.Update(Buttons.LeftShoulder);
        Assert.Equal(0, menu.SelectedIndex);
        UiRect bounds = Commands().Bounds;
        menu.HandleMenuWheel((int)(bounds.X + 3), (int)(bounds.Y + 3), -120);
        Assert.Equal(1, menu.SelectedIndex);
        Assert.Equal(data.Items[1].Name, menu.SelectedEntry!.Label);
        Assert.Equal(screen, menu.ScreenId);

        UiList Commands()
        {
            UiView view = menu.BuildView();
            view.ToDesignPoint(0, 0);
            return Assert.IsType<UiList>(view.FocusedElement);
        }
    }

    [Fact]
    public void FocusedStatusPagesScrollTheDetailsAndKeepTheSelectedCharacter()
    {
        MenuData data = new();
        data.Characters.Add(new() { Id = "first", InParty = true, Name = "First" });
        data.Characters.Add(new() { Id = "second", InParty = true, Name = "Second" });
        Ff7CharacterSheetRow[] rows = Enumerable.Range(1, 60).Select(id => new Ff7CharacterSheetRow($"row-{id}", $"Stat {id}", "1")).ToArray();
        MenuController menu = new(() => data);
        Ff7Scene.RegisterStatusMenu(menu, member => new(member, [new("stats", "Stats", rows)]));
        menu.Open("ff7-status");
        menu.Navigate(MenuInput.FocusRight);
        UiScrollPanel details = Assert.IsType<UiScrollPanel>(menu.BuildView().FocusedElement);
        MenuInputDriver driver = new(menu);
        driver.Update(Buttons.RightShoulder);
        Assert.True(details.Offset > 0);
        Assert.Same(details, menu.BuildView().FocusedElement);
        driver.Update(Buttons.LeftShoulder);
        Assert.Equal(0, details.Offset);
        Assert.Equal("first", menu.SelectedEntry!.Id);
    }

    private static MenuData Stock()
    {
        MenuData data = new() { Currency = 1000 };
        data.SupportedActions.UnionWith(["shop-buy", "shop-sell"]);
        for (int id = 0; id < 48; id++)
        {
            data.Items.Add(new() { Id = $"ff7-shop/item/{id}", Name = $"Item {id}", Description = $"Help {id}", Quantity = 30, NativeItemSlot = id, Price = 2, SalePrice = 1 });
        }
        return data;
    }

    private sealed class MenuInputDriver(MenuController menu)
    {
        private readonly KeyboardInput keyboard = new();
        private bool pointerPressed;
        private int frame;

        public void Update(Buttons button, params Keys[] keys)
        {
            if (frame == 0)
            {
                keyboard.Read(default, new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, Buttons.None), true);
            }
            GamePadState pad = new(Vector2.Zero, Vector2.Zero, 0, 0, button);
            KeyboardState state = new(keys);
            HostMenuInput input = new(keyboard, keyboard.Read(state, pad, true), state, pad, default, true, ++frame, 0);
            input.Update(menu, ref pointerPressed, null);
        }
    }
}
