using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class ShopTests
{
    internal static void Run(string? root)
    {
        Require(FieldMessages.ReadList("[ENDN]one[ENDN][ENDN]three[ENDN]"u8).SequenceEqual(["", "one", "", "three"]), "sparse menu labels");
        GameProgress progress = new() { Gil = 110 };
        ShopOffer recipe = new(8, 40, [2, 2], false);
        progress.AddItem(2, 1);
        Require(recipe.Limit(progress) == 0, "two of one ingredient");
        progress.AddItem(2, 5);
        Require(recipe.Limit(progress) == 2, "limited by balance");
        progress.AddItem(8, 98);
        Require(recipe.Limit(progress) == 1, "limited by output stack");
        if (root == null)
        {
            return;
        }

        using Ff9Resources resources = new(root);
        PartyCatalog catalog = resources.Party;
        Require(catalog.Shops.Length == 32 && catalog.Recipes.Length == 64, "installed shop tables");
        Require(resources.ItemNames.Count >= 255 && resources.ItemHelp.Count >= 255, "localized item banks");
        for (int id = 0; id < 40; id++)
        {
            ShopMenu menu = new() { Shop = id };
            foreach (ShopOffer offer in menu.Offers(catalog, progress))
            {
                Require(offer.Item < 255 && offer.Price >= 0 && offer.Ingredients.All(i => i < 255), "shop item references");
            }
        }

        Ff9Session game = Ff9Session.NewGame(resources);
        game.State.Shop = new ShopMenu { Shop = 0 };
        game.Progress.Gil = 5000;
        ShopOffer buy = game.State.Shop.Offers(catalog, game.Progress)[0];
        game.Progress.Inventory.Clear();
        int frame = game.State.Frame;
        Press(Ff9Session.ConfirmButton);
        Press(0x20);
        Require(game.State.Shop.Quantity == 2 && game.State.Frame == frame, "quantity selection suspends field scripts");
        game = Ff9Session.Restore(resources, game.Capture());
        Press(Ff9Session.ConfirmButton);
        Require(game.Progress.ItemCount(buy.Item) == 2 && game.Progress.Gil == 5000 - 2 * buy.Price, "restored purchase charges once");
        Press(0x20);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Require(game.Progress.ItemCount(buy.Item) == 1 && game.Progress.Gil == 5000 - 2 * buy.Price + buy.Price / 2, "sale rounds down");

        game.State.Shop = new ShopMenu { Shop = catalog.Shops.Length };
        ShopOffer[] offers = game.State.Shop.Offers(catalog, game.Progress);
        int index = Array.FindIndex(offers, o => o.Ingredients.Length == 2 && o.Ingredients[0] == o.Ingredients[1]);
        game.State.Shop.Cursor = index;
        ShopOffer mix = offers[index];
        game.Progress.Inventory.Clear();
        game.Progress.Gil = mix.Price;
        game.Progress.AddItem(mix.Ingredients[0], 1);
        Press(Ff9Session.ConfirmButton);
        Require(game.State.Shop.Quantity == 0, "missing second ingredient");
        game.Progress.AddItem(mix.Ingredients[0], 1);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Require(game.Progress.Gil == 0 && game.Progress.ItemCount(mix.Ingredients[0]) == 0 && game.Progress.ItemCount(mix.Item) == 1, "synthesis inventory exchange");
        Ff9AutoPlayController controller = new(game);
        controller.Advance(2);
        Require(game.State.Shop == null && game.State.Frame > frame, "resume field execution after closing a shop");

        void Press(int button)
        {
            game.Tick(new FieldInput(button));
            game.Tick();
        }
    }

    private static void Require(bool value, string condition)
    {
        if (!value)
        {
            throw new InvalidOperationException($"Failed shop check for {condition}.");
        }
    }
}
