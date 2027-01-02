using System.Globalization;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;

namespace Memoria.FF8;

internal static class Ff7ShopMenuProjection
{
    internal static MenuData Create(Ff7Session session, string location)
    {
        Ff7ShopState state = session.Shop ?? throw new InvalidOperationException("The shop view requires an active native shop.");
        Ff7ShopDefinition shop = session.ShopResources.Get(state.ShopId);
        MenuData data = new() { Location = location, Currency = session.Progress.Gil, ShowSeeDRank = false, SourceDescription = "Shop" };
        data.SupportedActions.UnionWith(["shop-buy", "shop-sell", "ff7-shop-exit"]);
        Dictionary<int, Ff7InventorySlot> inventory = Ff7NativeInventory.Normalize(session.Progress.Inventory).ToDictionary(slot => slot.ItemId);
        HashSet<int> stockItems = shop.Stock.Where(entry => entry.Kind == Ff7ShopStockKind.Item).Select(entry => entry.NativeId).ToHashSet();
        IEnumerable<Ff7ShopStockEntry> carried = inventory.Keys.Where(id => !stockItems.Contains(id)).Select(session.ShopResources.DescribeItem);
        foreach (Ff7ShopStockEntry item in shop.Stock.Concat(carried))
        {
            int id = item.NativeId;
            bool materia = item.Kind == Ff7ShopStockKind.Materia;
            bool inStock = materia || stockItems.Contains(id);
            Ff7InventorySlot? slot = materia ? null : inventory.GetValueOrDefault(id);
            int owned = materia ? session.Progress.Materia.Count(entry => entry.MateriaId == id) : slot?.Quantity ?? 0;
            data.Items.Add(new()
            {
                Id = materia ? MateriaId(id, -1) : ItemId(id),
                NativeItemSlot = slot?.NativeSlot,
                Name = item.Name,
                Description = item.Description,
                Quantity = owned,
                EquippedQuantity = !materia && id >= 128 ? Ff7NativeShopTransactions.EquippedCount(session.Progress, id) : null,
                Price = inStock ? checked((int)session.ShopUnitPrice(Ff7ShopTransactionKind.Buy, item.Kind, id)) : null,
                SalePrice = materia ? null : checked((int)session.ShopUnitPrice(Ff7ShopTransactionKind.Sell, item.Kind, id)),
                CanSell = !materia && item.CanSell,
                MaximumQuantity = inStock ? checked(owned + session.ShopMaximumQuantity(Ff7ShopTransactionKind.Buy, item.Kind, id)) : owned
            });
        }
        foreach (Ff7ShopMateriaEntry materia in session.ShopMateriaInventory)
        {
            string progress = session.EnemySkillCount(materia.MateriaId, materia.AbilityPoints) is int learned ? $"{learned}/24" : "AP " + materia.AbilityPoints.ToString(CultureInfo.InvariantCulture);
            data.Items.Add(new()
            {
                Id = MateriaId(materia.MateriaId, materia.NativeSlot),
                Name = materia.Name,
                Description = materia.Description + "  " + progress,
                Quantity = 1,
                SalePrice = checked((int)materia.SalePrice),
                MaximumQuantity = 1
            });
        }
        return data;
    }

    internal static bool IsMateria(MenuItem item) => item.Id.StartsWith("ff7-shop/materia/", StringComparison.Ordinal);

    internal static Ff7ShopTransaction Transaction(Ff7ShopState state, MenuAction action)
    {
        string[] parts = action.SubjectId.Split('/');
        if (action.Kind is not ("shop-buy" or "shop-sell") || parts.Length is < 3 or > 4 || parts[0] != "ff7-shop" || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int id) || !int.TryParse(action.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int quantity))
        {
            throw new InvalidDataException("The shop action does not identify a native stock row.");
        }
        Ff7ShopStockKind kind = parts[1] switch
        {
            "item" when parts.Length == 3 => Ff7ShopStockKind.Item,
            "materia" when parts.Length == 4 => Ff7ShopStockKind.Materia,
            _ => throw new InvalidDataException("The shop action has an invalid native stock namespace.")
        };
        int slot = -1;
        if (kind == Ff7ShopStockKind.Materia && !int.TryParse(parts[3], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out slot))
        {
            throw new InvalidDataException("The shop action has an invalid native materia slot.");
        }
        return new(state.NextTransactionId, action.Kind == "shop-buy" ? Ff7ShopTransactionKind.Buy : Ff7ShopTransactionKind.Sell, kind, id, quantity, slot);
    }

    private static string ItemId(int id) => "ff7-shop/item/" + id.ToString(CultureInfo.InvariantCulture);
    private static string MateriaId(int id, int slot) => "ff7-shop/materia/" + id.ToString(CultureInfo.InvariantCulture) + "/" + slot.ToString(CultureInfo.InvariantCulture);
}
