using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>Original battle item physical rows, debit and refund slot policy.</summary>
public static class NativeBattleItemStockRules
{
    internal const int FirstExtraItem = 199;
    private const int OriginalCount = 32;
    private const int SavedExtraCount = 16;

    internal static void ValidatePositions(byte[]? positions)
    {
        if (positions is not null && (positions.Length != SavedExtraCount || positions.Any(position => position > OriginalCount + byte.MaxValue - FirstExtraItem) || positions.Where(position => position != 0).Distinct().Count() != positions.Count(position => position != 0)))
        {
            throw new InvalidDataException("Extended battle item order requires sixteen unique optional positions within the full item list.");
        }
    }

    public static ImmutableArray<byte> Arrangement(NativeEconomy economy, IEnumerable<byte> additionalItems)
    {
        economy.Validate();
        byte[] extras = additionalItems.Order().ToArray();
        if (extras.Any(id => id is < FirstExtraItem or byte.MaxValue) || extras.Distinct().Count() != extras.Length)
        {
            throw new InvalidDataException("A battle item arrangement requires unique additional item IDs from 199 through 254.");
        }
        byte[] result = new byte[OriginalCount + extras.Length];
        List<byte> unplaced = [];
        foreach (byte item in extras)
        {
            int index = item - FirstExtraItem;
            int position = index < SavedExtraCount && economy.ExtendedBattleItemPositions is { } saved ? saved[index] : 0;
            if (position > 0 && position <= result.Length)
            {
                result[position - 1] = item;
            }
            else
            {
                unplaced.Add(item);
            }
        }

        // Unplaced extras fill the last free rows in ascending ID order. The original ranks stay relative.
        int last = result.Length;
        for (int index = unplaced.Count - 1; index >= 0; index--)
        {
            do
            {
                last--;
            }
            while (result[last] != 0);
            result[last] = unplaced[index];
        }
        int next = 0;
        foreach (int id in Enumerable.Range(1, OriginalCount).OrderBy(id => DisplayRank(id, economy.ItemOrder)))
        {
            while (result[next] != 0)
            {
                next++;
            }
            result[next++] = (byte)id;
        }
        return [.. result];
    }

    public static NativeEconomy Exchange(NativeEconomy economy, IEnumerable<byte> additionalItems, byte first, byte second)
    {
        byte[] rows = Arrangement(economy, additionalItems).ToArray();
        int from = Array.IndexOf(rows, first);
        int to = Array.IndexOf(rows, second);
        if (from < 0 || to < 0)
        {
            throw new InvalidOperationException("The selected battle item is no longer in the installed catalog.");
        }
        if (!economy.Items.Any(stock => stock.Count != 0 && (stock.ItemId == first || stock.ItemId == second)))
        {
            throw new InvalidOperationException("At least one battle item must be in stock to exchange two rows.");
        }
        if (from == to)
        {
            return economy;
        }
        (rows[from], rows[to]) = (rows[to], rows[from]);
        byte[] ranks = new byte[OriginalCount];
        byte[] positions = new byte[SavedExtraCount];
        byte rank = 0;
        for (int index = 0; index < rows.Length; index++)
        {
            byte item = rows[index];
            if (item <= OriginalCount)
            {
                ranks[item - 1] = rank++;
            }
            else if (item < FirstExtraItem + SavedExtraCount)
            {
                positions[item - FirstExtraItem] = checked((byte)(index + 1));
            }
        }
        return economy with { ItemOrder = ranks, ExtendedBattleItemPositions = positions };
    }

    public static bool IsSelectableItem(int id, bool extended) => id is >= 1 and <= 32 || extended && id is >= 199 and < byte.MaxValue;

    public static int DisplayRank(int id, IReadOnlyList<byte>? order) => id is >= 1 and <= 32 && order is { Count: 32 } ? order[id - 1] : id - 1;

    public static void Validate(NativeItemStock[] slots)
    {
        // A depleted physical row can retain its item ID without owning any stock.
        if (slots is null || !NativeEconomy.IsSupportedItemSlotCount(slots.Length) || slots.Any(stock => stock is null || stock.Count > 100 || stock.ItemId == 0 && stock.Count != 0) || slots.Where(stock => stock.ItemId != 0).Select(stock => stock.ItemId).Distinct().Count() != slots.Count(stock => stock.ItemId != 0))
        {
            throw new InvalidDataException("Native battle item inventory requires a complete supported physical layout with unique nonzero item IDs and valid stock counts.");
        }
    }

    public static int Consume(NativeItemStock[] slots, int id)
    {
        if (id is < 1 or >= byte.MaxValue)
        {
            throw new InvalidOperationException("The selected battle item identity has no consumable stock.");
        }
        int index = Array.FindIndex(slots, stock => stock.ItemId == id && stock.Count > 0);
        if (index < 0)
        {
            throw new InvalidOperationException("The selected battle item stock is exhausted.");
        }
        NativeItemStock stock = slots[index];
        slots[index] = stock.Count == 1 ? new NativeItemStock(0, 0) : stock with { Count = (byte)(stock.Count - 1) };
        return index;
    }

    public static int Add(NativeItemStock[] slots, int id, int count)
    {
        if (id is < 1 or >= byte.MaxValue || count <= 0)
        {
            return 0;
        }
        int index = Array.FindIndex(slots, stock => stock.ItemId == id);
        if (index < 0)
        {
            index = Array.FindIndex(slots, stock => stock.ItemId == 0);
        }
        if (index < 0 || count <= 0)
        {
            return 0;
        }
        int added = Math.Min(100 - slots[index].Count, count);
        if (added > 0)
        {
            slots[index] = new NativeItemStock(checked((byte)id), checked((byte)(slots[index].Count + added)));
        }
        return added;
    }
}
