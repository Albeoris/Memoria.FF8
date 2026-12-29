using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class PartyMenu
{
    [System.Text.Json.Serialization.JsonInclude]
    private bool CurrentListOrder { get; set; } = true;

    void System.Text.Json.Serialization.IJsonOnDeserializing.OnDeserializing()
    {
        Subcommand = -1;
        CurrentListOrder = false;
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
    }

    private void RestoreEquipmentSelection(PartyCatalog catalog, GameProgress progress, bool hadOffEntry)
    {
        PartyMember member = Members(progress)[Character];
        // Prior orderings used the command preset's character and omitted spare copies.
        IEnumerable<int> previous = EquipmentChoices(catalog, progress, member.CharacterId, member.Equipment[Slot], includeCopies: false);
        if (!hadOffEntry)
        {
            previous = previous.Where(id => id != 255).OrderBy(id => catalog.Items[id].Level).ThenBy(id => id);
        }
        int selected = previous.Skip(Cursor).FirstOrDefault(-1);
        if (selected == -1)
        {
            if (Cursor != 0)
            {
                throw new InvalidDataException("Invalid equipment selection.");
            }
            return;
        }
        if (selected == 255)
        {
            Page = PartyPage.Gear;
            Subcommand = 2;
            Cursor = 0;
        }
        else
        {
            Cursor = Array.IndexOf(Choices(catalog, progress), selected);
            if (Cursor < 0)
            {
                // A preset may have offered an incompatible item. Return to the part without applying it.
                Page = PartyPage.Gear;
                Cursor = 0;
            }
        }
    }

    private const int KeyItemLimit = 80;
    private const int GysahlGreens = 251;
    private const int ChocoboCallDuration = 3 * Ff9Session.FieldTicksPerSecond / 2;
    public int ChocoboCallTicks { get; set; }

    public static bool HasKeyItems(GameProgress progress) => progress.ImportantItems.Any(id => (uint)id < KeyItemLimit);

    private static int[] KeyItems(GameProgress progress)
    {
        return progress.ImportantItems.Where(id => (uint)id < KeyItemLimit).Order().DefaultIfEmpty(-1).ToArray();
    }

    private int UseSelectedItem(int id, PartyCatalog catalog, GameProgress progress, PartyMember target)
    {
        return TryUseOwnedItem(id, catalog, progress, target) ? FinishItemUse(id, progress) : 102;
    }

    private int FinishItemUse(int id, GameProgress progress)
    {
        if (progress.ItemCount(id) == 0)
        {
            Lists.SpentItems.Add(id);
            Page = PartyPage.Inventory;
        }
        return 106;
    }

    private void HandleItemCommands(MenuInput input, PartyCatalog catalog, GameProgress progress)
    {
        switch (Page)
        {
            case PartyPage.ItemCommands:
                if (Subcommand == 2 && input.Horizontal != 0)
                {
                    Lists.SpentItems.Clear();
                }
                Subcommand = (Subcommand + 3 + input.Horizontal) % 3;
                if ((input.Buttons & Ff9Session.SpecialButton) != 0 && HasKeyItems(progress))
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
                Cursor = Page switch
                {
                    PartyPage.Inventory => Math.Min(Lists.Item, Choices(catalog, progress).Length - 1),
                    PartyPage.KeyItems => Math.Min(Lists.KeyItem, KeyItems(progress).Length - 1),
                    _ => 0
                };
                break;
            case PartyPage.Arrange:
                Cursor = input.Move(Cursor, 2);
                if (input.Confirm)
                {
                    if (Cursor == 0)
                    {
                        Lists.SpentItems.Clear();
                        Lists.Item = 0;
                        int[] sorted = Choices(catalog, progress).OrderBy(id => catalog.Items[id].Sort).ThenBy(id => id).ToArray();
                        progress.Inventory = new(sorted.Select(id => new KeyValuePair<int, int>(id, progress.ItemCount(id))));
                        Page = PartyPage.ItemCommands;
                    }
                    else
                    {
                        Page = PartyPage.ArrangeSource;
                    }
                    Cursor = Page == PartyPage.ArrangeSource ? Math.Min(Lists.Item, Choices(catalog, progress).Length - 1) : 0;
                }
                break;
            case PartyPage.ArrangeSource:
                Cursor = MoveCell(input, Cursor, Choices(catalog, progress).Length, ItemPageSize);
                if (input.Confirm)
                {
                    Target = Cursor;
                    Page = PartyPage.ArrangeTarget;
                }
                break;
            case PartyPage.ArrangeTarget:
                int[] items = Choices(catalog, progress);
                Target = MoveCell(input, Target, items.Length, ItemPageSize);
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

    private static IEnumerable<int> OwnedItems(GameProgress progress)
    {
        return progress.Inventory.Keys.Where(id => id is >= 0 and < 255 && progress.ItemCount(id) > 0);
    }

    internal static int EquipmentCharacter(PartyCatalog catalog, PartyMember member)
    {
        return catalog.SlotCharacters[member.Slot][(member.Category >> 4) & 1];
    }

    internal static bool CanEquip(ItemData item, int character, int slot)
    {
        return (item.Type & PartyMember.EquipmentTypes[slot]) != 0 && (item.EquipMask & (0x800 >> character)) != 0;
    }

    private IEnumerable<int> EquipmentChoices(PartyCatalog catalog, GameProgress progress, int character, int previous, bool includeCopies)
    {
        bool canReturn = CanReturn(progress, previous);
        IEnumerable<int> candidates = OwnedItems(progress).Where(id => (id == previous ? includeCopies : canReturn) && CanEquip(catalog.Items[id], character, Slot)).Order();
        if (canReturn && previous != 255 && Slot != 0)
        {
            candidates = candidates.Append(255);
        }
        return candidates;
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
        int character = EquipmentCharacter(catalog, member);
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
                if (count > 0 && CanEquip(item, character, slot) && (best == 255 || item.Level > catalog.Items[best].Level))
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
