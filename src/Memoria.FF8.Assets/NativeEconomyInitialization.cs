using System.Buffers.Binary;
using System.Security.Cryptography;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeEconomyInitialization
{
    public static NativeEconomy Read(byte[] initial, byte[] kernel)
    {
        int fieldItems = NativeKernelDirectory.ReadRecords(kernel, NativeKernelDirectory.Read(kernel), 8, 4, 166, 223).Length / 4;
        int itemSlots = fieldItems == 166 ? NativeEconomy.ItemSlotCount : NativeEconomy.ExtendedItemSlotCount;
        return Read(initial, itemSlots);
    }

    public static NativeEconomy Read(byte[] initial)
    {
        return Read(initial, NativeEconomy.ItemSlotCount);
    }

    private static NativeEconomy Read(byte[] initial, int itemSlots)
    {
        NativeInitialData.Validate(initial);
        NativeItemStock[] items = new NativeItemStock[itemSlots];
        for (int slot = 0; slot < items.Length; slot++)
        {
            int offset = NativeInitialData.InventoryOffset + 2 * slot;
            // The extension seeds from the same first 198 savemap rows and leaves the rest empty.
            items[slot] = offset < initial.Length ? new NativeItemStock(initial[offset], initial[offset + 1]) : new NativeItemStock(0, 0);
        }
        NativeEconomy state = new()
        {
            Version = 1,
            Rule = NativeEconomy.InitializationRule,
            InitOutSha256 = Convert.ToHexString(SHA256.HashData(initial)),
            Items = items,
            ItemOrder = initial.AsSpan(2772, 32).ToArray(),
            Gil = BinaryPrimitives.ReadUInt32LittleEndian(initial.AsSpan(2748)),
            PastGil = BinaryPrimitives.ReadUInt32LittleEndian(initial.AsSpan(2752)),
            // Executed52CA90(1) clears248 bytes at the separate native event-bank base1CFE9B8.
            EventBankGil72 = 0,
            EventBankPastGil76 = 0
        };
        state.Validate();
        return itemSlots == NativeEconomy.ExtendedItemSlotCount ? state.NormalizeExtendedInventory() : state;
    }
}
