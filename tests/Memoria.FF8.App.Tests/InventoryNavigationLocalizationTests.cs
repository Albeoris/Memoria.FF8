using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class InventoryNavigationLocalizationTests
{
    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void MagicCommandsKeepCatalogLabelsAndAvailabilityAfterEnteringUse(MenuPresentation presentation)
    {
        MenuData data = new() { SharedMagicStock = true };
        data.Characters.Add(new MenuCharacter { Id = "zell", Name = "Zell", InParty = true });
        data.Magic.Add(new MenuMagic { Id = "z", CharacterId = "zell", Name = "Зета", Quantity = 1 });
        data.Magic.Add(new MenuMagic { Id = "a", CharacterId = "zell", Name = "Альфа", Quantity = 1 });
        MenuController menu = new(() => data) { Presentation = presentation };
        Dictionary<string, string> translations = new()
        {
            [SystemTextCatalog.Key("ui.register.entry.help.use")] = "Использовать",
            [SystemTextCatalog.Key("ui.register.entry.help.stock")] = "В запас",
            [SystemTextCatalog.Key("ui.register.entry.label.exchange")] = "Обмен",
            [SystemTextCatalog.Key("ui.register.entry.help.rearrange")] = "Переставить"
        };
        menu.ConnectLocalizationText((key, original) => translations.GetValueOrDefault(key, original));
        menu.Open("magic");
        UiList rootStrip = Assert.IsType<UiList>(menu.BuildView().FocusedElement);
        Assert.Equal(new[] { "Использовать", "В запас", "Обмен", "Переставить" }, rootStrip.Items);

        UiView rootView = menu.BuildView();
        AssertStrip(rootView, "commands");
        Click(rootView, rootStrip, 2);
        Assert.Equal("magic", menu.ScreenId);
        Assert.False(rootStrip.EnabledItems[2]);
        menu.SelectEntry("magic", "magic-use");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("magic-use", menu.ScreenId);
        UiView view = menu.BuildView();
        Assert.Equal("commands", view.FocusedElement?.Id);
        UiList activeStrip = AssertStrip(view, "inventory-navigation");
        Assert.False(activeStrip.EnabledItems[2]);
        Click(view, activeStrip, 2);
        Assert.Equal("magic-use", menu.ScreenId);
        Assert.Equal(new[] { "Зета", "Альфа" }, data.Magic.Select(spell => spell.Name));
        view = menu.BuildView();
        activeStrip = AssertStrip(view, "inventory-navigation");
        Click(view, activeStrip, 3);
        Assert.Equal("magic-use", menu.ScreenId);
        Assert.Equal(new[] { "Альфа", "Зета" }, data.Magic.Select(spell => spell.Name));
        AssertStrip(menu.BuildView(), "inventory-navigation");
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("magic", menu.ScreenId);
        AssertStrip(menu.BuildView(), "commands");
        menu.Open("magic-target");
        AssertStrip(menu.BuildView(), "inventory-navigation");

        UiList AssertStrip(UiView current, string id)
        {
            UiList strip = Assert.Single(Descendants(current.Root).OfType<UiList>(), list => list.Id == id && list.Orientation == UiOrientation.Horizontal);
            Assert.Equal(rootStrip.Items, strip.Items);
            Assert.Equal(rootStrip.EnabledItems, strip.EnabledItems);
            UiTheme theme = menu.CreateTheme();
            BattleUiTests.TestCanvas canvas = new();
            current.Draw(canvas, theme);
            for (int index = 0; index < strip.Items.Count; index++)
            {
                var draw = Assert.Single(canvas.TextDraws, draw => draw.Text == strip.Items[index]);
                Assert.Equal(strip.EnabledItems[index] ? theme.Foreground : theme.Muted, draw.Color);
            }
            return strip;
        }

        static void Click(UiView current, UiList strip, int index)
        {
            float x = strip.Bounds.X + strip.Bounds.Width * (index + 0.5f) / strip.Items.Count;
            float y = strip.Bounds.Y + strip.Bounds.Height / 2;
            current.Pointer(x, y, false);
            current.Pointer(x, y, true);
        }
    }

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
