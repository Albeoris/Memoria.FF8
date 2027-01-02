using System.Globalization;
using Memoria.FF7.Runtime;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private NativeShopTransaction? guestCalledShop;
    private NativeWeaponShopTransaction? guestWorkshop;

    private NativeMenuRules? GuestMenuRules => OriginGameplayResources?.GameplayPolicy.MenuRules;

    private string? GuestShopOwnerUnavailableReason(GameState state, int ability) => ability switch
    {
        NativeShopMenuAbilities.CallShop when state.ShopHistory is not null && state.MenuRandom is null => guestPlayerMenu!.SystemText("shop.guest.no-menu-random", "The suspended FFVIII save has no shop random state."),
        NativeShopMenuAbilities.JunkShop when state.WeaponRecipes is null => guestPlayerMenu!.SystemText("shop.guest.no-weapon-recipes", "The suspended FFVIII save has no weapon recipe records."),
        _ => null
    };

    private MenuData? ReadGuestShopMenuData(GameState state, IReadOnlyDictionary<int, string> names)
    {
        uint gil = Session!.Progress.Gil;
        LiveMenuCatalog catalog = guestMenuCatalog!;
        MenuData? data = guestCalledShop is { } shop ? NativeShopMenuProjection.Build(shop with { Gil = gil }, catalog)
            : guestWorkshop is { } workshop ? NativeWeaponShopMenuProjection.Build(workshop with { Gil = gil }, state.CharacterVitals, catalog, id => LiveMenuData.CharacterName(state, checked((byte)id), names, catalog))
            : null;
        if (guestWorkshop is not null && data is { Items.Count: 0 })
        {
            data.UnavailableReason = data.Characters.Count == 0
                ? guestPlayerMenu!.SystemText("shop.guest.no-weapon-characters", "No bound guests can use this Junk Shop.")
                : guestPlayerMenu!.SystemText("shop.guest.no-remodel-offers", "No weapon recipes are available for this character.");
        }
        data?.SupportedActions.Add("ability-shop-close");
        return data;
    }

    private bool ApplyGuestShopAction(MenuAction action, GameplaySaveComponentDocument document, GameState state)
    {
        switch (action.Kind)
        {
            case "call-shop-open":
                OpenGuestCalledShop(int.Parse(action.SubjectId, NumberStyles.None, CultureInfo.InvariantCulture), document, state);
                return true;
            case "junk-shop-open":
                OpenGuestWorkshop(document, state);
                return true;
            case "shop-buy" or "shop-sell" when guestCalledShop is { } shop:
                TradeGuestShopItems(action, document, state, shop);
                return true;
            case "weapon-character" or "weapon-remodel" when guestWorkshop is { } workshop:
                ApplyGuestWorkshopAction(action, document, state, workshop);
                return true;
            case "ability-shop-close":
                guestCalledShop = null;
                guestWorkshop = null;
                return true;
            default:
                return false;
        }
    }

    private void OpenGuestCalledShop(int catalog, GameplaySaveComponentDocument document, GameState state)
    {
        NativeCharacterVitals vitals = state.CharacterVitals!;
        if (guestCalledShop is not null || guestWorkshop is not null || state.ShopHistory is not { } history || state.MenuRandom is not { } random || !NativeShopMenuAbilities.CanUse(vitals, history, NativeShopMenuAbilities.CallShop, catalog, GuestMenuRules, includeAllVisitedCatalogs: true))
        {
            throw new InvalidOperationException("The selected FFVIII catalog is unavailable to Call Shop.");
        }
        NativeEconomy inventory = state.Economy!;
        var opened = NativeShopTransaction.Open(catalog, guestMenuAssets!.ReadNativeShopDefinitions(), inventory with { Gil = Session!.Progress.Gil }, vitals, history, random);
        GameplaySaveProgression progress = document.Progression!;
        GameplaySaveCollections collections = progress.Collections with { ShopHistory = opened.History.Bytes };
        PublishGuestMenuDocument(document with { Economy = CaptureGuestShopInventory(inventory, opened.Economy), Progression = progress with { Collections = collections, Clocks = progress.Clocks with { MenuRandom = opened.MenuRandom } } });
        guestCalledShop = opened.Shop;
    }

    private void TradeGuestShopItems(MenuAction action, GameplaySaveComponentDocument document, GameState state, NativeShopTransaction shop)
    {
        PlayerAction input = NativeShopMenuProjection.PurchaseAction(action);
        uint gil = Session!.Progress.Gil;
        NativeEconomy inventory = state.Economy!;
        NativeShopTransaction current = shop with { Counts = NativeShopTransaction.CreateCounts(inventory), Gil = gil };
        var trade = PrepareGuestShopTrade(current, input);
        if (trade is { } prepared)
        {
            NativeEconomy updated = prepared.Shop.Commit(inventory, NativeItemOrderAliases.From(state));
            if (TryPublishGuestEconomy(document with { Economy = CaptureGuestShopInventory(inventory, updated) }, gil, prepared.GilDelta))
            {
                guestCalledShop = prepared.Shop with { Gil = Session.Progress.Gil };
                return;
            }
        }
        guestPlayerMenu!.PresentActionRejection(guestPlayerMenu!.SystemText("shop.purchase.refused", "The shop cannot accept this transaction."));
    }

    internal static (NativeShopTransaction Shop, long GilDelta)? PrepareGuestShopTrade(NativeShopTransaction shop, PlayerAction action)
    {
        bool accepted;
        if (action.Quantity is not int quantity)
        {
            return null;
        }
        switch (action.Kind)
        {
            case PlayerActionKind.BuyShopItem:
                NativeShopTransaction bought = shop.Buy(action.Value, quantity, out accepted);
                return accepted ? (bought, (long)bought.Gil - shop.Gil) : null;
            case PlayerActionKind.SellShopItem:
                NativeShopTransaction sold = shop.Sell(action.Value, quantity, out accepted, out uint proceeds);
                return accepted ? (sold, proceeds) : null;
            default:
                throw new ArgumentException("Guest shop trade requires a native buy or sell action.", nameof(action));
        }
    }

    private void OpenGuestWorkshop(GameplaySaveComponentDocument document, GameState state)
    {
        NativeCharacterVitals vitals = state.CharacterVitals!;
        if (guestCalledShop is not null || guestWorkshop is not null || state.WeaponRecipes is not { } recipes || !NativeShopMenuAbilities.CanUse(vitals, state.ShopHistory, NativeShopMenuAbilities.JunkShop, rules: GuestMenuRules))
        {
            throw new InvalidOperationException("The FFVIII Junk Shop ability is unavailable.");
        }
        ushort boundCharacters = 0;
        foreach (CharacterAppearanceMapping mapping in envelope.Ff8GuestsInFf7)
        {
            int row = CrossoverGuestRecord.FindOriginalRow(vitals, mapping.AppearanceCharacter);
            if (row >= 0)
            {
                boundCharacters |= (ushort)(1 << row);
            }
        }
        NativeEconomy inventory = state.Economy!;
        var opened = NativeWeaponShopTransaction.Begin(null, guestMenuAssets!.ReadNativeWeaponShopDefinitions(), inventory with { Gil = Session!.Progress.Gil }, vitals, recipes, state.GameplayPreferences, state.BattleLoadouts, GuestMenuRules, allowedCharacterMask: boundCharacters);
        PublishGuestMenuDocument(CaptureGuestWorkshop(document, opened.Recipes) with { Characters = CaptureGuestMenuCharacters(document, opened.Vitals) });
        guestWorkshop = opened.Shop;
    }

    private void ApplyGuestWorkshopAction(MenuAction action, GameplaySaveComponentDocument document, GameState state, NativeWeaponShopTransaction shop)
    {
        PlayerAction input = NativeWeaponShopMenuProjection.PlayerAction(action);
        NativeWeaponRecipes recipes = state.WeaponRecipes ?? throw new InvalidDataException("The guest workshop lost its FFVIII recipe owner.");
        NativeEconomy inventory = state.Economy!;
        uint gil = Session!.Progress.Gil;
        NativeWeaponShopTransaction current = shop with { Counts = NativeShopTransaction.CreateCounts(inventory), Gil = gil };
        if (input.Kind == PlayerActionKind.SelectWeaponShopCharacter)
        {
            var selected = current.SelectCharacter(input.Value, recipes);
            PublishGuestMenuDocument(CaptureGuestWorkshop(document, selected.Recipes));
            guestWorkshop = selected.Shop;
            return;
        }
        var remodeled = current.Remodel(input.Value, state.CharacterVitals!, recipes, out bool accepted);
        if (accepted)
        {
            NativeEconomy updated = remodeled.Shop.Commit(inventory, NativeItemOrderAliases.From(state));
            GameplaySaveComponentDocument prepared = CaptureGuestWorkshop(document, remodeled.Recipes) with
            {
                Characters = CaptureGuestMenuCharacters(document, remodeled.Vitals),
                Economy = CaptureGuestShopInventory(inventory, updated),
                BattleLoadouts = current.RemodelLoadout(input.Value, remodeled.Vitals, state.BattleLoadouts)
            };
            if (TryPublishGuestEconomy(prepared, gil, (long)remodeled.Shop.Gil - gil))
            {
                guestWorkshop = remodeled.Shop with { Gil = Session.Progress.Gil };
                return;
            }
        }
        guestPlayerMenu!.SetActionSound(MenuSound.Error);
    }

    internal static GameplaySaveEconomy CaptureGuestShopInventory(NativeEconomy original, NativeEconomy updated)
    {
        return GameplaySaveEconomy.Capture(original with { Items = updated.Items, ItemOrder = updated.ItemOrder });
    }

    private static GameplaySaveComponentDocument CaptureGuestWorkshop(GameplaySaveComponentDocument document, NativeWeaponRecipes recipes)
    {
        GameplaySaveProgression progress = document.Progression!;
        GameplaySaveCollections collections = progress.Collections with { Recipes = new(recipes.Bits, recipes.ObtainedWeaponsBits, recipes.MagazineRecipeBits) };
        return document with { Progression = progress with { Collections = collections } };
    }
}
