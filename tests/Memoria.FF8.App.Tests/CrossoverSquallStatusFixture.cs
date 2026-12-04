using System.Globalization;
using System.Text.Json;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

internal static class CrossoverSquallStatusFixture
{
    internal static byte[] EquipmentRule(byte weapon, int amount)
    {
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            equipmentStatBonuses = new[] { new { characterId = 0, weaponId = weapon, stat = "HitPoints", amount } }
        });
    }

    internal static int ReadMaxHp(Ff7Scene scene)
    {
        Ff7Session session = Assert.IsType<Ff7Session>(scene.Session);
        Assert.Null(scene.ActivePlayerMenu);
        Assert.Null(session.Host.PendingStoryPlayerMenu);
        Assert.True(session.CanUsePlayerMenu, "The FFVII save must admit the player menu at the saved boundary.");
        Assert.NotNull(session.GuestFieldVitals);
        Assert.Contains(0, session.GuestFieldVitals.StoryCharacters);

        GameTime time = new();
        scene.Update(time, default);
        scene.Update(time, new KeyboardState(Keys.V));
        MenuController menu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        try
        {
            menu.SelectEntry("main", "status");
            menu.Navigate(MenuInput.Confirm);
            menu.SelectEntry("ff7-status", "ff7-character/0");
            UiView view = menu.BuildView();
            view.Resize(960, 720);
            string label = menu.SystemText("ff7.sheet.max-hp", "Max HP");
            UiGrid table = Assert.Single(Descendants(view.Root).OfType<UiGrid>(), grid => grid.Children.OfType<UiLabel>().Any(cell => cell.Text == label));
            UiLabel caption = Assert.Single(table.Children.OfType<UiLabel>(), cell => cell.Text == label);
            UiLabel value = Assert.Single(table.Children.OfType<UiLabel>(), cell => cell.GridRow == caption.GridRow && cell.GridColumn == 1);
            return int.Parse(value.Text, CultureInfo.CurrentCulture);
        }
        finally
        {
            menu.Execute(new("ff7-close"));
            scene.Update(time, default);
            Assert.Null(scene.ActivePlayerMenu);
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
