using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed record NativeRefinementRecipe(ushort OutputCount, byte Requirement, byte Ingredient, byte IngredientCount, byte Output);
public sealed record NativeRefinementAbility(string Name, byte Kind, byte First, byte Last);
public sealed record NativeRefinementResult(NativeCharacterVitals Vitals, NativeEconomy Economy, NativeCardInventory? Cards, int Batches);

/// <summary>Original kernel menu-ability ranges and menu-group recipes consumed by4D7180/4D7410.</summary>
public sealed partial record NativeRefinementDefinitions(string ExecutableHash, string KernelHash, ImmutableArray<NativeRefinementAbility> Abilities, ImmutableArray<ImmutableArray<NativeRefinementRecipe?>> Tables)
{
    public ImmutableArray<string> TableHashes { get; init; } = [];
    public int ItemRecordCount { get; init; } = 199;
    public int MagicRecordCount { get; init; } = NativeMagicStock.OriginalKernelRecordCount;

    public static bool IsRefinementAbility(int id) => id is >= 97 and < 116;

    public NativeRefinementAbility Ability(int id)
    {
        if (!IsRefinementAbility(id))
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }
        return Abilities[id - 92];
    }

    public void Validate()
    {
        if (!NativeFieldRuntimeProfile.IsSupportedImage(ExecutableHash) || KernelHash is not { Length: 64 } || KernelHash.Any(value => !Uri.IsHexDigit(value)) || TableHashes.IsDefault || TableHashes.Length != 0 && (TableHashes.Length != 5 || TableHashes.Any(hash => hash is not { Length: 64 } || hash.Any(value => !Uri.IsHexDigit(value)))) || Abilities.IsDefault || Abilities.Length != 24 || ItemRecordCount is < 199 or > 256 || MagicRecordCount is < NativeMagicStock.OriginalKernelRecordCount or > NativeMagicStock.MaximumKernelRecordCount || Tables.IsDefault || Tables.Length != 5 || Tables.Where((table, kind) => table.IsDefaultOrEmpty || table.Length > 256 || kind == 4 && table.Length != 110 || table.Any(recipe => recipe is not null && (recipe.IngredientCount == 0 || recipe.Output == 0 || recipe.OutputCount == 0))).Any())
        {
            throw new InvalidDataException("Native refinement requires an authenticated executable, the selected kernel ability and magic layouts, and five complete recipe tables.");
        }
        for (int index = 0; index < Abilities.Length; index++)
        {
            int abilityId = index + 92;
            NativeRefinementAbility ability = Abilities[index] ?? throw new InvalidDataException($"Kernel menu ability {abilityId} is missing.");
            if (index < 5)
            {
                continue;
            }
            if (ability.Kind >= Tables.Length)
            {
                throw new InvalidDataException($"Kernel menu ability {abilityId} ({ability.Name}) selects unknown recipe table {ability.Kind}.");
            }
            int tableCount = Tables[ability.Kind].Length;
            if (ability.First > ability.Last || ability.Last >= tableCount)
            {
                throw new InvalidDataException($"Kernel menu ability {abilityId} ({ability.Name}) selects recipes {ability.First} through {ability.Last} in menu group {188 + ability.Kind}, which contains {tableCount} records.");
            }
            for (int recipeIndex = ability.First; recipeIndex <= ability.Last; recipeIndex++)
            {
                if (Tables[ability.Kind][recipeIndex] is not { } recipe)
                {
                    continue;
                }
                bool validIngredient = ability.Kind == 4 ? recipe.Ingredient < 110 : recipe.Ingredient > 0 && recipe.Ingredient < (ability.Kind == 2 ? MagicRecordCount : ItemRecordCount);
                if (!validIngredient || recipe.Output >= (ability.Kind is 0 or 2 ? MagicRecordCount : ItemRecordCount))
                {
                    throw new InvalidDataException($"Recipe {recipeIndex} in menu group {188 + ability.Kind} has invalid ingredient {recipe.Ingredient} or output {recipe.Output} for kernel menu ability {abilityId} ({ability.Name}).");
                }
            }
        }
    }

    public IReadOnlyList<int> LearnedAbilities(NativeCharacterVitals vitals)
    {
        return LearnedAbilityLevels(vitals).Keys.ToArray();
    }

    public IReadOnlyDictionary<int, int> LearnedAbilityLevels(NativeCharacterVitals vitals)
    {
        Validate();
        vitals.Validate();
        if (!string.Equals(vitals.KernelSha256, KernelHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException($"Refinement cannot use main/kernel.bin with SHA-256 {KernelHash} because the character definitions use kernel SHA-256 {vitals.KernelSha256}.");
        }
        SortedDictionary<int, int> levels = [];
        // 4C2B40 includes every acquired GF, whether junctioned or not.
        foreach (int id in Enumerable.Range(0, vitals.GuardianForces.Length).Where(vitals.IsGuardianAvailable))
        {
            int level = NativeStatDefinitions.Level(vitals.GuardianForces[id].Experience, vitals.Definitions.GuardianForces[id]);
            foreach (NativeGuardianForceAbility ability in vitals.GuardianForceAbilities(id).Where(entry => entry.Learned && IsRefinementAbility(entry.Ability)))
            {
                levels[ability.Ability] = Math.Max(level, levels.GetValueOrDefault(ability.Ability));
            }
        }
        return levels;
    }

    public static bool MeetsLevelRequirement(NativeRefinementRecipe recipe, int learnedLevel, bool requireLearnedGuardianLevel) =>
        recipe.Requirement <= (requireLearnedGuardianLevel ? learnedLevel : 100);

    public NativeRefinementRecipe Recipe(int abilityId, int recipeIndex)
    {
        return RecipeOrNull(abilityId, recipeIndex) ?? throw new InvalidOperationException($"Recipe {recipeIndex} for kernel menu ability {abilityId} is empty.");
    }

    public NativeRefinementRecipe? RecipeOrNull(int abilityId, int recipeIndex)
    {
        Validate();
        NativeRefinementAbility ability = Ability(abilityId);
        if (recipeIndex < ability.First || recipeIndex > ability.Last)
        {
            throw new ArgumentOutOfRangeException(nameof(recipeIndex));
        }
        return Tables[ability.Kind][recipeIndex];
    }

    public int FindRecipeIndex(int abilityId, int ingredient)
    {
        Validate();
        NativeRefinementAbility ability = Ability(abilityId);
        if (ability.Last - ability.First + 1 == 256)
        {
            return -1;
        }
        for (int index = ability.First; index <= ability.Last; index++)
        {
            if (Tables[ability.Kind][index]?.Ingredient == ingredient)
            {
                return index;
            }
        }
        return -1;
    }

    public int MaximumBatches(NativeCharacterVitals vitals, NativeEconomy economy, NativeCardInventory? cards, int abilityId, int recipeIndex, int row, bool cardModOnce = false, IReadOnlyList<int>? refinedCardIds = null, bool requireLearnedGuardianLevel = false, int? protectedCommonCardMaximumId = null)
    {
        if (RecipeOrNull(abilityId, recipeIndex) is not { } recipe)
        {
            return 0;
        }
        economy.Validate();
        if (!string.Equals(vitals.InitOutSha256, economy.InitOutSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Refinement requires character and inventory owners from the same authenticated initialization.");
        }
        if (!LearnedAbilityLevels(vitals).TryGetValue(abilityId, out int learnedLevel) || !MeetsLevelRequirement(recipe, learnedLevel, requireLearnedGuardianLevel))
        {
            return 0;
        }
        byte kind = Ability(abilityId).Kind;
        if (FindRecipeIndex(abilityId, recipe.Ingredient) != recipeIndex)
        {
            return 0;
        }
        if (kind is 0 or 2 && (uint)row >= vitals.Records.Length)
        {
            return 0;
        }
        if (vitals.Records.Any(record => record.MagicInventory.Any(stock => stock.SpellId != 0 && stock.Count > 100)) || economy.Items.Any(stock => stock.ItemId != 0 && stock.Count > 100) || economy.Items.Where(stock => stock.ItemId != 0).GroupBy(stock => stock.ItemId).Any(group => group.Count() > 1))
        {
            throw new InvalidDataException("Refinement requires unique item IDs and stock counts of at most 100.");
        }
        bool magicOutput = kind is 0 or 2;
        if (magicOutput && vitals.GetMagicCapacity(row, recipe.Output) != 0)
        {
            return 0;
        }
        int ingredients = kind == 4 ? cards?.SpendableCount(recipe.Ingredient, protectedCommonCardMaximumId) ?? 0 : kind == 2 ? vitals.GetMagicCount(row, recipe.Ingredient) : economy.Items.FirstOrDefault(stock => stock.ItemId == recipe.Ingredient)?.Count ?? 0;
        int output = magicOutput ? vitals.GetMagicCount(row, recipe.Output) : economy.Items.FirstOrDefault(stock => stock.ItemId == recipe.Output)?.Count ?? 0;
        //4D8FAE rounds capacity UP: the last complete batch may lose excess output at100.
        int maximum = Math.Max(0, Math.Min(ingredients / recipe.IngredientCount, (100 - output + recipe.OutputCount - 1) / recipe.OutputCount));
        if (kind == 4 && cardModOnce)
        {
            return refinedCardIds?.Contains(recipe.Ingredient) == true ? 0 : Math.Min(1, maximum);
        }
        return maximum;
    }

    public NativeRefinementResult Refine(NativeCharacterVitals vitals, NativeEconomy economy, NativeCardInventory? cards, int abilityId, int recipeIndex, int row, int batches, bool cardModOnce = false, IReadOnlyList<int>? refinedCardIds = null, NativeItemOrderAliases? itemOrderAliases = null, bool requireLearnedGuardianLevel = false, int? protectedCommonCardMaximumId = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(batches, 1);
        int maximum = MaximumBatches(vitals, economy, cards, abilityId, recipeIndex, row, cardModOnce, refinedCardIds, requireLearnedGuardianLevel, protectedCommonCardMaximumId);
        if (batches > maximum)
        {
            throw new InvalidOperationException("Refinement requires an eligible learned GF ability, sufficient ingredients and output capacity.");
        }
        vitals = vitals.NormalizeMagicInventories();
        NativeRefinementRecipe recipe = Recipe(abilityId, recipeIndex);
        byte kind = Ability(abilityId).Kind;
        int consumed = recipe.IngredientCount * batches;
        int produced = recipe.OutputCount * batches;
        NativeEconomy nextEconomy = economy.DeepCopy();
        NativeCharacterVitals nextVitals = vitals.DeepCopy();
        NativeCardInventory? nextCards = cards?.DeepCopy();
        if (kind is 0 or 2)
        {
            nextVitals = nextVitals.ChangeMagicStock(row, recipe.Output, produced, MagicOperationReason.RefinementOutput, out _);
            if (kind == 2)
            {
                int ingredientCount = nextVitals.GetMagicCount(row, recipe.Ingredient);
                nextVitals = nextVitals.ChangeMagicStock(row, recipe.Ingredient, -consumed, MagicOperationReason.RefinementInput, out MagicStockMutation ingredient);
                if (ingredient.Accepted != consumed)
                {
                    throw new InvalidOperationException("The refinement ingredient changed before the transaction could commit.");
                }
                // 4C2D50 clears the stat junction when the first matching slot is exhausted.
                if (!nextVitals.MagicSystem.SharedMagicStock && consumed == ingredientCount && nextVitals.GetMagicCount(row, recipe.Ingredient) > 0)
                {
                    byte[] junctions = nextVitals.Records[row].Junction.MagicJunctions;
                    for (int slot = 0; slot < 19; slot++)
                    {
                        if (junctions[slot] == recipe.Ingredient)
                        {
                            junctions[slot] = 0;
                        }
                    }
                }
            }
            nextVitals = nextVitals.RebuildMagicMenuRow(row);
        }
        else
        {
            //4D7B34/4D7C2C/4D7CBE grant output before removing the input.
            nextEconomy = nextEconomy.AddItem(recipe.Output, produced, out _);
            nextEconomy = nextEconomy.UpdateItemOrder(recipe.Output, itemOrderAliases);
        }
        if (kind == 4 && !cardModOnce)
        {
            for (int index = 0; index < consumed; index++)
            {
                nextCards = nextCards!.Transfer(recipe.Ingredient, 0, out _);
            }
        }
        else if (kind is not (2 or 4))
        {
            int slot = Array.FindIndex(nextEconomy.Items, stock => stock.ItemId == recipe.Ingredient);
            int remaining = nextEconomy.Items[slot].Count - consumed;
            nextEconomy.Items[slot] = remaining == 0 ? new NativeItemStock(0, 0) : nextEconomy.Items[slot] with { Count = checked((byte)remaining) };
        }
        return new NativeRefinementResult(nextVitals, nextEconomy, nextCards, batches);
    }
}
