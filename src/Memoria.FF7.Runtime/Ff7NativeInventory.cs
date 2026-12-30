namespace Memoria.FF7.Runtime;

public static class Ff7NativeInventory
{
    public const int SlotCount = 320;
    internal const int ItemIdCount = 512;

    public static int Quantity(IReadOnlyList<Ff7InventorySlot> inventory, int itemId) => inventory.FirstOrDefault(slot => slot.ItemId == itemId)?.Quantity ?? 0;

    public static Ff7InventorySlot[] Normalize(IReadOnlyList<Ff7InventorySlot> inventory)
    {
        Span<int> owners = stackalloc int[SlotCount];
        Validate(inventory, owners);
        return Ff7NativeInventorySlots.Resolve(inventory, owners, static item => item.NativeSlot, static (item, slot) => item with { NativeSlot = slot });
    }

    internal static void Validate(IReadOnlyList<Ff7InventorySlot> inventory)
    {
        Validate(inventory, stackalloc int[SlotCount]);
    }

    private static void Validate(IReadOnlyList<Ff7InventorySlot> inventory, Span<int> owners)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        if (inventory.Count > SlotCount)
        {
            throw new InvalidDataException("The native inventory exceeds 320 slots.");
        }
        owners.Fill(-1);
        Span<bool> seen = stackalloc bool[ItemIdCount];
        seen.Clear();
        for (int index = 0; index < inventory.Count; index++)
        {
            Ff7InventorySlot item = inventory[index] ?? throw new InvalidDataException("A native inventory item is missing.");
            ValidateItem(seen, item.ItemId, item.Quantity);
            Ff7NativeInventorySlots.Reserve(owners, item.NativeSlot, index);
        }
    }

    internal static void ValidateItem(Span<bool> seen, int itemId, int quantity)
    {
        if ((uint)itemId >= ItemIdCount || quantity is < 0 or > 127 || itemId == 511 && quantity == 127 || seen[itemId])
        {
            throw new InvalidDataException("The native inventory contains invalid or duplicated item records.");
        }
        seen[itemId] = true;
    }

    public static Ff7InventorySlot[] Remove(Ff7InventorySlot[] inventory, ushort encoded)
    {
        Ff7InventorySlot[] normalized = Normalize(inventory);
        int itemId = encoded & 511;
        int index = Array.FindIndex(normalized, slot => slot.ItemId == itemId);
        if (index < 0)
        {
            return normalized;
        }
        int remaining = normalized[index].Quantity - (encoded >> 9);
        if (remaining <= 0)
        {
            return [.. normalized.AsSpan(0, index), .. normalized.AsSpan(index + 1)];
        }
        normalized[index] = normalized[index] with { Quantity = remaining };
        return normalized;
    }

    public static Ff7InventorySlot[] Acquire(IReadOnlyList<Ff7InventorySlot> inventory, ushort encoded)
    {
        Ff7InventorySlot[] result = Normalize(inventory);
        int itemId = encoded & 511;
        int quantity = encoded >> 9;
        int existing = Array.FindIndex(result, slot => slot.ItemId == itemId);
        if (existing >= 0)
        {
            result[existing] = result[existing] with { Quantity = Math.Min(99, result[existing].Quantity + quantity) };
            return result;
        }
        if (result.Length == SlotCount || encoded == ushort.MaxValue)
        {
            return result;
        }
        int nativeSlot = Ff7NativeInventorySlots.FirstFree(result, static item => item.NativeSlot);
        return [.. result.AsSpan(0, nativeSlot), new(itemId, quantity, nativeSlot), .. result.AsSpan(nativeSlot)];
    }
}
