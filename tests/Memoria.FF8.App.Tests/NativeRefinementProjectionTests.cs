using System.Text.Json;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeRefinementProjectionTests
{
    [Fact]
    public void EmptyInventoryHidesRecipesButRetainsLearnedAbilitiesWithoutMutation()
    {
        using GameAssets assets = InstalledAssets();
        GameState state = EmptyState(assets);
        NativeRefinementDefinitions definitions = assets.ReadNativeRefinementDefinitions();
        string before = JsonSerializer.Serialize(state);

        MenuData data = Project(assets, state, definitions);

        Assert.Empty(data.Recipes);
        Assert.Equal(definitions.LearnedAbilities(state.CharacterVitals!).Select(id => definitions.Abilities[id - 92].Name), data.RefinementAbilities.Values);
        Assert.Equal(19, data.RefinementAbilities.Count);
        Assert.Contains("native-refine", data.SupportedActions);
        Assert.Equal(before, JsonSerializer.Serialize(state));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void OwnedIngredientsRemainVisibleWithNoOutputCapacity(int kind)
    {
        using GameAssets assets = InstalledAssets();
        GameState state = EmptyState(assets);
        NativeRefinementDefinitions definitions = assets.ReadNativeRefinementDefinitions();
        (int abilityId, int recipeIndex, NativeRefinementRecipe recipe) = FirstRecipe(definitions, kind);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        if (kind == 4)
        {
            state = state with { CardInventory = state.CardInventory!.Acquire(recipe.Ingredient, out _) };
        }
        else if (kind == 2)
        {
            state.CharacterVitals!.Records[0].MagicInventory[0] = new(recipe.Ingredient, 1);
        }
        else
        {
            state.Economy!.Items[0] = new(recipe.Ingredient, 1);
        }
        if (kind is 0 or 2)
        {
            foreach (NativeCharacterVital record in state.CharacterVitals!.Records)
            {
                record.MagicInventory[1] = new(recipe.Output, 100);
            }
        }
        else
        {
            state.Economy!.Items[1] = new(recipe.Output, 100);
        }

        MenuRecipe projected = Assert.Single(Project(assets, state, definitions).Recipes, entry => entry.NativeAbility == abilityId && entry.NativeRecipeIndex == recipeIndex);

        Assert.Equal(1, projected.IngredientStock);
        Assert.All(projected.MaximumBatches.Values, maximum => Assert.Equal(0, maximum));
        if (kind is 0 or 2)
        {
            int availableCharacters = Enumerable.Range(0, 8).Count(row => state.CharacterVitals!.IsMenuCharacterAvailable(row, state.WorldControls));
            Assert.Equal(100 * availableCharacters, projected.ResultStock);
            Assert.Equal(availableCharacters, projected.ResultStockByCharacter.Count);
            Assert.Equal(100, projected.ResultStockByCharacter["character-0"]);
            Assert.All(projected.ResultStockByCharacter.Values, stock => Assert.Equal(100, stock));
            Assert.Null(projected.ResultIcon);
        }
        else
        {
            Assert.Equal(100, projected.ResultStock);
            Assert.Empty(projected.ResultStockByCharacter);
            Assert.NotNull(catalog.ItemIcon(recipe.Output));
            Assert.Equal(catalog.ItemIcon(recipe.Output), projected.ResultIcon);
        }
        if (kind is 0 or 1 or 3)
        {
            Assert.NotNull(catalog.ItemIcon(recipe.Ingredient));
            Assert.Equal(catalog.ItemIcon(recipe.Ingredient), projected.IngredientIcon);
        }
        else
        {
            Assert.Null(projected.IngredientIcon);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CardHistoryHidesOwnedRecipeOnlyInOnceMode(bool once)
    {
        using GameAssets assets = InstalledAssets();
        GameState state = EmptyState(assets);
        NativeRefinementDefinitions definitions = assets.ReadNativeRefinementDefinitions();
        (int abilityId, int recipeIndex, NativeRefinementRecipe recipe) = FirstRecipe(definitions, 4);
        state = state with
        {
            CardInventory = state.CardInventory!.Acquire(recipe.Ingredient, out _),
            GameplayPreferences = state.GameplayPreferences with { CardModOnce = once },
            RefinedCardIds = [recipe.Ingredient]
        };

        MenuData data = Project(assets, state, definitions);

        Assert.Equal(!once, data.Recipes.Any(entry => entry.NativeAbility == abilityId && entry.NativeRecipeIndex == recipeIndex));
        Assert.Equal(definitions.Abilities[abilityId - 92].Name, data.RefinementAbilities[abilityId]);
    }

    [Fact]
    public void OnceModeRefinesOwnedCardDirectlyAndRefreshesWithoutConsumingCards()
    {
        using GameAssets assets = InstalledAssets();
        GameState state = EmptyState(assets);
        NativeRefinementDefinitions definitions = assets.ReadNativeRefinementDefinitions();
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        (int abilityId, int recipeIndex, NativeRefinementRecipe recipe) = FirstRecipe(definitions, 4);
        NativeCardInventory cards = state.CardInventory!;
        int owned = Math.Min(100, recipe.IngredientCount * 2);
        for (int copy = 0; copy < owned; copy++)
        {
            cards = cards.Acquire(recipe.Ingredient, out _);
        }
        state = state with { CardInventory = cards, GameplayPreferences = state.GameplayPreferences with { CardModOnce = true } };
        string abilityName = definitions.Abilities[abilityId - 92].Name;
        string recipeId = $"native-refine-{abilityId}-{recipeIndex}";
        List<PlayerAction> actions = [];
        MenuController? menu = null;
        menu = new MenuController(() =>
        {
            MenuData data = LiveMenuData.Build(state, catalog: catalog);
            NativeRefinementMenuProjection.Augment(data, state, definitions, catalog);
            return data;
        }, action =>
        {
            Assert.Equal("ability-recipes", menu!.ScreenId);
            PlayerAction input = NativeRefinementMenuProjection.PlayerAction(action);
            actions.Add(input);
            (int selectedRecipe, int row) = NativeRefinementInput.Validate(input);
            NativeRefinementResult result = definitions.Refine(state.CharacterVitals!, state.Economy!, state.CardInventory, input.Value, selectedRecipe, row, input.Quantity!.Value, state.GameplayPreferences.CardModOnce, state.RefinedCardIds);
            state = state with { CharacterVitals = result.Vitals, Economy = result.Economy, CardInventory = result.Cards, RefinedCardIds = state.RefinedCardIds.Add(recipe.Ingredient) };
        });
        menu.Open("ability");
        int abilityIndex = menu.Entries.ToList().FindIndex(entry => entry.Id == $"native-refinement-{abilityId}" && entry.Label == abilityName);
        Assert.True(abilityIndex >= 0);
        for (int index = 0; index < abilityIndex; index++)
        {
            menu.Navigate(MenuInput.Down);
        }
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("ability-recipes", menu.ScreenId);
        int recipeEntryIndex = menu.Entries.ToList().FindIndex(entry => entry.Id == recipeId);
        Assert.True(recipeEntryIndex >= 0);
        for (int index = 0; index < recipeEntryIndex; index++)
        {
            menu.Navigate(MenuInput.Down);
        }

        menu.Navigate(MenuInput.Confirm);

        Assert.Equal(new PlayerAction(PlayerActionKind.RefineItems, abilityId, Text: $"{recipeIndex}:0", Quantity: 1), Assert.Single(actions));
        Assert.Equal("ability-recipes", menu.ScreenId);
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == recipeId);
        Assert.Equal(cards.Cards, state.CardInventory!.Cards);
        Assert.Equal(cards.ObtainedRareCards, state.CardInventory.ObtainedRareCards);
        Assert.Equal(owned, state.CardInventory.AvailableCount(recipe.Ingredient));
        Assert.Equal(recipe.OutputCount, state.Economy!.Items.Single(stock => stock.ItemId == recipe.Output).Count);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("ability", menu.ScreenId);
        Assert.Contains(menu.Entries, entry => entry.Id == $"native-refinement-{abilityId}" && entry.Label == abilityName);
    }

    [Fact]
    public void GuestCardOnceUsesTheLearnedCardModMenuAndIssuesFf7Potion()
    {
        using GameAssets assets = InstalledAssets();
        GameState state = EmptyState(assets);
        NativeRefinementDefinitions definitions = assets.ReadNativeRefinementDefinitions();
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        CrossoverCardKey key = new(282);
        CrossoverCardDefinition card = new("Guest monster", 3, 5, 6, 8, 4, TripleTriadElement.Earth, new(true, 0, 1, 2));
        state = state with { CardInventory = state.CardInventory!.AcquireCrossoverCard(key, card, out _), GameplayPreferences = state.GameplayPreferences with { CardModOnce = true } };
        Ff7InventorySlot[] ff7 = [];
        int accepted = 0;
        MenuController menu = new(() =>
        {
            MenuData data = LiveMenuData.Build(state, catalog: catalog);
            NativeRefinementMenuProjection.Augment(data, state, definitions, catalog);
            NativeRefinementMenuProjection.AugmentCrossoverCards(data, state, catalog, ff7, id => id == 0 ? "Potion" : null);
            Assert.Contains(data.Cards, entry => entry.NativeId == key.MatchId && entry.RefinementItemName == "Potion (FFVII)");
            return data;
        }, action =>
        {
            Assert.True(NativeRefinementMenuProjection.TryCrossoverCardAction(action, out CrossoverCardKey selected, out int batches));
            Assert.Equal(key, selected);
            Assert.Equal(1, batches);
            Assert.True(CrossoverCards.TryRefine(state.CardInventory!, state.Economy!, ff7, selected, true, batches, out NativeCardInventory cards, out NativeEconomy economy, out Ff7InventorySlot[]? host));
            state = state with { CardInventory = cards, Economy = economy };
            ff7 = Assert.IsType<Ff7InventorySlot[]>(host);
            accepted++;
        });
        menu.Open("ability");
        int index = menu.Entries.ToList().FindIndex(entry => entry.Id == "native-refinement-115");
        Assert.True(index >= 0);
        for (int step = 0; step < index; step++)
        {
            menu.Navigate(MenuInput.Down);
        }
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("ability-recipes", menu.ScreenId);
        Assert.Equal($"native-refine-115-{key.MatchId}", Assert.Single(menu.Entries).Id);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(1, accepted);
        Assert.Empty(menu.Entries);
        Assert.Equal(1, state.CardInventory!.CrossoverCardCount(key));
        Assert.Equal(2, Ff7NativeInventory.Quantity(ff7, 0));
        Assert.DoesNotContain(state.Economy!.Items, item => item.Count > 0);
    }

    [Fact]
    public void MagicOwnedOnlyByUnavailableCharacterDoesNotExposeRecipe()
    {
        using GameAssets assets = InstalledAssets();
        GameState state = EmptyState(assets);
        NativeRefinementDefinitions definitions = assets.ReadNativeRefinementDefinitions();
        (int abilityId, int recipeIndex, NativeRefinementRecipe recipe) = FirstRecipe(definitions, 2);
        state = state with { CharacterVitals = state.CharacterVitals!.WithMemberFlags(7, false) };
        state.CharacterVitals.Records[7].MagicInventory[0] = new(recipe.Ingredient, 5);

        Assert.DoesNotContain(Project(assets, state, definitions).Recipes, entry => entry.NativeAbility == abilityId && entry.NativeRecipeIndex == recipeIndex);

        state.CharacterVitals.Records[0].MagicInventory[0] = new(recipe.Ingredient, 1);
        MenuRecipe projected = Assert.Single(Project(assets, state, definitions).Recipes, entry => entry.NativeAbility == abilityId && entry.NativeRecipeIndex == recipeIndex);
        Assert.Equal(1, projected.IngredientStock);
        Assert.DoesNotContain("character-7", projected.ResultStockByCharacter.Keys);
    }

    [Theory]
    [InlineData(false, 7)]
    [InlineData(true, 3)]
    public void MagicStockCountsEachInventoryBankOnce(bool shared, int expected)
    {
        using GameAssets assets = InstalledAssets();
        GameState state = EmptyState(assets);
        NativeRefinementDefinitions definitions = assets.ReadNativeRefinementDefinitions();
        (int abilityId, int recipeIndex, NativeRefinementRecipe recipe) = FirstRecipe(definitions, 2);
        state = state with { CharacterVitals = state.CharacterVitals!.WithMemberFlags(1, true) };
        state.CharacterVitals.Records[0].MagicInventory[0] = new(recipe.Ingredient, 3);
        state.CharacterVitals.Records[1].MagicInventory[0] = new(recipe.Ingredient, 4);
        state.CharacterVitals.Records[0].MagicInventory[1] = new(recipe.Output, 7);
        state.CharacterVitals.Records[1].MagicInventory[1] = new(recipe.Output, 11);
        if (shared)
        {
            NativeCharacterVitals vitals = state.CharacterVitals;
            state = state with { CharacterVitals = vitals with { MagicSystem = vitals.MagicSystem with { SharedMagicStock = true } } };
        }

        MenuRecipe projected = Assert.Single(Project(assets, state, definitions).Recipes, entry => entry.NativeAbility == abilityId && entry.NativeRecipeIndex == recipeIndex);

        Assert.Equal(expected, projected.IngredientStock);
        Assert.Equal(shared ? 7 : 18, projected.ResultStock);
        if (shared)
        {
            Assert.Empty(projected.ResultStockByCharacter);
        }
        else
        {
            Assert.Equal(7, projected.ResultStockByCharacter["character-0"]);
            Assert.Equal(11, projected.ResultStockByCharacter["character-1"]);
            Assert.All(projected.ResultStockByCharacter.Where(pair => pair.Key is not "character-0" and not "character-1"), pair => Assert.Equal(0, pair.Value));
        }
    }

    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_DIR")]
    public void DuplicateMagicSlotsUseTheFirstStockInMenusAndRefinement(string installationVariable)
    {
        string? directory = Environment.GetEnvironmentVariable(installationVariable);
        Assert.SkipUnless(Directory.Exists(directory), $"Set {installationVariable} to an installed game directory.");
        using GameAssets assets = new(directory!);
        GameState state = EmptyState(assets);
        NativeRefinementDefinitions definitions = assets.ReadNativeRefinementDefinitions();
        (int abilityId, int recipeIndex, NativeRefinementRecipe recipe) = FirstRecipe(definitions, 2);
        NativeCharacterVitals vitals = state.CharacterVitals!;
        byte input = recipe.IngredientCount;
        NativeMagicStock[] inventory = vitals.Records[0].MagicInventory;
        inventory[5] = new(recipe.Ingredient, input);
        inventory[8] = new(recipe.Ingredient, 30);
        inventory[13] = new(recipe.Output, 4);
        inventory[17] = new(recipe.Output, 100);
        vitals.Records[0].Junction.MagicJunctions[0] = recipe.Ingredient;
        vitals.Records[4].MagicInventory[5] = new(recipe.Output, 4);
        vitals.Records[4].MagicInventory[17] = new(recipe.Output, 100);
        string before = JsonSerializer.Serialize(state);

        MenuRecipe projected = Assert.Single(Project(assets, state, definitions).Recipes, entry => entry.NativeAbility == abilityId && entry.NativeRecipeIndex == recipeIndex);
        Assert.Equal(input, projected.IngredientStock);
        Assert.Equal(4, projected.ResultStockByCharacter["character-0"]);
        Assert.Equal(1, projected.MaximumBatches[0]);
        Assert.Equal(before, JsonSerializer.Serialize(state));

        NativeRefinementResult result = definitions.Refine(vitals, state.Economy!, state.CardInventory, abilityId, recipeIndex, 0, 1);
        NativeCharacterVital refined = result.Vitals.Records[0];
        Assert.Equal(new NativeMagicStock(0, 0), refined.MagicInventory[5]);
        Assert.Equal(inventory[8], refined.MagicInventory[8]);
        Assert.Equal(new NativeMagicStock(recipe.Output, (byte)(4 + recipe.OutputCount)), refined.MagicInventory[13]);
        Assert.Equal(inventory[17], refined.MagicInventory[17]);
        Assert.Equal(30, result.Vitals.GetMagicCount(0, recipe.Ingredient));
        Assert.Equal(0, refined.Junction.MagicJunctions[0]);
        Assert.Equal(vitals.Records[4].MagicInventory, result.Vitals.Records[4].MagicInventory);
        Assert.Equal(before, JsonSerializer.Serialize(state));
    }

    private static GameState EmptyState(GameAssets assets)
    {
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().DeepCopy();
        for (int id = 0; id < vitals.GuardianForces.Length; id++)
        {
            vitals.GuardianForces[id] = vitals.GuardianForces[id] with { Flags = 0 };
        }
        vitals.GuardianForces[0] = vitals.GuardianForces[0] with { Flags = 1, LearnedBank = new(0, ((1UL << 19) - 1) << 33) };
        foreach (NativeCharacterVital record in vitals.Records)
        {
            Array.Fill(record.MagicInventory, new NativeMagicStock(0, 0));
        }
        NativeEconomy economy = assets.ReadNewGameEconomy().DeepCopy();
        Array.Fill(economy.Items, new NativeItemStock(0, 0));
        return new GameState { CharacterVitals = vitals, Economy = economy, CardInventory = NativeCardInventory.CreateNewGame() };
    }

    private static (int AbilityId, int RecipeIndex, NativeRefinementRecipe Recipe) FirstRecipe(NativeRefinementDefinitions definitions, int kind)
    {
        int abilityId = Enumerable.Range(97, 19).First(id => definitions.Abilities[id - 92].Kind == kind);
        NativeRefinementAbility ability = definitions.Abilities[abilityId - 92];
        int recipeIndex = Enumerable.Range(ability.First, ability.Last - ability.First + 1).First(index => definitions.Recipe(abilityId, index) is { Ingredient: > 0 } recipe && recipe.Ingredient != recipe.Output);
        return (abilityId, recipeIndex, definitions.Recipe(abilityId, recipeIndex));
    }

    private static MenuData Project(GameAssets assets, GameState state, NativeRefinementDefinitions definitions)
    {
        MenuData data = new();
        NativeRefinementMenuProjection.Augment(data, state, definitions, LiveMenuCatalog.ReadInstalled(assets));
        return data;
    }

    private static GameAssets InstalledAssets()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed original refinement resources are required.");
        return new GameAssets(directory);
    }
}
