using Memoria.FF7.Events;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7Session
{
    public IEnumerable<int> ReadKeyItems()
    {
        for (int offset = 0; offset < 8; offset++)
        {
            byte flags = World?.ReadPersistentByte(0x40 + offset) ?? Machine.Variables.ReadByte(FieldBank.Persistent0Byte, (byte)(0x40 + offset));
            for (int bit = 0; bit < 8; bit++)
            {
                if ((flags & (1 << bit)) != 0)
                {
                    yield return offset * 8 + bit;
                }
            }
        }
    }

    public bool TrySortMenuItems(Ff7ItemOrder order)
    {
        if (!CanUsePlayerMenu)
        {
            return false;
        }
        Progress = Progress with { Inventory = Ff7NativeItemOrder.Sort(Progress.Inventory, order, ShopResources) };
        return true;
    }

    public bool TrySwapMenuItems(int firstId, int secondId)
    {
        if (!CanUsePlayerMenu)
        {
            return false;
        }
        Ff7InventorySlot[] items = Ff7NativeInventory.Normalize(Progress.Inventory);
        int first = Array.FindIndex(items, item => item.ItemId == firstId && item.Quantity > 0);
        int second = Array.FindIndex(items, item => item.ItemId == secondId && item.Quantity > 0);
        if (first < 0 || second < 0)
        {
            return false;
        }
        Ff7InventorySlot source = items[first];
        items[first] = items[second] with { NativeSlot = source.NativeSlot };
        items[second] = source with { NativeSlot = items[second].NativeSlot };
        Progress = Progress with { Inventory = items };
        return true;
    }
}
