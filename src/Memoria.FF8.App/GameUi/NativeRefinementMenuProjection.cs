using System.Globalization;
using Memoria.FF7.Runtime;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

public static class NativeRefinementMenuProjection
{
    public static void Augment(MenuData data, GameState state, NativeRefinementDefinitions definitions, LiveMenuCatalog catalog, NativeMenuRules? rules = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (state.CharacterVitals is not { } vitals || state.Economy is not { } economy)
        {
            return;
        }
        bool requireLearnedGuardianLevel = rules?.RequireLearnedGuardianRefinementLevel == true;
        foreach ((int abilityId, int learnedLevel) in definitions.LearnedAbilityLevels(vitals))
        {
            NativeRefinementAbility ability = definitions.Ability(abilityId);
            string abilityName = catalog.AbilityName(abilityId) ?? ability.Name;
            data.RefinementAbilities.Add(abilityId, abilityName);
            for (int index = ability.First; index <= ability.Last; index++)
            {
                if (definitions.RecipeOrNull(abilityId, index) is not { } recipe || definitions.FindRecipeIndex(abilityId, recipe.Ingredient) != index
                    || requireLearnedGuardianLevel && !NativeRefinementDefinitions.MeetsLevelRequirement(recipe, learnedLevel, requireLearnedGuardianLevel))
                {
                    continue;
                }
                int ingredientStock = ability.Kind == 4 ? state.CardInventory?.SpendableCount(recipe.Ingredient, state.GameplayPreferences.Tuning.ProtectedCommonCardMaximumId) ?? 0 : ability.Kind == 2 ? Enumerable.Range(0, vitals.Records.Length).Where(row => vitals.IsMenuCharacterAvailable(row, state.WorldControls)).Select(row => MagicInventoryResolver.Resolve(vitals, row)).DistinctBy(inventory => inventory.BankId).Sum(inventory => inventory.Count(recipe.Ingredient)) : economy.Items.FirstOrDefault(stock => stock.ItemId == recipe.Ingredient)?.Count ?? 0;
                if (ingredientStock <= 0 || ability.Kind == 4 && state.GameplayPreferences.CardModOnce && state.RefinedCardIds.Contains(recipe.Ingredient))
                {
                    continue;
                }
                bool magicOutput = ability.Kind is 0 or 2;
                string ingredientName = ability.Kind == 4 ? catalog.CardName(recipe.Ingredient) ?? catalog.FormatSystemText("fallback.card.name", "Card {0}", recipe.Ingredient) : ability.Kind == 2 ? catalog.MagicName(recipe.Ingredient) ?? catalog.FormatSystemText("fallback.magic.name", "Magic {0}", recipe.Ingredient) : catalog.ItemName(recipe.Ingredient) ?? catalog.FormatSystemText("fallback.item.name", "Item {0}", recipe.Ingredient);
                string resultName = magicOutput ? catalog.MagicName(recipe.Output) ?? catalog.FormatSystemText("fallback.magic.name", "Magic {0}", recipe.Output) : catalog.ItemName(recipe.Output) ?? catalog.FormatSystemText("fallback.item.name", "Item {0}", recipe.Output);
                Dictionary<int, int> maxima = (magicOutput ? Enumerable.Range(0, vitals.Records.Length) : [0]).ToDictionary(row => row, row => magicOutput && (!vitals.IsMenuCharacterAvailable(row, state.WorldControls) || vitals.Records[row].HitPoints.Minimum != vitals.Records[row].HitPoints.Maximum) ? 0 : definitions.MaximumBatches(vitals, economy, state.CardInventory, abilityId, index, row, state.GameplayPreferences.CardModOnce, state.RefinedCardIds, requireLearnedGuardianLevel, state.GameplayPreferences.Tuning.ProtectedCommonCardMaximumId));
                data.Recipes.Add(new MenuRecipe($"native-refine-{abilityId}-{index}", abilityName, $"{(ability.Kind == 4 ? "card" : ability.Kind == 2 ? "magic" : "item")}-{recipe.Ingredient}", recipe.IngredientCount, $"{(magicOutput ? "magic" : "item")}-{recipe.Output}", resultName, recipe.OutputCount)
                {
                    CardModOnce = ability.Kind == 4 && state.GameplayPreferences.CardModOnce,
                    CardAlreadyRefined = ability.Kind == 4 && state.RefinedCardIds.Contains(recipe.Ingredient),
                    NativeAbility = abilityId,
                    NativeRecipeIndex = index,
                    NativeKind = ability.Kind,
                    IngredientName = ingredientName,
                    IngredientStock = ingredientStock,
                    ResultStock = magicOutput ? (vitals.MagicSystem.SharedMagicStock ? vitals.GetMagicCount(0, recipe.Output) : Enumerable.Range(0, vitals.Records.Length).Where(row => vitals.IsMenuCharacterAvailable(row, state.WorldControls)).Sum(row => vitals.GetMagicCount(row, recipe.Output))) : economy.Items.FirstOrDefault(stock => stock.ItemId == recipe.Output)?.Count ?? 0,
                    ResultStockByCharacter = magicOutput && !vitals.MagicSystem.SharedMagicStock ? Enumerable.Range(0, vitals.Records.Length).Where(row => vitals.IsMenuCharacterAvailable(row, state.WorldControls)).ToDictionary(row => $"character-{row}", row => vitals.GetMagicCount(row, recipe.Output)) : new Dictionary<string, int>(),
                    IngredientIcon = ability.Kind is 0 or 1 or 3 ? catalog.ItemIcon(recipe.Ingredient) : null,
                    ResultIcon = magicOutput ? null : catalog.ItemIcon(recipe.Output),
                    MaximumBatches = maxima,
                    OutputCapacity = magicOutput ? Enumerable.Range(0, vitals.Records.Length).ToDictionary(row => row, row => 100 - vitals.GetMagicCount(row, recipe.Output)) : new Dictionary<int, int>()
                });
            }
        }
        if (data.RefinementAbilities.Count > 0)
        {
            data.SupportedActions.Add("native-refine");
        }
    }

    internal static void AugmentCrossoverCards(MenuData data, GameState state, LiveMenuCatalog catalog, IReadOnlyList<Ff7InventorySlot>? ff7, Func<int, string?> ff7ItemName)
    {
        if (state.CardInventory?.CrossoverCards is not { Count: > 0 } cards)
        {
            return;
        }
        bool learned = data.RefinementAbilities.TryGetValue(115, out string? ability) && !data.CommandSeals.HasFlag(NativeCommandSeal.GuardianForce) && state.TripleTriadPlay is null;
        bool once = state.GameplayPreferences.CardModOnce;
        foreach (var (enemyId, stock) in cards)
        {
            CrossoverCardDefinition card = stock.Definition;
            CrossoverCardRecipe recipe = card.Recipe;
            int id = new CrossoverCardKey(enemyId).MatchId;
            string item = (recipe.Ff7 ? ff7ItemName(recipe.ItemId) : catalog.ItemName(recipe.ItemId)) ?? catalog.FormatSystemText("fallback.item.name", "Item {0}", recipe.ItemId);
            string result = catalog.FormatSystemText("refinement.card.world-item", "{0} ({1})", item, recipe.Ff7 ? "FFVII" : "FFVIII");
            string ingredient = $"card-{id}";
            string output = recipe.Ff7 ? $"ff7-item-{recipe.ItemId}" : $"item-{recipe.ItemId}";
            data.Cards.Add(new MenuCard
            {
                Id = ingredient,
                NativeId = id,
                Name = card.Name,
                Quantity = stock.Count,
                Level = card.Level,
                Ranks = $"{CardFaceComposer.RankText(card.Top)} / {CardFaceComposer.RankText(card.Right)} / {CardFaceComposer.RankText(card.Bottom)} / {CardFaceComposer.RankText(card.Left)}",
                Element = card.Element.ToString(),
                Description = stock.Count == 0 ? catalog.SystemText("projection.card.ff7.previous", "Previously obtained FFVII monster card.") : catalog.SystemText("projection.card.ff7.owned", "FFVII monster card."),
                RefinementItemId = output,
                RefinementQuantity = recipe.Quantity,
                RefinementRequiredCards = recipe.Cards,
                RefinementItemName = result
            });
            if (!learned || stock.Count == 0 || state.Economy is not { } economy)
            {
                continue;
            }
            data.Recipes.Add(new MenuRecipe($"native-refine-115-{id}", ability!, ingredient, recipe.Cards, output, result, recipe.Quantity)
            {
                CardModOnce = once,
                CardAlreadyRefined = stock.Refined,
                NativeAbility = 115,
                NativeRecipeIndex = id,
                NativeKind = 4,
                IngredientName = card.Name,
                IngredientStock = stock.Count,
                ResultStock = CrossoverCards.OutputStock(recipe, economy, ff7),
                ResultIcon = recipe.Ff7 ? null : catalog.ItemIcon(recipe.ItemId),
                MaximumBatches = new Dictionary<int, int> { [0] = CrossoverCards.MaximumBatches(stock, once, economy, ff7) }
            });
        }
    }

    internal static bool TryCrossoverCardAction(MenuAction action, out CrossoverCardKey key, out int batches)
    {
        key = default;
        batches = 1;
        if (action.Kind == "card-mod" && action.SubjectId.StartsWith("card-", StringComparison.Ordinal))
        {
            return int.TryParse(action.SubjectId.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out int id) && CrossoverCardKey.TryFromMatchId(id, out key);
        }
        if (action.Kind != "native-refine" || !action.SubjectId.StartsWith("115:", StringComparison.Ordinal) || !int.TryParse(action.SubjectId.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out int recipe) || !CrossoverCardKey.TryFromMatchId(recipe, out key))
        {
            return false;
        }
        return action.TargetId == "0" && int.TryParse(action.Value, NumberStyles.None, CultureInfo.InvariantCulture, out batches) && batches is >= 1 and <= 100;
    }

    public static IReadOnlyList<MenuEntry> Quantities(MenuController controller)
    {
        if (controller.Recipe is not { NativeAbility: int ability, NativeRecipeIndex: int index } recipe)
        {
            return [];
        }
        int row = 0;
        if (recipe.NativeKind is 0 or 2)
        {
            string id = controller.Character?.Id ?? "";
            row = id.StartsWith("character-", StringComparison.Ordinal) && int.TryParse(id.AsSpan(10), NumberStyles.None, CultureInfo.InvariantCulture, out int physicalRow) ? physicalRow : -1;
        }
        int maximum = Math.Min(100, recipe.MaximumBatches.GetValueOrDefault(row));
        return new[] { 1, 5, 10, maximum }.Distinct().Where(quantity => quantity > 0).Select(quantity => new MenuEntry(quantity.ToString(CultureInfo.InvariantCulture), quantity == maximum ? controller.FormatSystemText("refinement.quantity.all", "All possible x{0}", quantity) : controller.FormatSystemText("refinement.quantity.batch", "Refine x{0}", quantity), recipe.CardModOnce && recipe.CardAlreadyRefined ? controller.SystemText("refinement.card.already-refined", "Already refined in this game. Switching modes or acquiring more copies does not reset this card ID.") : recipe.CardModOnce ? controller.FormatSystemText("refinement.card.cost", "Requires {0} {1}; receive {2} {3}. Cards are kept. This card ID can be refined once per game.", recipe.IngredientQuantity, recipe.IngredientName, recipe.ResultQuantity, recipe.ResultName) : controller.FormatMagicText("RefinementCost", recipe.IngredientQuantity * quantity, recipe.IngredientName ?? "", Math.Min(recipe.OutputCapacity.GetValueOrDefault(row, int.MaxValue), recipe.ResultQuantity * quantity), recipe.ResultName), Action: new MenuAction("native-refine", $"{ability}:{index}", row.ToString(CultureInfo.InvariantCulture), quantity.ToString(CultureInfo.InvariantCulture)), Enabled: quantity <= maximum)).ToArray();
    }

    public static PlayerAction PlayerAction(MenuAction action)
    {
        string[] source = action.SubjectId.Split(':');
        if (action.Kind != "native-refine" || source.Length != 2 || !int.TryParse(source[0], NumberStyles.None, CultureInfo.InvariantCulture, out int ability) || !int.TryParse(source[1], NumberStyles.None, CultureInfo.InvariantCulture, out int recipe) || !int.TryParse(action.TargetId, NumberStyles.None, CultureInfo.InvariantCulture, out int row) || !int.TryParse(action.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int batches))
        {
            throw new ArgumentException("Refinement requires an explicit ability, recipe, recipient and batch count.", nameof(action));
        }
        return new PlayerAction(PlayerActionKind.RefineItems, ability, Text: $"{recipe}:{row}", Quantity: batches);
    }
}
