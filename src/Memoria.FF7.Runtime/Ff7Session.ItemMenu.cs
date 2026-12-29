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

    public bool TryArrangeMenuItems(IReadOnlyList<int> orderedIds)
    {
        if (!CanUsePlayerMenu)
        {
            return false;
        }
        Ff7InventorySlot[] normalized = Ff7NativeInventory.Normalize(Progress.Inventory);
        Dictionary<int, Ff7InventorySlot> stacks = normalized.Where(item => item.Quantity > 0).ToDictionary(item => item.ItemId);
        if (stacks.Count != orderedIds.Count)
        {
            return false;
        }
        int index = 0;
        for (int slot = 0; slot < normalized.Length; slot++)
        {
            Ff7InventorySlot current = normalized[slot];
            if (current.Quantity == 0)
            {
                continue;
            }
            if (!stacks.Remove(orderedIds[index++], out Ff7InventorySlot? item))
            {
                return false;
            }
            normalized[slot] = item with { NativeSlot = current.NativeSlot };
        }
        Progress = Progress with { Inventory = normalized };
        return true;
    }
}
