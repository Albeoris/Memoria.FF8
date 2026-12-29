namespace Memoria.FF9.Runtime;

public sealed partial class GameProgress
{
    private const int ImportantItemBase = 256;
    private const int CardBase = 512;

    public HashSet<int> ImportantItems { get; set; } = [];
    private HashSet<int>? viewedImportantItems;

    public HashSet<int> ViewedImportantItems
    {
        get => viewedImportantItems ??= Ff9NativeSave.ViewedImportantItems(NativeSaveData);
        set => viewedImportantItems = value;
    }

    public int ItemCount(int id)
    {
        if (id >= CardBase)
        {
            return Cards.Count(card => card == id - CardBase);
        }
        if (id >= ImportantItemBase)
        {
            return ImportantItems.Contains(id - ImportantItemBase) ? 1 : 0;
        }
        return Inventory.GetValueOrDefault(id);
    }

    public void AddItem(int id, int quantity)
    {
        if (id >= CardBase)
        {
            for (int i = 0; i < quantity && Cards.Count < 100; i++)
            {
                Cards.Add(id - CardBase);
            }
        }
        else if (id >= ImportantItemBase)
        {
            ImportantItems.Add(id - ImportantItemBase);
            ViewedImportantItems.Remove(id - ImportantItemBase);
        }
        else if (id is >= 0 and < byte.MaxValue && quantity > 0)
        {
            int stock = ItemCount(id);
            if (stock > 0)
            {
                Inventory[id] = stock + Math.Min(99 - stock, quantity);
                return;
            }
            PlaceItem(id, Math.Min(99, quantity));
        }
    }

    // A sold or spent stack leaves a vacant slot. The next new stack
    // fills the first such slot, including after a save and reload.
    private void PlaceItem(int id, int quantity)
    {
        for (int slot = 0; slot < Inventory.Count; slot++)
        {
            (int oldId, int count) = Inventory.GetAt(slot);
            if (count != 0)
            {
                continue;
            }

            // The requested id may still label a later vacant slot.
            int previous = Inventory.IndexOf(id);
            if (previous > slot)
            {
                Inventory.RemoveAt(previous);
                Inventory.SetAt(slot, id, quantity);
                Inventory.Insert(previous, oldId, 0);
            }
            else
            {
                Inventory.SetAt(slot, id, quantity);
            }
            return;
        }
        Inventory.Add(id, quantity);
    }

    public void RemoveItem(int id, int quantity)
    {
        if (id >= ImportantItemBase)
        {
            if (id < CardBase)
            {
                ImportantItems.Remove(id - ImportantItemBase);
                ViewedImportantItems.Remove(id - ImportantItemBase);
            }
            return;
        }

        if (quantity > 0 && Inventory.TryGetValue(id, out int stock))
        {
            Inventory[id] = Math.Max(0, stock - quantity);
        }
    }

    public void ChangeGil(int delta)
    {
        Gil = (int)Math.Clamp((long)Gil + delta, 0, 9999999);
    }

    internal void ValidateInventory()
    {
        if (Gil is < 0 or > 9999999 || Inventory == null || ImportantItems == null ||
            Inventory.Any(item => item.Key is < 0 or >= byte.MaxValue || item.Value is < 0 or > 99) ||
            ImportantItems.Any(id => (uint)id >= CardBase - ImportantItemBase) ||
            ViewedImportantItems.Any(id => (uint)id >= CardBase - ImportantItemBase))
        {
            throw new InvalidDataException("Invalid FFIX item stack, key item or gil balance.");
        }
    }
}
