using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public readonly record struct ShopOffer(int Item, int Price, int[] Ingredients, bool Selling)
{
    public int EquipmentSlot(PartyCatalog catalog)
    {
        for (int slot = 0; slot < PartyMember.EquipmentTypes.Length; slot++)
        {
            if ((catalog.Items[Item].Type & PartyMember.EquipmentTypes[slot]) != 0)
            {
                return slot;
            }
        }
        return -1;
    }

    public (int Before, int After)? Compare(PartyCatalog catalog, PartyMember member)
    {
        int slot = EquipmentSlot(catalog);
        if (slot < 0 || !PartyMenu.CanEquip(catalog.Items[Item], PartyMenu.EquipmentCharacter(catalog, member), slot))
        {
            return null;
        }
        if (slot == 0)
        {
            int weapon = member.Equipment[0];
            return (weapon == 255 ? 0 : catalog.Weapons[weapon].Power, catalog.Weapons[Item].Power);
        }
        int current = 0;
        foreach (int id in member.Equipment)
        {
            current += Protection(id);
        }
        return (current, current - Protection(member.Equipment[slot]) + Protection(Item));

        int Protection(int id)
        {
            int index = id - catalog.Weapons.Length;
            if ((uint)index >= catalog.Armor.Length)
            {
                return 0;
            }
            var armor = catalog.Armor[index];
            return slot switch
            {
                1 => armor.MagicDefense,
                2 => armor.Evasion,
                3 => armor.Defense,
                _ => 0
            };
        }
    }

    public int EquippedCount(PartyState party)
    {
        int count = 0;
        foreach (PartyMember member in party.Members)
        {
            if (member.Available)
            {
                count += member.Equipment.AsSpan().Count(Item);
            }
        }
        return count;
    }

    // Each row consumes one copy, including when a recipe lists the same item twice.
    public int IngredientCapacity(GameProgress progress, int index)
    {
        int id = Ingredients[index];
        int copies = Ingredients.AsSpan(0, index + 1).Count(id);
        return progress.ItemCount(id) / copies;
    }

    public int Limit(GameProgress progress)
    {
        int count = progress.ItemCount(Item);
        if (Selling)
        {
            return count;
        }

        int maximum = 99 - count;
        if (Price > 0)
        {
            maximum = Math.Min(maximum, progress.Gil / Price);
        }
        for (int i = 0; i < Ingredients.Length; i++)
        {
            maximum = Math.Min(maximum, IngredientCapacity(progress, i));
        }
        return maximum;
    }

    internal bool Trade(GameProgress progress, int quantity)
    {
        if (quantity <= 0 || quantity > Limit(progress))
        {
            return false;
        }
        if (Selling)
        {
            progress.RemoveItem(Item, quantity);
            progress.ChangeGil(Price * quantity);
            return true;
        }

        // The product takes a slot before the ingredients can leave vacant stacks.
        progress.AddItem(Item, quantity);
        foreach (int id in Ingredients)
        {
            progress.RemoveItem(id, quantity);
        }
        progress.ChangeGil(-Price * quantity);
        return true;
    }
}

/// <summary>Restorable cursor and quantity selection. The inventory and party remain
/// the only owners of player resources and the installed tables own all prices.</summary>
public sealed class ShopMenu
{
    public int Shop { get; set; }
    public bool Selling { get; set; }
    public bool ChoosingMode { get; set; }
    public bool HelpVisible { get; set; }
    public Dictionary<int, int> SoldSlots { get; set; } = [];
    public int Cursor { get; set; }
    public int Quantity { get; set; }

    public bool Synthesis(PartyCatalog catalog) => Shop >= catalog.Shops.Length;

    public static ShopMenu Open(int shop, PartyCatalog catalog) => new() { Shop = shop, ChoosingMode = shop < catalog.Shops.Length };

    public bool DisplaysEquipment(PartyCatalog catalog) => Synthesis(catalog) || catalog.Shops[Shop].Any(id => (catalog.Items[id].Type & 0xF0) != 0);

    public ShopOffer[] Offers(PartyCatalog catalog, GameProgress progress)
    {
        if ((uint)Shop >= catalog.Shops.Length + 8 || Selling && Synthesis(catalog))
        {
            throw new InvalidDataException($"Invalid shop {Shop}.");
        }
        if (Selling)
        {
            List<int> items = progress.Inventory.Where(stack => stack.Key is >= 0 and < 255 && stack.Value > 0).Select(stack => stack.Key).ToList();
            foreach ((int id, int index) in SoldSlots.OrderBy(pair => pair.Value))
            {
                if (progress.ItemCount(id) == 0)
                {
                    items.Insert(Math.Min(index, items.Count), id);
                }
            }
            return items.Select(id => new ShopOffer(id, catalog.Items[id].SellingPrice ?? catalog.Items[id].Price / 2, [], true)).ToArray();
        }
        if (Synthesis(catalog))
        {
            int mask = 1 << (Shop - catalog.Shops.Length);
            return catalog.Recipes.Where(recipe => (recipe.Shops & mask) != 0 && recipe.Product != byte.MaxValue)
                .Select(recipe => new ShopOffer(recipe.Product, recipe.Price, recipe.Ingredients, false)).ToArray();
        }
        return catalog.Shops[Shop].Select(id => new ShopOffer(id, catalog.Items[id].Price, [], false)).ToArray();
    }

    internal void Validate(PartyCatalog catalog, GameProgress progress)
    {
        if (ChoosingMode && (Synthesis(catalog) || Quantity != 0) || SoldSlots.Any(pair => (uint)pair.Key >= 255 || (uint)pair.Value >= 255))
        {
            throw new InvalidDataException("Invalid shop mode or sale position.");
        }
        ShopOffer[] offers = Offers(catalog, progress);
        if ((uint)Cursor >= Math.Max(1, offers.Length) || Quantity < 0 || Quantity > 0 && (offers.Length == 0 || Quantity > offers[Cursor].Limit(progress)))
        {
            throw new InvalidDataException("Invalid shop selection.");
        }
    }

    internal bool Handle(MenuInput input, PartyCatalog catalog, GameProgress progress, Action<FieldSound>? sound = null)
    {
        if (input.Buttons == 0)
        {
            return true;
        }
        if (input.Cancel)
        {
            sound?.Invoke(FieldSound.MenuEffect(101));
            if (Quantity > 0)
            {
                Quantity = 0;
                return true;
            }
            if (ChoosingMode || Synthesis(catalog))
            {
                return false;
            }
            ChoosingMode = true;
            Cursor = 0;
            return true;
        }
        if (Quantity == 0 && (input.Buttons & Ff9Session.SelectButton) != 0)
        {
            HelpVisible = !HelpVisible;
            sound?.Invoke(FieldSound.MenuEffect(HelpVisible ? 682 : 101));
            return true;
        }

        int horizontal = input.Horizontal;
        int vertical = input.Vertical;
        if (ChoosingMode && horizontal != 0)
        {
            Selling = !Selling;
            Cursor = 0;
            sound?.Invoke(FieldSound.MenuEffect(103));
            return true;
        }

        ShopOffer[] offers = Offers(catalog, progress);
        if (ChoosingMode && offers.Length > 0)
        {
            if (input.Confirm)
            {
                ChoosingMode = false;
                sound?.Invoke(FieldSound.MenuEffect(103));
            }
            return true;
        }
        if (offers.Length == 0)
        {
            if (input.Confirm)
            {
                sound?.Invoke(FieldSound.MenuEffect(102));
            }
            return true;
        }
        bool confirm = input.Confirm;
        int previousCursor = Cursor;
        int previousQuantity = Quantity;
        if (Quantity > 0)
        {
            ShopOffer offer = offers[Cursor];
            Quantity = Math.Clamp(Quantity + horizontal - vertical * 10, 1, offer.Limit(progress));
            if (confirm && offer.Trade(progress, Quantity))
            {
                Quantity = 0;
                if (Selling && progress.ItemCount(offer.Item) == 0)
                {
                    SoldSlots[offer.Item] = Cursor;
                }
                else if (!Selling)
                {
                    SoldSlots.Remove(offer.Item);
                }
            }
            if (confirm)
            {
                sound?.Invoke(FieldSound.MenuEffect(Quantity == 0 ? 1045 : 102));
                return true;
            }
        }
        else
        {
            Cursor = (input.Buttons & 0xc00) != 0
                ? input.MovePage(Cursor, offers.Length, Selling ? 16 : DisplaysEquipment(catalog) ? 5 : 8)
                : Selling ? input.MoveGrid(Cursor, offers.Length) : input.Move(Cursor, offers.Length);
            if (confirm)
            {
                Quantity = offers[Cursor].Limit(progress) > 0 ? 1 : 0;
                sound?.Invoke(FieldSound.MenuEffect(Quantity > 0 ? 103 : 102));
                return true;
            }
        }
        if (previousCursor != Cursor || previousQuantity != Quantity)
        {
            sound?.Invoke(FieldSound.MenuEffect(103));
        }
        return true;
    }
}
