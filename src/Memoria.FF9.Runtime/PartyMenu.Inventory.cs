using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class PartyMenu
{
    void System.Text.Json.Serialization.IJsonOnDeserializing.OnDeserializing()
    {
        Subcommand = -1;
    }

    // Older menus stored a cursor into a sorted item list or an equipment list ending in Off.
    private void RestoreListSelection(PartyCatalog catalog, GameProgress progress)
    {
        Subcommand = Page is PartyPage.KeyItems or PartyPage.KeyItemDetails ? 2 : 0;
        if (Action == PartyAction.Item && Page is PartyPage.Inventory or PartyPage.Target)
        {
            int[] items = Choices(catalog, progress);
            if (Cursor < items.Length)
            {
                int selected = items.OrderBy(id => catalog.Items[id].Sort).ThenBy(id => id).ElementAt(Cursor);
                Cursor = Array.IndexOf(items, selected);
            }
        }
        if (Action == PartyAction.Equipment && Page == PartyPage.Equipment)
        {
            int[] items = ChoicesFor(catalog, progress, Members(progress)[Character]);
            if (Cursor < items.Length)
            {
                if (items[Cursor] == 255)
                {
                    Page = PartyPage.Gear;
                    Subcommand = 2;
                    Cursor = 0;
                }
                else
                {
                    Cursor = Array.IndexOf(Choices(catalog, progress), items[Cursor]);
                }
            }
        }
    }

    private void HandleItemCommands(MenuInput input, PartyCatalog catalog, GameProgress progress)
    {
        switch (Page)
        {
            case PartyPage.ItemCommands:
                Subcommand = (Subcommand + 3 + input.Horizontal) % 3;
                if ((input.Buttons & Ff9Session.SpecialButton) != 0 && progress.ImportantItems.Count > 0)
                {
                    Subcommand = 2;
                    Page = PartyPage.KeyItems;
                }
                else if (input.Confirm && Choices(catalog, progress).Length > 0)
                {
                    Page = Subcommand switch
                    {
                        0 => PartyPage.Inventory,
                        1 => PartyPage.Arrange,
                        _ => PartyPage.KeyItems
                    };
                }
                Cursor = 0;
                break;
            case PartyPage.Arrange:
                Cursor = input.Move(Cursor, 2);
                if (input.Confirm)
                {
                    if (Cursor == 0)
                    {
                        int[] sorted = Choices(catalog, progress).OrderBy(id => catalog.Items[id].Sort).ThenBy(id => id).ToArray();
                        progress.Inventory = new(sorted.Select(id => new KeyValuePair<int, int>(id, progress.ItemCount(id))));
                        Page = PartyPage.ItemCommands;
                    }
                    else
                    {
                        Page = PartyPage.ArrangeSource;
                    }
                    Cursor = 0;
                }
                break;
            case PartyPage.ArrangeSource:
                Cursor = input.MoveGrid(Cursor, Choices(catalog, progress).Length);
                if (input.Confirm)
                {
                    Target = Cursor;
                    Page = PartyPage.ArrangeTarget;
                }
                break;
            case PartyPage.ArrangeTarget:
                int[] items = Choices(catalog, progress);
                Target = input.MoveGrid(Target, items.Length);
                if (input.Confirm)
                {
                    // Vacant stacks are hidden in the menu but retain their positions for the next pickup.
                    int source = progress.Inventory.IndexOf(items[Cursor]);
                    int destination = progress.Inventory.IndexOf(items[Target]);
                    if (source != destination)
                    {
                        int first = Math.Min(source, destination);
                        int last = Math.Max(source, destination);
                        var a = progress.Inventory.GetAt(first);
                        var b = progress.Inventory.GetAt(last);
                        progress.Inventory.RemoveAt(last);
                        progress.Inventory.SetAt(first, b.Key, b.Value);
                        progress.Inventory.Insert(last, a.Key, a.Value);
                    }
                    Cursor = Target;
                    Page = PartyPage.ArrangeSource;
                }
                break;
        }
    }

    private static bool CanEquip(ItemData item, PartyMember member, int slot)
    {
        return (item.Type & PartyMember.EquipmentTypes[slot]) != 0 && (item.EquipMask & (0x800 >> member.CharacterId)) != 0;
    }

    private static bool CanReturn(GameProgress progress, int item)
    {
        return item == 255 || progress.ItemCount(item) < 99;
    }

    public bool CanRemove(GameProgress progress, PartyMember member)
    {
        return !member.IsGuest && Slot != 0 && member.Equipment[Slot] != 255 && CanReturn(progress, member.Equipment[Slot]);
    }

    private static void Optimize(PartyCatalog catalog, GameProgress progress, PartyMember member, int scenario)
    {
        for (int slot = 0; slot < member.Equipment.Length; slot++)
        {
            int current = member.Equipment[slot];
            if (!CanReturn(progress, current))
            {
                continue;
            }
            int best = current;
            foreach ((int id, int count) in progress.Inventory)
            {
                ItemData item = catalog.Items[id];
                if (count > 0 && CanEquip(item, member, slot) && (best == 255 || item.Level > catalog.Items[best].Level))
                {
                    best = id;
                }
            }
            if (best != current)
            {
                ChangeEquipment(progress, member, slot, best);
            }
        }
        member.Update(catalog, initialize: false, rebuild: false, scenario);
    }
}
