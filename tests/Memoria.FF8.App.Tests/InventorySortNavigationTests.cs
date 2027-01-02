using System.Text.Json;
using Memoria.FF8.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class InventorySortNavigationTests
{
    [Theory]
    [InlineData("item-use", "commands")]
    [InlineData("item", "inventory-preview")]
    [Trait("Category", "GameplayRegression")]
    public void SortDispatchesLiveActionAndRefreshesInventoryOnCurrentPage(string screen, string inventoryId)
    {
        MenuData original = CreateInventory("Zeta", "Alpha");
        MenuData sorted = CreateInventory("Alpha", "Zeta");
        MenuData current = original;
        List<MenuAction> requests = [];
        MenuController controller = new(() => current, action =>
        {
            requests.Add(action);
            current = sorted;
        });
        controller.Open(screen);
        UiView view = controller.BuildView();
        view.Resize(960, 672);
        Assert.Equal(new[] { "Zeta", "Alpha" }, Inventory(view, inventoryId).Items);

        if (screen == "item-use")
        {
            UiList header = Assert.Single(Descendants(view.Root).OfType<UiList>(), list => list.Id == "inventory-navigation");
            int index = header.Items.IndexOf("Sort");
            float width = header.Bounds.Width / header.Items.Count;
            view.Pointer(header.Bounds.X + width * (index + 0.5f), header.Bounds.Y + header.Bounds.Height / 2, true);
        }
        else
        {
            controller.Navigate(MenuInput.Right);
            controller.Navigate(MenuInput.Right);
            Assert.Equal("sort", controller.SelectedEntry?.Id);
            controller.Navigate(MenuInput.Confirm);
        }

        Assert.Equal("item-sort", Assert.Single(requests).Kind);
        Assert.Equal(screen, controller.ScreenId);
        Assert.Same(sorted, controller.Data);
        Assert.Empty(controller.Message);
        Assert.Equal(new[] { "Alpha", "Zeta" }, Inventory(controller.BuildView(), inventoryId).Items);
    }

    [Fact]
    public void LiveProjectionKeepsSavedOrderUntilExplicitSort()
    {
        NativeItemStock[] items = Enumerable.Repeat(new NativeItemStock(0, 0), NativeEconomy.ItemSlotCount).ToArray();
        items[0] = new(190, 2);
        items[2] = new(7, 1);
        NativeEconomy economy = new()
        {
            Version = 1,
            Rule = NativeEconomy.InitializationRule,
            InitOutSha256 = new string('A', 64),
            Items = items,
            Gil = 0,
            PastGil = 0,
            EventBankGil72 = 0,
            EventBankPastGil76 = 0
        };
        GameState state = new() { Scene = SceneKind.Field, Economy = economy };

        MenuData before = LiveMenuData.Build(state);
        MenuData after = LiveMenuData.Build(state with { Economy = economy.SortItems() });

        Assert.Contains("item-sort", before.SupportedActions);
        Assert.Equal(new[] { "item-190", "item-7" }, before.Items.Select(item => item.Id));
        Assert.Equal(new[] { "item-7", "item-190" }, after.Items.Select(item => item.Id));
        Assert.Equal(new[] { 1, 2 }, after.Items.Select(item => item.Quantity));
        Assert.Equal((byte)190, state.Economy.Items[0].ItemId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Category", "GameplayRegression")]
    public void BattleOrderPagesIncludeZeroStockAndRestoreMixedRanksWithoutMovingInventory(bool pointer)
    {
        NativeEconomy economy = ExtendedInventory();
        NativeItemStock[] stock = economy.Items.ToArray();
        NativeMenuRules rules = new() { ArrangeExtendedBattleItems = true };
        byte[] extras = [199, 201];
        MenuData Project()
        {
            MenuData data = new() { MenuRules = rules };
            BattleItemArrangementMenu.Populate(data, economy, extras, id => $"Item {id}", _ => null);
            return data;
        }

        MenuController controller = new(Project, action => economy = BattleItemArrangementMenu.Apply(economy, rules, extras, action));
        controller.Open("item");
        controller.BuildView().Resize(960, 672);
        controller.Navigate(MenuInput.Left);
        Assert.Equal("item-battle-order", controller.SelectedEntry?.Id);
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal("item-battle-order", controller.ScreenId);
        UiView view = controller.BuildView();
        view.Resize(960, 672);
        UiList list = Inventory(view, "commands");
        Assert.Equal(4, list.EffectivePageSize);
        Assert.Equal(9, list.PageCount);
        Assert.Equal("0", list.SecondaryItems![1]);
        if (pointer)
        {
            view.Pointer(list.Bounds.X + 12, list.Bounds.Bottom - 8, true);
        }
        else
        {
            controller.Navigate(MenuInput.Left);
        }
        Assert.Equal("199", controller.SelectedEntry?.Id);
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal("item-battle-position", controller.ScreenId);
        controller.BuildView().Resize(960, 672);
        Assert.Equal("199", controller.SelectedEntry?.Id);
        controller.Navigate(pointer ? MenuInput.PageRight : MenuInput.Right);
        Assert.Equal("1", controller.SelectedEntry?.Id);
        controller.Navigate(MenuInput.Confirm);
        Assert.Equal("item-battle-order", controller.ScreenId);
        Assert.Equal("199", controller.Entries[0].Id);
        Assert.Equal(stock, economy.Items);
        Assert.Equal((byte)1, economy.ExtendedBattleItemPositions![0]);
        Assert.Equal((byte)34, economy.ExtendedBattleItemPositions[2]);
        Assert.Equal((byte)31, economy.ItemOrder![0]);
        Assert.Equal((byte)0, economy.ItemOrder[1]);
        string json = JsonSerializer.Serialize(GameplaySaveEconomy.Capture(economy));
        NativeEconomy restored = JsonSerializer.Deserialize<GameplaySaveEconomy>(json)!.Restore(ExtendedInventory());
        Assert.Equal(stock, restored.Items);
        Assert.Equal(NativeBattleItemStockRules.Arrangement(economy, extras).ToArray(), NativeBattleItemStockRules.Arrangement(restored, extras).ToArray());
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void BattleOrderRequiresTheSelectedRuleAndKeepsEarlierSavesInTheirSavedRankOrder()
    {
        NativeEconomy economy = ExtendedInventory();
        NativeMenuRules rules = new() { ArrangeExtendedBattleItems = true };
        MenuData disabled = new();
        BattleItemArrangementMenu.Populate(disabled, economy, [199], _ => null, _ => null);
        Assert.Empty(disabled.BattleItemRows);
        Assert.DoesNotContain(BattleItemArrangementMenu.Exchange, disabled.SupportedActions);
        Assert.Throws<InvalidOperationException>(() => BattleItemArrangementMenu.Apply(economy, NativeMenuRules.Original, [199], new(BattleItemArrangementMenu.Exchange, "1", "199")));
        Assert.Throws<InvalidOperationException>(() => BattleItemArrangementMenu.Apply(economy, rules, [199, 215], new(BattleItemArrangementMenu.Exchange, "2", "3")));
        NativeEconomy swapped = BattleItemArrangementMenu.Apply(economy, rules, [199, 215], new(BattleItemArrangementMenu.Exchange, "1", "2"));
        string json = JsonSerializer.Serialize(GameplaySaveEconomy.Capture(swapped with { ExtendedBattleItemPositions = null }));
        Assert.DoesNotContain("ExtendedBattleItemPositions", json);
        NativeEconomy restored = JsonSerializer.Deserialize<GameplaySaveEconomy>(json)!.Restore(economy);
        Assert.Equal(new byte[] { 2, 1, 199, 215 }, NativeBattleItemStockRules.Arrangement(restored, [215, 199]).Where(item => item is 1 or 2 or 199 or 215));
        Assert.Throws<InvalidDataException>(() => (economy with { ExtendedBattleItemPositions = [1, 1, .. new byte[14]] }).Validate());
    }

    private static NativeEconomy ExtendedInventory()
    {
        NativeItemStock[] slots = Enumerable.Repeat(new NativeItemStock(0, 0), NativeEconomy.ExtendedItemSlotCount).ToArray();
        slots[4] = new(1, 3);
        slots[12] = new(199, 2);
        return new()
        {
            Version = 1,
            Rule = NativeEconomy.InitializationRule,
            InitOutSha256 = new string('A', 64),
            Items = slots,
            ItemOrder = Enumerable.Range(0, 32).Select(index => (byte)index).ToArray(),
            Gil = 0,
            PastGil = 0,
            EventBankGil72 = 0,
            EventBankPastGil76 = 0
        };
    }

    private static MenuData CreateInventory(params string[] names)
    {
        MenuData data = new();
        data.SupportedActions.Add("item-sort");
        foreach (string name in names)
        {
            data.Items.Add(new MenuItem { Id = name, Name = name, Quantity = 1 });
        }
        return data;
    }

    private static UiList Inventory(UiView view, string id)
    {
        return Assert.Single(Descendants(view.Root).OfType<UiList>(), list => list.Id == id);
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
