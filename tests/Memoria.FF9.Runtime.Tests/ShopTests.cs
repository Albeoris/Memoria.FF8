using System.Buffers.Binary;
using System.Text.Json;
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
        GameProgress synthesis = new() { Gil = 80 };
        synthesis.AddItem(2, 4);
        synthesis.AddItem(5, 1);
        Require(recipe.Trade(synthesis, 2) && synthesis.Gil == 0, "synthesize two items from a complete stack");
        synthesis.AddItem(7, 1);
        Require(synthesis.Inventory.Keys.SequenceEqual([7, 5, 8]) && synthesis.ItemCount(8) == 2, "the next pickup fills the ingredient slot after synthesis");
        GameProgress slots = new();
        foreach (int id in new[] { 5, 6, 8, 2 })
        {
            slots.AddItem(id, 1);
        }
        slots.RemoveItem(5, 1);
        slots.RemoveItem(8, 1);
        GameProgress restored = JsonSerializer.Deserialize<GameProgress>(JsonSerializer.Serialize(slots))!;
        foreach (GameProgress bag in new[] { slots, restored })
        {
            bag.AddItem(2, 1);
            bag.AddItem(8, 1);
            bag.AddItem(7, 1);
            Require(bag.Inventory.Keys.SequenceEqual([8, 6, 7, 2]) && bag.ItemCount(2) == 2, "restore first free slot and refill an existing stack in place");
        }
        if (root == null)
        {
            return;
        }

        using Ff9Resources resources = new(root);
        CheckTravelBudget(resources);
        PartyCatalog catalog = resources.Party;
        restored.RemoveItem(6, 1);
        ShopMenu selling = new() { Selling = true };
        Require(selling.Offers(catalog, restored).Select(offer => offer.Item).SequenceEqual([8, 7, 2]), "sales follow occupied inventory slots after loading");
        Require(catalog.Shops.Length == 32 && catalog.Recipes.Length == 64, "installed shop tables");
        Require(resources.ItemNames.Count >= 255 && resources.ItemHelp.Count >= 255, "localized item banks");
        GameProgress roster = new();
        PartyState.Initialize(catalog, roster);
        for (int id = 0; id < 40; id++)
        {
            ShopMenu menu = ShopMenu.Open(id, catalog);
            Require(menu.ChoosingMode == (id < 32), "ordinary and synthesis shop entry");
            foreach (ShopOffer offer in menu.Offers(catalog, progress))
            {
                Require(offer.Item < 255 && offer.Price >= 0 && offer.Ingredients.All(i => i < 255), "shop item references");
                int slot = offer.EquipmentSlot(catalog);
                foreach (PartyMember member in roster.Party.Members)
                {
                    int[] equipment = member.Equipment.ToArray();
                    var comparison = offer.Compare(catalog, member);
                    Require(equipment.SequenceEqual(member.Equipment), "shop preview leaves actual equipment alone");
                    if (comparison is not { } values)
                    {
                        continue;
                    }
                    PartyMember preview = member.PreviewEquipment(catalog, slot, offer.Item, 0);
                    int Parameter(PartyMember hero) => slot switch
                    {
                        0 => hero.Attack,
                        1 => hero.MagicDefense,
                        2 => hero.Evasion,
                        3 => hero.Defense,
                        _ => 0
                    };
                    Require(values == (Parameter(member), Parameter(preview)), $"shop {id} preview of item {offer.Item} for member {member.Slot}");
                }
            }
        }

        Ff9Session game = Ff9Session.NewGame(resources);
        game.State.Shop = ShopMenu.Open(0, catalog);
        game.Progress.Gil = 5000;
        ShopOffer buy = game.State.Shop.Offers(catalog, game.Progress)[0];
        game.Progress.Inventory.Clear();
        int frame = game.State.Frame;
        List<int> cues = [];
        game.Sound += RecordCue;
        Press(0x20);
        Press(Ff9Session.ConfirmButton);
        Require(game.State.Shop.ChoosingMode && cues[^1] == 102, "empty inventory cannot open a sale");
        Press(0x80);
        Press(Ff9Session.ConfirmButton);
        Require(!game.State.Shop.ChoosingMode && game.State.Shop.Quantity == 0, "buy opens the list before accepting a quantity");
        Press(Ff9Session.SelectButton);
        Require(game.State.Shop.HelpVisible, "shop help opens");
        Press(Ff9Session.SelectButton);
        cues.Clear();
        Press(0x40);
        Press(0x10);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.CancelButton);
        Press(Ff9Session.ConfirmButton);
        Press(0x20);
        Require(cues.SequenceEqual([103, 103, 103, 101, 103, 103]), "one cue per list, quantity or cancel action");
        Require(game.State.Shop.Quantity == 2 && game.State.Frame == frame, "quantity selection suspends field scripts");
        game = Ff9Session.Restore(resources, game.Capture());
        game.Sound += RecordCue;
        cues.Clear();
        Press(Ff9Session.ConfirmButton);
        Require(game.Progress.ItemCount(buy.Item) == 2 && game.Progress.Gil == 5000 - 2 * buy.Price, "restored purchase charges once");
        Press(Ff9Session.CancelButton);
        Press(0x20);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Require(game.Progress.ItemCount(buy.Item) == 1 && game.Progress.Gil == 5000 - 2 * buy.Price + buy.Price / 2, "sale rounds down");
        Require(cues.SequenceEqual([1045, 101, 103, 103, 103, 1045]), "purchase, switch and sale feedback after restore");
        game.Progress.AddItem(253, 1);
        Press(0x20);
        Require(game.State.Shop!.Selling && game.State.Shop.Cursor == 1, "horizontal sale navigation stays in the inventory");
        Press(0x80);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        game = Ff9Session.Restore(resources, game.Capture());
        Press(Ff9Session.ConfirmButton);
        Require(game.State.Shop!.Offers(catalog, game.Progress)[0].Item == buy.Item && game.State.Shop.Quantity == 0, "a sold-out row stays in place and cannot be sold again");
        Press(Ff9Session.CancelButton);
        Press(0x80);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Require(game.State.Shop.SoldSlots.Count == 0 && game.Progress.ItemCount(buy.Item) == 1, "buying back removes the sold-out row");
        Press(Ff9Session.CancelButton);
        Press(Ff9Session.CancelButton);
        Require(game.State.Shop == null, "cancel from the shop commands closes the shop");

        game.State.Shop = ShopMenu.Open(catalog.Shops.Length, catalog);
        game.Sound += RecordCue;
        Require(!game.State.Shop.ChoosingMode, "synthesis opens directly on the recipes");
        ShopOffer[] offers = game.State.Shop.Offers(catalog, game.Progress);
        int index = Array.FindIndex(offers, o => o.Ingredients.Length == 2 && o.Ingredients[0] == o.Ingredients[1]);
        game.State.Shop.Cursor = index;
        ShopOffer mix = offers[index];
        game.Progress.Inventory.Clear();
        game.Progress.Gil = mix.Price;
        game.Progress.AddItem(mix.Ingredients[0], 1);
        game.Progress.AddItem(236, 1);
        Press(Ff9Session.ConfirmButton);
        Require(game.State.Shop.Quantity == 0, "missing second ingredient");
        Require(cues[^1] == 102, "unavailable recipe feedback");
        game.Progress.AddItem(mix.Ingredients[0], 1);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Require(game.Progress.Gil == 0 && game.Progress.ItemCount(mix.Ingredients[0]) == 0 && game.Progress.ItemCount(mix.Item) == 1, "synthesis inventory exchange");
        Require(cues[^1] == 1045, "synthesis complete feedback");
        game.Sound -= RecordCue;
        game = Ff9Session.Restore(resources, game.Capture());
        game.Progress.AddItem(238, 1);
        Require(selling.Offers(catalog, game.Progress).Select(offer => offer.Item).SequenceEqual([238, 236, mix.Item]), "a restored synthesis leaves the ingredient slot free ahead of the finished item");
        Ff9AutoPlayController controller = new(game);
        controller.Advance(2);
        Require(game.State.Shop == null && game.State.Frame > frame, "resume field execution after closing a shop");

        void RecordCue(FieldSound cue)
        {
            Require(cue.Command == 0xd000 && resources.FindAudio(Ff9SoundBank.Effect, cue.Id) != null, "installed shop sound");
            cues.Add(cue.Id);
        }

        void Press(int button)
        {
            game.Tick(new FieldInput(button));
            game.Tick();
        }
    }

    private static void CheckTravelBudget(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        game.Progress.Inventory.Clear();
        game.Progress.Gil = 5649;
        game.Progress.AddItem(240, 18);
        game.Progress.AddItem(253, 3);
        Visit(1054, 4700, 27);
        Require(game.Progress.ItemCount(236) == 40 && game.Progress.ItemCount(253) == 3 && game.Progress.Gil == 3649, "save the cost of redundant tents for the return through Cleyra");

        game = Ff9Session.NewGame(resources);
        game.Progress.Inventory.Clear();
        game.Progress.Gil = 4042;
        game.Progress.AddItem(236, 18);
        game.Progress.AddItem(240, 6);
        game.Progress.AddItem(253, 5);
        Visit(1104, 4860, 27);
        Require(game.Progress.ItemCount(236) == 60 && game.Progress.ItemCount(240) == 12 && game.Progress.Gil == 1042, "supplies leave enough gil for an Ice Staff");
        game = Ff9Session.Restore(resources, game.Capture());
        Visit(1106, 4860, 5);
        Require(game.Progress.ItemCount(72) == 1 && game.Progress.Gil == 1042 - resources.Party.Items[72].Price, "the next merchant can sell the reserved weapon after a save");

        game = Ff9Session.NewGame(resources);
        game.Progress.Inventory.Clear();
        game.Progress.Gil = 3250;
        Visit(1460, 6208, 28);
        Require(game.Progress.ItemCount(242) == 3 && game.Progress.ItemCount(240) == 4, "a partial budget buys essential items without waiting for a full stock");
        Visit(1456, 6208, 9);
        Require(game.Progress.ItemCount(4) == 1 && game.Progress.Gil == 50, "the village weapon purchase remains affordable");

        game = Ff9Session.NewGame(resources);
        game.Progress.Inventory.Clear();
        game.Progress.Gil = resources.Party.Items[4].Price + 3 * resources.Party.Items[242].Price + 20 * resources.Party.Items[240].Price + 12 * resources.Party.Items[237].Price;
        Visit(1460, 6208, 28);
        Require(game.Progress.ItemCount(240) == 20 && game.Progress.ItemCount(237) == 12 && game.Progress.Gil == resources.Party.Items[4].Price, "reserve feathers for both the mountain and the tree before buying extra healing items");

        foreach ((ushort scenario, int potions, int feathers, int tents) in new (ushort, int, int, int)[] { (11615, 18, 36, 3), (11660, 12, 32, 3), (11765, 15, 32, 7) })
        {
            game = Ff9Session.NewGame(resources, false);
            game.Progress.Inventory.Clear();
            // The second return caps the stack at 32 but still reserves
            // the price of 36 before spending the balance on Hi-Potions.
            int reserve = scenario == 11660 ? 4 * resources.Party.Items[240].Price : 0;
            game.Progress.Gil = reserve + potions * resources.Party.Items[237].Price + feathers * resources.Party.Items[240].Price + tents * resources.Party.Items[253].Price;
            Visit(2803, scenario, 30);
            Require(game.Progress.ItemCount(237) == potions && game.Progress.ItemCount(240) == feathers && game.Progress.ItemCount(253) == tents, $"leave room for revival and camp supplies at Daguerreo during scenario {scenario}");
            Require(game.Progress.Gil == reserve, "preserve the unspent travel budget");
        }

        void Visit(int field, ushort scenario, int shop)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(game.Machine.Globals, scenario);
            game.ChangeField(field);
            game.State.Shop = ShopMenu.Open(shop, resources.Party);
            Ff9AutoPlayController controller = new(game);
            for (int tick = 0; tick < 512 && game.State.Shop != null; tick++)
            {
                game.Tick(controller.NextInput());
            }
            Require(game.State.Shop == null, $"the controller finished shopping on field {field}");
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
