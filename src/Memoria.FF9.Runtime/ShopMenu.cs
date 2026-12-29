using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public readonly record struct ShopOffer(int Item, int Price, int[] Ingredients, bool Selling)
{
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
        foreach (var group in Ingredients.GroupBy(id => id))
        {
            maximum = Math.Min(maximum, progress.ItemCount(group.Key) / group.Count());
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

        foreach (int id in Ingredients)
        {
            progress.RemoveItem(id, quantity);
        }
        progress.ChangeGil(-Price * quantity);
        progress.AddItem(Item, quantity);
        return true;
    }
}

/// <summary>Restorable cursor and quantity selection. The inventory and party remain
/// the only owners of player resources and the installed tables own all prices.</summary>
public sealed class ShopMenu
{
    public int Shop { get; set; }
    public bool Selling { get; set; }
    public int Cursor { get; set; }
    public int Quantity { get; set; }

    public bool Synthesis(PartyCatalog catalog) => Shop >= catalog.Shops.Length;

    public ShopOffer[] Offers(PartyCatalog catalog, GameProgress progress)
    {
        if ((uint)Shop >= catalog.Shops.Length + 8 || Selling && Synthesis(catalog))
        {
            throw new InvalidDataException($"Invalid shop {Shop}.");
        }
        if (Selling)
        {
            return progress.Inventory.Where(stack => stack.Key is >= 0 and < 255 && stack.Value > 0)
                .Select(stack => new ShopOffer(stack.Key, catalog.Items[stack.Key].SellingPrice ?? catalog.Items[stack.Key].Price / 2, [], true)).ToArray();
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
        ShopOffer[] offers = Offers(catalog, progress);
        if ((uint)Cursor >= Math.Max(1, offers.Length) || Quantity < 0 || Quantity > 0 && (offers.Length == 0 || Quantity > offers[Cursor].Limit(progress)))
        {
            throw new InvalidDataException("Invalid shop selection.");
        }
    }

    internal bool Handle(MenuInput input, PartyCatalog catalog, GameProgress progress, Action<FieldSound>? sound = null)
    {
        if (input.Cancel)
        {
            sound?.Invoke(FieldSound.MenuEffect(101));
            if (Quantity == 0)
            {
                return false;
            }
            Quantity = 0;
            return true;
        }

        int horizontal = input.Horizontal;
        int vertical = input.Vertical;
        if (Quantity == 0 && horizontal != 0 && !Synthesis(catalog))
        {
            Selling = !Selling;
            Cursor = 0;
            sound?.Invoke(FieldSound.MenuEffect(103));
            return true;
        }

        ShopOffer[] offers = Offers(catalog, progress);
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
                Cursor = Math.Min(Cursor, Math.Max(0, Offers(catalog, progress).Length - 1));
            }
            if (confirm)
            {
                sound?.Invoke(FieldSound.MenuEffect(Quantity == 0 ? 1045 : 102));
                return true;
            }
        }
        else
        {
            Cursor = input.Move(Cursor, offers.Length);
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
