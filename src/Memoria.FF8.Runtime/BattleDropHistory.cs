using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public readonly record struct BattleGrantedDrop(int ModelId, int ItemId);

/// <summary>Items actually received from each enemy model, independent of stock, level and drop quantity.</summary>
public sealed record BattleDropHistory
{
    public ImmutableSortedDictionary<int, ImmutableSortedSet<int>> ItemsByModel { get; init; } = ImmutableSortedDictionary<int, ImmutableSortedSet<int>>.Empty;

    public bool Contains(int modelId, int itemId)
    {
        return ItemsByModel.TryGetValue(modelId, out ImmutableSortedSet<int>? items) && items.Contains(itemId);
    }

    public BattleDropHistory Record(IEnumerable<BattleGrantedDrop> granted)
    {
        var next = ItemsByModel;
        foreach (BattleGrantedDrop drop in granted)
        {
            if (drop.ModelId < 0 || drop.ItemId is < 1 or > 255)
            {
                throw new InvalidDataException("A granted drop requires an enemy model and a nonzero item ID.");
            }
            ImmutableSortedSet<int> items = next.GetValueOrDefault(drop.ModelId, ImmutableSortedSet<int>.Empty);
            next = next.SetItem(drop.ModelId, items.Add(drop.ItemId));
        }
        return next == ItemsByModel ? this : this with { ItemsByModel = next };
    }

    internal static void Validate(BattleDropHistory history)
    {
        if (history?.ItemsByModel is null || history.ItemsByModel.Any(pair => pair.Key < 0 || pair.Value is null or { Count: 0 } || pair.Value.Any(item => item is < 1 or > 255)))
        {
            throw new InvalidDataException("Drop history requires enemy models with nonempty sets of item IDs.");
        }
    }
}
