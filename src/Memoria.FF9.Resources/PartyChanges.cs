using Memoria.FF9.Formats;

namespace Memoria.FF9.Resources;

/// <summary>Data edits resolved before the first party, menu or battle is created.</summary>
public sealed class PartyChanges
{
    public Dictionary<int, ItemData> Items { get; } = [];
    public Dictionary<int, (int Shape, int Color)> Icons { get; } = [];
    public Dictionary<int, LevelGrowth> Growth { get; } = [];
    public Dictionary<int, int> SupportCosts { get; } = [];
    public Dictionary<int, PartyBaseStats> BaseStats { get; } = [];
    public Dictionary<int, BattleAttack> Abilities { get; } = [];
    public Dictionary<int, uint> AddedStatuses { get; } = [];
    public Dictionary<int, int[]> ShopItems { get; } = [];
    public Dictionary<int, SynthesisRecipe> Recipes { get; } = [];
    public Dictionary<int, ItemArmor> Armor { get; } = [];
    public Dictionary<int, ItemWeapon> Weapons { get; } = [];
    public Dictionary<int, PartyAbility[]> Learnable { get; } = [];

    internal void Apply(PartyCatalog catalog)
    {
        foreach ((int id, ItemData replacement) in Items)
        {
            ItemData original = catalog.Items[Require(id, catalog.Items)];
            Require(replacement.Bonus, catalog.Bonuses);
            if (replacement.Price < 0 || replacement.SellingPrice < 0)
            {
                throw new InvalidDataException($"Invalid price for item {id}.");
            }
            catalog.Items[id] = replacement with { Name = original.Name, Help = original.Help };
        }
        foreach ((int id, var icon) in Icons)
        {
            ItemData original = catalog.Items[Require(id, catalog.Items)];
            catalog.Items[id] = original with { Shape = icon.Shape, Color = icon.Color };
        }
        foreach ((int level, LevelGrowth growth) in Growth)
        {
            catalog.Experience[Require(level, catalog.Experience)] = growth.Experience;
            catalog.Levels[Require(level, catalog.Levels)] = growth.Factors;
        }
        if (Growth.Count > 0 && !catalog.Experience.SequenceEqual(catalog.Experience.Order()))
        {
            throw new InvalidDataException("Level experience thresholds must be nondecreasing.");
        }
        foreach ((int id, int cost) in SupportCosts)
        {
            // A package can price optional abilities supplied by a different roster.
            if ((uint)id < catalog.Support.Length)
            {
                catalog.Support[id] = catalog.Support[id] with { Cost = cost };
            }
        }
        foreach ((int id, BattleAttack attack) in Abilities)
        {
            int index = Require(id, catalog.Abilities);
            const uint soundMask = 0xfffu << 17;
            BattleAttack original = catalog.Abilities[index];
            catalog.Abilities[index] = attack with { NameId = original.NameId, Command = (attack.Command & ~soundMask) | (original.Command & soundMask) };
        }
        foreach ((int id, int[] items) in ShopItems)
        {
            catalog.Shops[Require(id, catalog.Shops)] = items.Select(item => Require(item, catalog.Items)).ToArray();
        }
        foreach ((int id, SynthesisRecipe recipe) in Recipes)
        {
            int mask = 0;
            foreach (int shop in recipe.Shops)
            {
                int bit = shop - catalog.Shops.Length;
                if ((uint)bit >= 32)
                {
                    throw new InvalidDataException($"Invalid synthesis shop {shop}.");
                }
                mask |= 1 << bit;
            }
            catalog.Recipes[Require(id, catalog.Recipes)] = new ShopRecipe(recipe.Price, recipe.Ingredients.Select(item => Require(item, catalog.Items)).ToArray(), Require(recipe.Product, catalog.Items), mask);
        }
        foreach ((int preset, PartyAbility[] skills) in Learnable)
        {
            int index = Require(preset, catalog.Learnable);
            if (catalog.Learnable[index].Length != skills.Length)
            {
                throw new NotSupportedException($"Changing the saved ability count for preset {preset} is unsupported.");
            }
            catalog.Learnable[index] = skills.ToArray();
        }
        Replace(BaseStats, catalog.BaseStats);
        Replace(Armor, catalog.Armor);
        Replace(Weapons, catalog.Weapons);
        Replace(AddedStatuses, catalog.AddedStatuses);
    }

    private static void Replace<T>(Dictionary<int, T> edits, T[] records)
    {
        foreach ((int id, T record) in edits)
        {
            records[Require(id, records)] = record;
        }
    }

    private static int Require<T>(int id, T[] records)
    {
        return (uint)id < records.Length ? id : throw new NotSupportedException($"The selected resources have no {typeof(T).Name} record {id}.");
    }
}

public sealed record LevelGrowth(int Experience, PartyLevel Factors);

public sealed record SynthesisRecipe(int[] Shops, int Price, int Product, int[] Ingredients);
