using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public enum Ff7ItemOrder
{
    Field,
    Battle,
    Throw,
    Type,
    Name,
    Most,
    Least
}

public static class Ff7NativeItemOrder
{
    private readonly record struct Entry(int Key, Ff7InventorySlot? Item);

    public static Ff7InventorySlot[] Sort(IReadOnlyList<Ff7InventorySlot> inventory, Ff7ItemOrder order, Ff7ShopResources resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        Ff7InventorySlot[] result = Ff7NativeInventory.Normalize(inventory);

        // Empty positions participate in partitioning and affect the order of tied stacks.
        Entry[] slots = new Entry[Ff7NativeInventory.SlotCount];
        Array.Fill(slots, new Entry(SortKey(null, order, resources), null));
        foreach (Ff7InventorySlot item in result)
        {
            slots[item.NativeSlot!.Value] = new Entry(SortKey(item, order, resources), item);
        }
        SortRange(slots, 0, slots.Length - 1);

        int index = 0;
        foreach (Entry entry in slots)
        {
            if (entry.Item is { } item)
            {
                result[index] = item with { NativeSlot = index };
                index++;
            }
        }
        return result;
    }

    private static int SortKey(Ff7InventorySlot? item, Ff7ItemOrder order, Ff7ShopResources resources)
    {
        return order switch
        {
            Ff7ItemOrder.Field => RestrictionKey(4),
            Ff7ItemOrder.Battle => RestrictionKey(2),
            Ff7ItemOrder.Throw => RestrictionKey(8),
            Ff7ItemOrder.Type => item?.ItemId ?? 0x1FF,
            Ff7ItemOrder.Name => item is null ? 0x4E20 : resources.GetItemNameRank(item.ItemId),
            Ff7ItemOrder.Most => -(item?.Quantity ?? 0),
            Ff7ItemOrder.Least => item?.Quantity ?? 0x4E20,
            _ => throw new ArgumentOutOfRangeException(nameof(order))
        };

        int RestrictionKey(int mask)
        {
            if (item is null)
            {
                return 2;
            }
            return (resources.GetItemRestrictions(item.ItemId) & mask) == 0 ? 0 : 1;
        }
    }

    private static void SortRange(Entry[] slots, int first, int last)
    {
        while (first < last)
        {
            int pivot = slots[first].Key;
            int left = first + 1;
            int right = last;
            while (left < right)
            {
                // Only the second scan compares the meeting position in this pass.
                while (left < right && slots[left].Key <= pivot)
                {
                    left++;
                }
                while (left <= right && pivot <= slots[right].Key)
                {
                    right--;
                }
                if (left < right)
                {
                    (slots[left], slots[right]) = (slots[right], slots[left]);
                    left++;
                    right--;
                }
            }
            if (pivot > slots[right].Key)
            {
                (slots[first], slots[right]) = (slots[right], slots[first]);
            }

            // Both bounds advance even when equal keys leave the pivot in place.
            if (right - first - 1 < last - left)
            {
                SortRange(slots, first, right - 1);
                first = left;
            }
            else
            {
                SortRange(slots, left, last);
                last = right - 1;
            }
        }
    }
}
