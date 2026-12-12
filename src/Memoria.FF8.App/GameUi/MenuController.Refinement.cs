using System.Globalization;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private string _refinementAbilityId = "";

    internal string RefinementAbility => RefinementChoices().FirstOrDefault(ability => ability.Id == _refinementAbilityId).Label ?? Recipe?.Ability ?? "";

    private string CurrentRefinementAbilityId => _refinementAbilityId.Length > 0 ? _refinementAbilityId : Recipe is { } selected ? RefinementAbilityId(selected) : "";

    private static string RefinementAbilityId(int id) => "native-refinement-" + id.ToString(CultureInfo.InvariantCulture);

    private static string RefinementAbilityId(MenuRecipe recipe) => recipe.NativeAbility is int id ? RefinementAbilityId(id) : recipe.Ability;

    private IEnumerable<(string Id, string Label)> RefinementChoices()
    {
        return Data.RefinementAbilities.Select(ability => (Id: RefinementAbilityId(ability.Key), Label: ability.Value))
            .Concat(Data.Recipes.Select(recipe => (Id: RefinementAbilityId(recipe), Label: recipe.Ability)))
            .DistinctBy(ability => ability.Id);
    }

    internal IReadOnlyList<MenuEntry> RefinementAbilities()
    {
        return RefinementChoices().Select(ability => new MenuEntry(ability.Id, ability.Label, SystemText("ui.refinementabilities.entry.help.select.an.item.to.refine", "Select an item to refine."), "ability-recipes", new MenuAction("select-refinement-ability", ability.Id))).ToArray();
    }

    internal IReadOnlyList<MenuEntry> RefinementRecipes()
    {
        string abilityId = CurrentRefinementAbilityId;
        return Data.Recipes.Where(recipe => RefinementAbilityId(recipe) == abilityId && !(recipe.CardModOnce && recipe.CardAlreadyRefined)).Select(recipe =>
        {
            bool available = IsDemo || recipe.MaximumBatches.Values.Any(maximum => maximum > 0);
            string help = available ? recipe.CardModOnce ? FormatSystemText("ui.refinementrecipes.help.receive.cards.are.kept.this.card.can.be", "Receive {0} {1}. Cards are kept; this card can be refined once per game.", recipe.ResultQuantity, recipe.ResultName) : SystemText("ui.refinementrecipes.help.select.an.item.to.refine", "Select an item to refine.") : SystemText("ui.refinementrecipes.help.not.enough.ingredients.or.no.room.for.the", "Not enough ingredients or no room for the result.");
            bool once = !IsDemo && recipe.CardModOnce && recipe.NativeAbility.HasValue && recipe.NativeRecipeIndex.HasValue;
            MenuAction action = once ? new MenuAction("native-refine", $"{recipe.NativeAbility}:{recipe.NativeRecipeIndex}", "0", "1") : new MenuAction("select-recipe", recipe.Id);
            return new MenuEntry(recipe.Id, recipe.IngredientName ?? recipe.IngredientId, help, once ? null : !IsDemo && !Data.SharedMagicStock && recipe.NativeKind is 0 or 2 ? "ability-refine-target" : "ability-refine", action, available);
        }).OrderByDescending(entry => entry.Enabled).ToArray();
    }

    internal IReadOnlyList<MenuEntry> RefinementRecipients()
    {
        if (Recipe is not { } recipe)
        {
            return [];
        }
        return Data.Characters.Select(character =>
        {
            int row = RefinementCharacterRow(character.Id);
            int stock = RefinementCharacterStock(recipe, character.Id);
            bool available = recipe.MaximumBatches.GetValueOrDefault(row) > 0;
            return new MenuEntry(character.Id, $"{character.Name}  {stock}/100", available ? SystemText("refinement.recipient.help", "Choose who receives the refined magic.") : SystemText("ui.refinementrecipes.help.not.enough.ingredients.or.no.room.for.the", "Not enough ingredients or no room for the result."), "ability-refine", new MenuAction("select-refinement-target", character.Id), available);
        }).ToArray();
    }

    internal static int RefinementCharacterRow(string id)
    {
        return id.StartsWith("character-", StringComparison.Ordinal) && int.TryParse(id.AsSpan(10), NumberStyles.None, CultureInfo.InvariantCulture, out int row) ? row : -1;
    }

    private MenuRecipe? HighlightedRefinementRecipe => ScreenId == "ability-recipes" ? Data.Recipes.FirstOrDefault(recipe => recipe.Id == SelectedEntry?.Id) : Recipe;

    private string RefinementStock(MenuRecipe recipe)
    {
        if (ScreenId == "ability-refine" && recipe.NativeKind == 2 && !Data.SharedMagicStock)
        {
            return RefinementMagicStock(recipe.IngredientId, Character?.Id ?? "").ToString(CultureInfo.InvariantCulture);
        }
        int? stock = recipe.IngredientStock ?? (recipe.NativeKind == 4 ? Data.Cards.FirstOrDefault(card => card.Id == recipe.IngredientId)?.Quantity : Data.Items.FirstOrDefault(item => item.Id == recipe.IngredientId)?.Quantity);
        return stock?.ToString(CultureInfo.InvariantCulture) ?? "";
    }

    private int RefinementResultStock(MenuRecipe recipe)
    {
        if (ScreenId == "ability-refine" && recipe.NativeKind is 0 or 2 && !Data.SharedMagicStock)
        {
            return RefinementCharacterStock(recipe, Character?.Id ?? "");
        }
        if (recipe.ResultStock is { } stock)
        {
            return stock;
        }
        return recipe.NativeKind is 0 or 2
            ? Data.Magic.Where(magic => magic.Id == recipe.ResultId && (!Data.SharedMagicStock || magic.CharacterId == Data.Characters.FirstOrDefault()?.Id)).Sum(magic => magic.Quantity)
            : Data.Items.FirstOrDefault(item => item.Id == recipe.ResultId)?.Quantity ?? 0;
    }

    private int RefinementCharacterStock(MenuRecipe recipe, string id) => recipe.ResultStockByCharacter.GetValueOrDefault(id, RefinementMagicStock(recipe.ResultId, id));

    private int RefinementMagicStock(string id, string character)
    {
        int? spell = id.StartsWith("magic-", StringComparison.Ordinal) && int.TryParse(id.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out int native) ? native : null;
        return Data.Magic.FirstOrDefault(magic => magic.CharacterId == character && (magic.Id == id || spell.HasValue && magic.SpellId == spell))?.Quantity ?? 0;
    }

    private string[] RefinementResultOwners(MenuRecipe recipe)
    {
        if (Data.SharedMagicStock || recipe.NativeKind is not (0 or 2))
        {
            return [];
        }
        return Data.Characters.Select(character => $"{character.Name} - {RefinementCharacterStock(recipe, character.Id)}").ToArray();
    }
}
