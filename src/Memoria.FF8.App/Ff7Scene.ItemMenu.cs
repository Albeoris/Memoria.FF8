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
        MenuItem[] items = menu.Data.Items.ToArray();
        static int Id(MenuItem item) => int.Parse(item.Id.AsSpan("ff7-item/".Length), CultureInfo.InvariantCulture);
        if (action.Kind == "ff7-item-swap")
        {
            int from = Array.FindIndex(items, item => item.Id == movingItem);
            int to = Array.FindIndex(items, item => item.Id == action.SubjectId);
            if (from < 0 || to < 0)
            {
                menu.SetActionSound(MenuSound.Error);
                return;
            }
            (items[from], items[to]) = (items[to], items[from]);
        }
        else
        {
            items = action.SubjectId switch
            {
                "type" => items.OrderBy(Id).ToArray(),
                "name" => items.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray(),
                "most" => items.OrderByDescending(item => item.Quantity).ToArray(),
                "least" => items.OrderBy(item => item.Quantity).ToArray(),
                _ => throw new ArgumentOutOfRangeException(nameof(action))
            };
        }
        if (!session.TryArrangeMenuItems(items.Select(Id).ToArray()))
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
