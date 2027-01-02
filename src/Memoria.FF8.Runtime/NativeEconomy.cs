using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeItemStock([property: JsonRequired] byte ItemId, [property: JsonRequired] byte Count);

/// <summary>Saved item pairs and live gil globals, plus the distinct native event-bank gil words.</summary>
public sealed record NativeEconomy
{
    public const string InitializationRule = "ff8-en-56d9f0-56da10-52ca90-economy-v1";
    public const int ItemSlotCount = 198;
    public const int ExtendedItemSlotCount = 255;
    public const uint GilCeiling = 99999999;

    [JsonRequired]
    public required int Version { get; init; }
    [JsonRequired]
    public required string Rule { get; init; }
    [JsonRequired]
    public required string InitOutSha256 { get; init; }
    [JsonRequired]
    public required NativeItemStock[] Items { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SavedStockIdentity? ItemIdentities { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? ItemOrder { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? ExtendedBattleItemPositions { get; init; }
    [JsonRequired]
    public required uint Gil { get; init; }
    [JsonRequired]
    public required uint PastGil { get; init; }
    [JsonRequired]
    public required uint EventBankGil72 { get; init; }
    [JsonRequired]
    public required uint EventBankPastGil76 { get; init; }

    public void Validate()
    {
        Validate(Items);
    }

    public static bool IsSupportedItemSlotCount(int count) => count is ItemSlotCount or ExtendedItemSlotCount;

    internal void Validate(ReadOnlySpan<NativeItemStock> items)
    {
        const string invalidItems = "Native economy requires complete current saved pairs and its executed initialization provenance.";
        if (Version != 1 || Rule != InitializationRule || InitOutSha256 is not { Length: 64 } || InitOutSha256.Any(character => !Uri.IsHexDigit(character)) || !IsSupportedItemSlotCount(items.Length))
        {
            throw new InvalidDataException(invalidItems);
        }
        foreach (NativeItemStock item in items)
        {
            if (item is null)
            {
                throw new InvalidDataException(invalidItems);
            }
        }
        NativeBattleItemStockRules.ValidatePositions(ExtendedBattleItemPositions);
        if (ItemOrder is { } order && (order.Length != 32 || order.Any(rank => rank >= 32) || order.Distinct().Count() != 32))
        {
            throw new InvalidDataException("Native battle-item order requires its complete saved thirty-two-rank permutation.");
        }
    }

    public NativeEconomy DeepCopy()
    {
        Validate();
        return this with { Items = Items.ToArray(), ItemOrder = ItemOrder?.ToArray(), ExtendedBattleItemPositions = ExtendedBattleItemPositions?.ToArray() };
    }

    public NativeEconomy NormalizeExtendedInventory()
    {
        NativeEconomy normalized = DeepCopy();
        if (Items.Length != ExtendedItemSlotCount)
        {
            return normalized;
        }
        int[] firstSlots = new int[ExtendedItemSlotCount + 1];
        Array.Fill(firstSlots, -1);
        for (int slot = 0; slot < Items.Length; slot++)
        {
            NativeItemStock item = Items[slot];
            if (item.ItemId == 0 || item.Count == 0)
            {
                normalized.Items[slot] = new NativeItemStock(0, 0);
                continue;
            }
            int previous = firstSlots[item.ItemId];
            if (previous < 0)
            {
                firstSlots[item.ItemId] = slot;
                normalized.Items[slot] = item with { Count = Math.Min((byte)100, item.Count) };
                continue;
            }
            normalized.Items[previous] = item with { Count = (byte)Math.Min(100, normalized.Items[previous].Count + item.Count) };
            normalized.Items[slot] = new NativeItemStock(0, 0);
        }
        return normalized;
    }

    /// <summary>4AD0C0 assigns an unowned battle item the first unused saved display rank.</summary>
    public NativeEconomy UpdateItemOrder(int itemId, NativeItemOrderAliases? aliases = null)
    {
        Validate();
        bool extended = Items.Length == ExtendedItemSlotCount;
        if (itemId >= 33 || extended && itemId <= 0)
        {
            return this;
        }
        if (itemId <= 0)
        {
            throw new NotSupportedException("Native battle-item ordering would address outside its retained item1..32 permutation.");
        }
        // The original scan returns on an owned matching row, discarding every prior mask read.
        if (Items.Any(item => item.ItemId == itemId && item.Count != 0))
        {
            return this;
        }
        byte[] order = ItemOrder?.ToArray() ?? throw new NotSupportedException("Native battle-item ordering requires its actual saved permutation; migrate this save explicitly before a reached order write.");
        uint used = 0;
        foreach (NativeItemStock item in Items)
        {
            if (item.Count == 0 || item.ItemId == 0 || item.ItemId is >= 33 and < 128 || extended && item.ItemId >= 33)
            {
                continue;
            }
            if (item.ItemId >= 128)
            {
                byte value = (aliases ?? throw new NotSupportedException("Native signed item-order reads require their canonical saved shop/input projection.")).Read(item.ItemId);
                used |= 1u << value;
                continue;
            }
            used |= 1u << order[item.ItemId - 1];
        }
        int rank = Enumerable.Range(0, 32).FirstOrDefault(candidate => (used & 1u << candidate) == 0, -1);
        if (rank < 0)
        {
            return this;
        }
        int displaced = Array.IndexOf(order, (byte)rank);
        (order[itemId - 1], order[displaced]) = (order[displaced], order[itemId - 1]);
        return this with { ItemOrder = order };
    }

    /// <summary>Compacts the saved inventory in ascending item ID order.</summary>
    public NativeEconomy SortItems()
    {
        Validate();
        bool extended = Items.Length == ExtendedItemSlotCount;
        if (!extended && Items.Any(item => item.ItemId >= 202 && item.Count != 0))
        {
            throw new NotSupportedException("Item sorting requires IDs within the native quantity lookup.");
        }
        byte[] counts = new byte[extended ? ExtendedItemSlotCount + 1 : 202];
        foreach (NativeItemStock item in Items)
        {
            if (item.ItemId != 0 && item.Count != 0)
            {
                counts[item.ItemId] = extended ? (byte)Math.Min(100, counts[item.ItemId] + item.Count) : item.Count;
            }
        }
        NativeItemStock[] items = Enumerable.Repeat(new NativeItemStock(0, 0), Items.Length).ToArray();
        int index = 0;
        for (int id = 1; id <= items.Length; id++)
        {
            if (counts[id] != 0)
            {
                items[index++] = new NativeItemStock((byte)id, counts[id]);
            }
        }
        return this with { Items = items, ItemOrder = ItemOrder?.ToArray() };
    }

    public NativeEconomy AddItem(int itemId, int quantity, out int nativeResult)
    {
        NativeEconomy next = DeepCopy();
        nativeResult = 0;
        if (Items.Length == ExtendedItemSlotCount)
        {
            nativeResult = AddExtendedItem(next.Items, itemId, quantity);
            return next;
        }
        if (itemId == 0)
        {
            return next;
        }
        int index = Array.FindIndex(next.Items, item => item.ItemId == itemId);
        if (index < 0)
        {
            index = Array.FindIndex(next.Items, item => item.ItemId == 0);
            if (index < 0)
            {
                nativeResult = 1;
                return next;
            }
        }
        byte sum = unchecked((byte)(next.Items[index].Count + quantity));
        nativeResult = sum >= 100 ? 1 : 0;
        next.Items[index] = new NativeItemStock(unchecked((byte)itemId), sum >= 100 ? (byte)100 : sum);
        return next;
    }

    public NativeEconomy TransferFieldItem(int itemId, int requestedQuantity, out int transferred)
    {
        Validate();
        int quantity = unchecked((sbyte)requestedQuantity);
        int index = FindClampedTransferSlot(Items, itemId, quantity, out _);
        if (index < 0)
        {
            transferred = 0;
            return this;
        }
        int before = Items[index].ItemId == 0 ? 0 : Items[index].Count;
        int change = quantity > 0 ? Math.Min(quantity, Math.Max(0, 100 - before)) : Math.Max(quantity, -before);
        transferred = Math.Abs(change);
        if (change == 0)
        {
            return this;
        }
        NativeEconomy next = DeepCopy();
        int count = before + change;
        next.Items[index] = count == 0 ? new NativeItemStock(0, 0) : new NativeItemStock((byte)itemId, (byte)count);
        return next;
    }

    private static int AddExtendedItem(NativeItemStock[] items, int itemId, int quantity)
    {
        int index = FindClampedTransferSlot(items, itemId, quantity, out bool inventoryFull);
        if (index < 0)
        {
            return inventoryFull ? 1 : 0;
        }
        int count = (int)Math.Clamp((long)items[index].Count + quantity, 0, 100);
        items[index] = count == 0 ? new NativeItemStock(0, 0) : new NativeItemStock((byte)itemId, (byte)count);
        return count == 100 ? 1 : 0;
    }

    private static int FindClampedTransferSlot(NativeItemStock[] items, int itemId, int quantity, out bool inventoryFull)
    {
        inventoryFull = false;
        if (itemId is < 1 or > byte.MaxValue || quantity == 0)
        {
            return -1;
        }
        int index = Array.FindIndex(items, item => item.ItemId == itemId);
        if (index < 0 && quantity > 0)
        {
            index = Array.FindIndex(items, item => item.ItemId == 0);
            inventoryFull = index < 0;
        }
        return index;
    }

    public NativeEconomy AddGil(int quantity, bool past)
    {
        Validate();
        uint sum = unchecked((past ? PastGil : Gil) + (uint)quantity);
        uint value = Math.Min(sum, GilCeiling);
        return past ? this with { PastGil = value, EventBankPastGil76 = value } : this with { Gil = value, EventBankGil72 = value };
    }

    public NativeEconomy CopyGilToEventBank()
    {
        Validate();
        return EventBankGil72 == Gil && EventBankPastGil76 == PastGil ? this : this with { EventBankGil72 = Gil, EventBankPastGil76 = PastGil };
    }

    public int ReadEventBank(int address, int width)
    {
        ValidateBankRange(address, width);
        ulong bits = EventBankGil72 | (ulong)EventBankPastGil76 << 32;
        ulong mask = (1UL << (8 * width)) - 1;
        return unchecked((int)((bits >> (8 * (address - 72))) & mask));
    }

    public NativeEconomy WriteEventBank(int address, int width, int value)
    {
        ValidateBankRange(address, width);
        int shift = 8 * (address - 72);
        ulong mask = ((1UL << (8 * width)) - 1) << shift;
        ulong bits = EventBankGil72 | (ulong)EventBankPastGil76 << 32;
        bits = (bits & ~mask) | ((ulong)unchecked((uint)value) << shift & mask);
        return this with { EventBankGil72 = unchecked((uint)bits), EventBankPastGil76 = (uint)(bits >> 32) };
    }

    private void ValidateBankRange(int address, int width)
    {
        Validate();
        if (width is not (1 or 2 or 4) || address < 72 || (long)address + width > 80)
        {
            throw new NotSupportedException("Native economy projection cannot consume surrounding unknown event-bank bytes.");
        }
    }
}
