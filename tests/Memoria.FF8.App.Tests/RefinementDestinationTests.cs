using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class RefinementDestinationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Full_stock_returns_to_destination_and_can_refine_for_another_character(bool pointer)
    {
        MenuData data = CreateData(false);
        List<MenuAction> applied = [];
        MenuController menu = new(() => data, action =>
        {
            applied.Add(action);
            int row = int.Parse(action.TargetId);
            data.Recipes[0] = data.Recipes[0] with { MaximumBatches = new Dictionary<int, int> { [0] = row == 0 ? 0 : 1, [1] = row == 1 ? 0 : 1 }, ResultStockByCharacter = new Dictionary<string, int> { ["character-0"] = row == 0 ? 100 : 0, ["character-1"] = row == 1 ? 100 : 0 } };
        });
        menu.Open("ability");
        Confirm(menu, pointer);
        Confirm(menu, pointer);
        Assert.Equal("ability-refine-target", menu.ScreenId);
        Assert.Contains(menu.Entries, entry => entry.Label == "Squall  0/100");
        Confirm(menu, pointer);
        Assert.Equal("ability-refine", menu.ScreenId);
        Confirm(menu, pointer);
        Assert.Equal("ability-refine-target", menu.ScreenId);
        Assert.False(menu.Entries[0].Enabled);
        Assert.Equal("Squall  100/100", menu.Entries[0].Label);
        menu.SelectEntry(menu.ScreenId, "character-1");
        Confirm(menu, pointer);
        Confirm(menu, pointer);
        Assert.Equal(new[] { "0", "1" }, applied.Select(action => action.TargetId));
        Assert.All(applied, action => Assert.Equal("1", action.Value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Exhausted_recipe_or_all_full_recipients_returns_to_recipe_list(bool lastIngredient)
    {
        MenuData data = CreateData(false);
        MenuController menu = new(() => data, _ =>
        {
            if (lastIngredient)
            {
                data.Recipes.Clear();
            }
            else
            {
                data.Recipes[0] = data.Recipes[0] with { MaximumBatches = new Dictionary<int, int> { [0] = 0, [1] = 0 } };
            }
        });
        menu.Open("ability");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("ability-recipes", menu.ScreenId);
        Assert.NotNull(menu.BuildView());
        if (lastIngredient)
        {
            Assert.Empty(menu.Entries);
        }
        else
        {
            Assert.All(menu.Entries, entry => Assert.False(entry.Enabled));
        }
    }

    [Fact]
    public void Quantity_uses_only_the_chosen_characters_capacity()
    {
        MenuData data = CreateData(false);
        data.Recipes[0] = data.Recipes[0] with { ResultQuantity = 5, MaximumBatches = new Dictionary<int, int> { [0] = 2, [1] = 7 }, OutputCapacity = new Dictionary<int, int> { [0] = 8, [1] = 34 }, ResultStockByCharacter = new Dictionary<string, int> { ["character-0"] = 92, ["character-1"] = 66 } };
        MenuController menu = new(() => data);
        menu.Open("ability");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("ability-refine", menu.ScreenId);
        Assert.True(menu.Entries.Single(entry => entry.Id == "2").Enabled);
        Assert.False(menu.Entries.Single(entry => entry.Id == "5").Enabled);
        Assert.Contains("receive 8 Curaga", menu.Entries.Single(entry => entry.Id == "2").Help);
        menu.Navigate(MenuInput.Cancel);
        menu.SelectEntry(menu.ScreenId, "character-1");
        menu.Navigate(MenuInput.Confirm);
        Assert.True(menu.Entries.Single(entry => entry.Id == "7").Enabled);
        Assert.Contains("receive 34 Curaga", menu.Entries.Single(entry => entry.Id == "7").Help);
    }

    [Fact]
    public void Shared_stock_skips_recipient_and_returns_to_recipes_after_refinement()
    {
        MenuData data = CreateData(true);
        List<MenuAction> applied = [];
        MenuController menu = new(() => data, applied.Add);
        menu.Open("ability");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("ability-refine", menu.ScreenId);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("ability-recipes", menu.ScreenId);
        Assert.Equal("0", Assert.Single(applied).TargetId);
    }

    private static void Confirm(MenuController menu, bool pointer)
    {
        if (pointer)
        {
            UiView view = menu.BuildView();
            view.Resize(view.DesignWidth, view.DesignHeight);
            view.Draw(new BattleUiTests.TestCanvas(), new UiTheme());
            UiList commands = Assert.Single(Descendants(view.Root).OfType<UiList>(), list => list.Id == "commands");
            float x = commands.Bounds.X + commands.Bounds.Width / 2;
            float y = commands.Bounds.Y + commands.RowHeight * (menu.SelectedIndex + 0.5f);
            view.Pointer(x, y, false);
            view.Pointer(x, y, true);
        }
        else
        {
            menu.Navigate(MenuInput.Confirm);
        }
        Assert.NotNull(menu.BuildView());
    }

    private static IEnumerable<UiElement> Descendants(UiElement element)
    {
        yield return element;
        foreach (UiElement child in element.Children.SelectMany(Descendants))
        {
            yield return child;
        }
    }

    private static MenuData CreateData(bool shared)
    {
        MenuData data = new() { SharedMagicStock = shared };
        data.Characters.Add(new MenuCharacter { Id = "character-0", Name = "Squall", InParty = true });
        data.Characters.Add(new MenuCharacter { Id = "character-1", Name = "Zell", InParty = true });
        data.Recipes.Add(new MenuRecipe("tent", "L Mag-RF", "item-tent", 1, "magic-curaga", "Curaga", 100) { NativeAbility = 97, NativeRecipeIndex = 0, NativeKind = 0, IngredientName = "Tent", IngredientStock = 2, MaximumBatches = new Dictionary<int, int> { [0] = 1, [1] = 1 } });
        data.SupportedActions.Add("native-refine");
        return data;
    }
}
