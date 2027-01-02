using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>Saved item order, quantities and both current/past gil owners without initialization resources.</summary>
public sealed record GameplaySaveEconomy([property: JsonRequired] NativeItemStock[] Items, [property: JsonRequired] byte[]? ItemOrder, [property: JsonRequired] uint Gil, [property: JsonRequired] uint PastGil, [property: JsonRequired] uint EventBankGil, [property: JsonRequired] uint EventBankPastGil)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SavedStockIdentity? ItemIdentities { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? ExtendedBattleItemPositions { get; init; }

    public static GameplaySaveEconomy Capture(NativeEconomy source)
    {
        ArgumentNullException.ThrowIfNull(source);
        source.Validate();
        return new(source.Items.ToArray(), source.ItemOrder?.ToArray(), source.Gil, source.PastGil, source.EventBankGil72, source.EventBankPastGil76) { ItemIdentities = source.ItemIdentities, ExtendedBattleItemPositions = source.ExtendedBattleItemPositions?.ToArray() };
    }

    public NativeEconomy Restore(NativeEconomy installed)
    {
        ArgumentNullException.ThrowIfNull(installed);
        installed.Validate();
        Validate();
        HashSet<byte> changed = SavedStockIdentity.Changes(ItemIdentities, installed.ItemIdentities, byte.MaxValue);
        NativeItemStock empty = new(0, 0);
        NativeItemStock[] items = Items.Select(stock => changed.Contains(stock.ItemId) ? empty : stock).ToArray();
        if (items.Length > installed.Items.Length)
        {
            if (ItemIdentities is null || changed.Count == 0)
            {
                throw new NotSupportedException("This saved inventory requires the selected extended item kernel.");
            }
            NativeItemStock[] occupied = items.Where(stock => stock.ItemId is > 0 and <= NativeEconomy.ItemSlotCount && stock.Count != 0).ToArray();
            if (occupied.Length > installed.Items.Length)
            {
                throw new NotSupportedException("The selected item table cannot represent all retained stock.");
            }
            items = new NativeItemStock[installed.Items.Length];
            Array.Fill(items, empty);
            occupied.CopyTo(items, 0);
        }
        if (items.Length < installed.Items.Length)
        {
            Array.Resize(ref items, installed.Items.Length);
            Array.Fill(items, new NativeItemStock(0, 0), Items.Length, items.Length - Items.Length);
        }
        byte[]? positions = ExtendedBattleItemPositions?.ToArray();
        if (positions is not null)
        {
            for (int index = 0; index < positions.Length; index++)
            {
                if (changed.Contains((byte)(NativeBattleItemStockRules.FirstExtraItem + index)))
                {
                    positions[index] = 0;
                }
            }
        }
        NativeEconomy result = installed with { Items = items, ItemOrder = ItemOrder?.ToArray(), ExtendedBattleItemPositions = positions, Gil = Gil, PastGil = PastGil, EventBankGil72 = EventBankGil, EventBankPastGil76 = EventBankPastGil };
        result.Validate();
        return Items.Length < items.Length ? result.NormalizeExtendedInventory() : result;
    }

    public void Validate()
    {
        ItemIdentities?.Validate(byte.MaxValue);
        NativeBattleItemStockRules.ValidatePositions(ExtendedBattleItemPositions);
        if (Items is null || !NativeEconomy.IsSupportedItemSlotCount(Items.Length) || Items.Any(item => item is null) || ItemOrder is { } order && (order.Length != 32 || order.Any(rank => rank >= 32) || order.Distinct().Count() != 32))
        {
            throw new InvalidDataException("Gameplay economy requires complete inventory and a valid optional item-order permutation.");
        }
    }
}
