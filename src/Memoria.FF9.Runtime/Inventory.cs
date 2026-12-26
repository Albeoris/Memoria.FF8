namespace Memoria.FF9.Runtime;

public sealed partial class GameProgress
{
    private const int ImportantItemBase = 256;
    private const int CardBase = 512;

    public HashSet<int> ImportantItems { get; set; } = [];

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
        }
        else if (id is >= 0 and < byte.MaxValue && quantity > 0)
        {
            Inventory[id] = Math.Min(99, ItemCount(id) + quantity);
        }
    }

    public void RemoveItem(int id, int quantity)
    {
        if (id >= ImportantItemBase)
        {
            if (id < CardBase)
            {
                ImportantItems.Remove(id - ImportantItemBase);
            }
            return;
        }

        int remaining = ItemCount(id) - Math.Max(quantity, 0);
        if (remaining > 0)
        {
            Inventory[id] = remaining;
        }
        else
        {
            Inventory.Remove(id);
        }
    }

    public void ChangeGil(int delta)
    {
        Gil = Math.Clamp(Gil + delta, 0, 9999999);
    }
}
