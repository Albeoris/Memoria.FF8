using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

internal static class Ff7NativeInventorySlots
{
    public static Ff7InventorySlot[] Items(KernelInitialData data)
    {
        List<Ff7InventorySlot> items = [];
        for (int index = 0; index < data.Inventory.Count; index++)
        {
            KernelInventorySlot item = data.Inventory[index];
            if (item.Encoded != ushort.MaxValue)
            {
                items.Add(new(item.ItemId, item.Quantity, index));
            }
        }
        return items.ToArray();
    }

    public static Ff7MateriaState[] Materia(KernelInitialData data)
    {
        List<Ff7MateriaState> materia = [];
        for (int index = 0; index < data.Materia.Count; index++)
        {
            KernelMateriaSlot slot = data.Materia[index];
            if (slot.MateriaId != byte.MaxValue)
            {
                materia.Add(new(slot.MateriaId, slot.AbilityPoints, index));
            }
        }
        return materia.ToArray();
    }

    public static void Reserve(Span<int> owners, int? nativeSlot, int index)
    {
        if (nativeSlot is not int slot)
        {
            return;
        }
        if ((uint)slot >= owners.Length || owners[slot] != -1)
        {
            throw new InvalidDataException("A native inventory slot is invalid or duplicated.");
        }
        owners[slot] = index;
    }

    public static T[] Resolve<T>(IReadOnlyList<T> inventory, ReadOnlySpan<int> owners, Func<T, int?> getSlot, Func<T, int, T> assignSlot)
    {
        // Explicit owners take precedence. Fill the remaining holes in the recorded order of older entries.
        T[] result = new T[inventory.Count];
        int next = 0;
        int written = 0;
        for (int slot = 0; written < result.Length; slot++)
        {
            if (owners[slot] >= 0)
            {
                result[written++] = inventory[owners[slot]];
                continue;
            }
            while (next < inventory.Count && getSlot(inventory[next]).HasValue)
            {
                next++;
            }
            if (next < inventory.Count)
            {
                result[written++] = assignSlot(inventory[next++], slot);
            }
        }
        return result;
    }

    public static int FirstFree<T>(IReadOnlyList<T> normalized, Func<T, int?> getSlot)
    {
        int slot = 0;
        while (slot < normalized.Count && getSlot(normalized[slot]) == slot)
        {
            slot++;
        }
        return slot;
    }
}
