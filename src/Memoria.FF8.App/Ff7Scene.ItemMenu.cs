using System.Globalization;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private string? movingItem;

    private void RegisterItemCommands(MenuController menu)
    {
        menu.Register(new()
        {
            Id = "ff7-item-commands",
            Title = "Item",
            TitleText = controller => controller.SystemText("ff7.menu.items", "Item"),
            Help = "Select a command.",
            Entries = controller =>
            [
                new("use", controller.SystemText("ff7.items.use", "Use"), controller.SystemText("ff7.items.choose", "Choose an item to use, or browse the inventory."), "ff7-items"),
                new("arrange", controller.SystemText("ff7.items.arrange", "Arrange"), controller.SystemText("ff7.items.arrange.help", "Change the order of items."), "ff7-arrange", Enabled: controller.Data.Items.Count > 1),
                new("key", controller.SystemText("ff7.items.key", "Key items"), controller.SystemText("ff7.items.key.help", "View key items."), "ff7-key-items")
            ],
            BuildContent = (controller, panel) => panel.Children.Add(controller.BuildFf7Items())
        });
        menu.Register(new()
        {
            Id = "ff7-key-items",
            Title = "Key items",
            TitleText = controller => controller.SystemText("ff7.items.key", "Key items"),
            Help = "View key items.",
            Entries = ReadKeyItems,
            BuildContent = (controller, panel) => panel.Children.Add(controller.BuildFf7Items())
        });
        menu.Register(new()
        {
            Id = "ff7-arrange",
            Title = "Arrange",
            TitleText = controller => controller.SystemText("ff7.items.arrange", "Arrange"),
            Help = "Change the order of items.",
            Entries = controller =>
            [
                new("move", controller.SystemText("ff7.items.move", "Customize"), controller.SystemText("ff7.items.move.help", "Choose two items to swap."), "ff7-item-move"),
                new("field", controller.SystemText("ff7.items.field", "Field"), controller.SystemText("ff7.items.field.help", "Put field items first."), Action: new("ff7-item-sort", "field")),
                new("battle", controller.SystemText("ff7.items.battle", "Battle"), controller.SystemText("ff7.items.battle.help", "Put battle items first."), Action: new("ff7-item-sort", "battle")),
                new("throw", controller.SystemText("ff7.items.throw", "Throw"), controller.SystemText("ff7.items.throw.help", "Put throwable items first."), Action: new("ff7-item-sort", "throw")),
                new("type", controller.SystemText("ff7.items.type", "Type"), controller.SystemText("ff7.items.type.help", "Sort by item type."), Action: new("ff7-item-sort", "type")),
                new("name", controller.SystemText("ff7.items.name", "Name"), controller.SystemText("ff7.items.name.help", "Sort by name."), Action: new("ff7-item-sort", "name")),
                new("most", controller.SystemText("ff7.items.most", "Most"), controller.SystemText("ff7.items.most.help", "Put larger stacks first."), Action: new("ff7-item-sort", "most")),
                new("least", controller.SystemText("ff7.items.least", "Least"), controller.SystemText("ff7.items.least.help", "Put smaller stacks first."), Action: new("ff7-item-sort", "least"))
            ],
            BuildContent = (controller, panel) => panel.Children.Add(controller.BuildFf7Items())
        });
        foreach (string screen in new[] { "ff7-item-move", "ff7-item-swap" })
        {
            menu.Register(new()
            {
                Id = screen,
                Title = "Arrange",
                TitleText = controller => controller.SystemText("ff7.items.arrange", "Arrange"),
                Help = "Choose two items to swap.",
                Entries = controller => controller.Data.Items.Select(item => new MenuEntry(item.Id, item.Name, item.Description, Action: new(screen, item.Id))).ToArray(),
                BuildContent = (controller, panel) => panel.Children.Add(controller.BuildFf7Items(screen == "ff7-item-swap" ? movingItem : null))
            });
        }
    }

    private IReadOnlyList<MenuEntry> ReadKeyItems(MenuController menu)
    {
        var kernel = MenuResources.KernelText;
        IReadOnlyList<string> names = kernel.ReadSection(15);
        IReadOnlyList<string> descriptions = kernel.ReadSection(7);
        MenuEntry[] items = Session!.ReadKeyItems().Where(id => id < names.Count && !string.IsNullOrWhiteSpace(names[id]))
            .Select(id => new MenuEntry("key-" + id, names[id], descriptions[id])).ToArray();
        return items.Length != 0 ? items : [new("empty", menu.SystemText("ff7.items.empty", "Inventory is empty"), menu.SystemText("ff7.items.key.help", "View key items."), Enabled: false)];
    }

    private void ArrangeFieldItems(MenuController menu, Ff7Session session, MenuAction action)
    {
        if (action.Kind == "ff7-item-move")
        {
            movingItem = action.SubjectId;
            menu.Push("ff7-item-swap");
            menu.SelectEntry("ff7-item-swap", movingItem);
            return;
        }
        static int Id(string item) => int.Parse(item.AsSpan("ff7-item/".Length), CultureInfo.InvariantCulture);
        bool applied = action.Kind == "ff7-item-swap"
            ? movingItem is not null && session.TrySwapMenuItems(Id(movingItem), Id(action.SubjectId))
            : session.TrySortMenuItems(action.SubjectId switch
            {
                "field" => Ff7ItemOrder.Field,
                "battle" => Ff7ItemOrder.Battle,
                "throw" => Ff7ItemOrder.Throw,
                "type" => Ff7ItemOrder.Type,
                "name" => Ff7ItemOrder.Name,
                "most" => Ff7ItemOrder.Most,
                "least" => Ff7ItemOrder.Least,
                _ => throw new ArgumentOutOfRangeException(nameof(action))
            });
        if (!applied)
        {
            menu.SetActionSound(MenuSound.Error);
            return;
        }
        menu.InvalidateLiveData();
        menu.BackCore(playSound: false);
        if (action.Kind == "ff7-item-swap")
        {
            menu.SelectEntry("ff7-item-move", movingItem!);
            movingItem = null;
        }
    }
}
