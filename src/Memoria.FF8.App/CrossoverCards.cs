using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static class CrossoverCards
{
    public static IReadOnlyList<TripleTriadCard> MatchDefinitions(IReadOnlyList<TripleTriadCard> resident, NativeCardInventory inventory)
    {
        return inventory.CrossoverCards is { Count: > 0 } cards ? [.. resident, .. cards.Select(pair => pair.Value.Definition.MatchCard(new(pair.Key)))] : resident;
    }

    public static int TradePriority(CrossoverCardDefinition card) => card.Level * 11 + card.Top + card.Right + card.Bottom + card.Left;

    public static int OutputStock(CrossoverCardRecipe recipe, NativeEconomy economy, IReadOnlyList<Ff7InventorySlot>? ff7)
    {
        return recipe.Ff7 ? ff7 is null ? 0 : Ff7NativeInventory.Quantity(ff7, recipe.ItemId) : economy.Items.FirstOrDefault(item => item.ItemId == recipe.ItemId)?.Count ?? 0;
    }

    public static int MaximumBatches(CrossoverCardStock stock, bool once, NativeEconomy economy, IReadOnlyList<Ff7InventorySlot>? ff7)
    {
        if (once && stock.Refined)
        {
            return 0;
        }
        CrossoverCardRecipe recipe = stock.Definition.Recipe;
        int output = OutputStock(recipe, economy, ff7);
        bool room = recipe.Ff7 ? ff7 is not null && (ff7.Count < Ff7NativeInventory.SlotCount || ff7.Any(item => item.ItemId == recipe.ItemId)) : economy.Items.Any(item => item.ItemId == 0 || item.ItemId == recipe.ItemId);
        if (!room)
        {
            return 0;
        }
        int inputs = stock.Count / recipe.Cards;
        int outputs = ((recipe.Ff7 ? 99 : 100) - output) / recipe.Quantity;
        return Math.Max(0, Math.Min(once ? 1 : inputs, Math.Min(inputs, outputs)));
    }

    public static bool TryRefine(NativeCardInventory cards, NativeEconomy economy, IReadOnlyList<Ff7InventorySlot>? ff7, CrossoverCardKey key, bool once, int batches, out NativeCardInventory nextCards, out NativeEconomy nextEconomy, out Ff7InventorySlot[]? nextFf7, NativeItemOrderAliases? itemOrderAliases = null)
    {
        nextCards = cards;
        nextEconomy = economy;
        nextFf7 = null;
        if (batches < 1 || cards.CrossoverCards?.GetValueOrDefault(key.EnemyId) is not { } stock || batches > MaximumBatches(stock, once, economy, ff7))
        {
            return false;
        }
        CrossoverCardRecipe recipe = stock.Definition.Recipe;
        if (!cards.TrySpendCrossoverCard(key, batches * recipe.Cards, refine: true, keepCards: once, out NativeCardInventory refined))
        {
            return false;
        }
        int quantity = batches * recipe.Quantity;
        if (recipe.Ff7)
        {
            nextFf7 = Ff7NativeInventory.Acquire(ff7!, (ushort)(recipe.ItemId | quantity << 9));
        }
        else
        {
            nextEconomy = economy.AddItem(recipe.ItemId, quantity, out _).UpdateItemOrder(recipe.ItemId, itemOrderAliases);
        }
        nextCards = refined;
        return true;
    }
}
