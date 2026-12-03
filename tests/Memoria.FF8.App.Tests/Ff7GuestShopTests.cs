using System.Collections.Immutable;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7GuestShopTests
{
    [Fact]
    public void CallShopTradesFf8StockWithFf7GilAndRestoresBothOwners()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        using GameAssets assets = new(ff8Root!);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, false);
        NativeCharacterVitals characters = document.RestoreCharacterVitals(assets.ReadNewGameCharacterVitals());
        const uint shopAbilities = 0b1011;
        characters.GuardianForces[0] = characters.GuardianForces[0] with { Flags = 1, LearnedBank = new(0, (ulong)shopAbilities << (92 - 64)) };
        GameplaySaveProgression progress = document.Progression!;
        NativeMenuRandomState startRandom = NativeMenuRandomState.FromColdProcess();
        document = document with
        {
            Characters = GameplaySaveCharacters.Capture(characters),
            Progression = progress with { Collections = progress.Collections with { ShopHistory = new byte[400].ToImmutableArray().SetItem(16, 1) }, Clocks = progress.Clocks with { MenuRandom = startRandom } }
        };
        NativeShopDefinitions definitions = assets.ReadNativeShopDefinitions();
        const int item = 191;
        uint price = definitions.BuyPrice(item, shopAbilities);
        uint proceeds = definitions.SellPrice(item, shopAbilities);
        uint startingGil = price * 2 - 1;
        int originalStock = document.Economy.Items.Where(stock => stock.ItemId == item).Sum(stock => stock.Count);
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false);
        MenuController guest = OpenGuestMenu(scene, batch, installation, ff8Root!, document, startingGil);
        string fieldLocation = guest.Data.Location;
        Ff7Session session = scene.Session!;
        Choose(guest, "main", "ability");
        Choose(guest, "ability", "ability-95");
        Assert.Equal("0", Assert.Single(guest.Entries).Id);
        string vendorHeading = Assert.Single(guest.Data.CallableShops).Label;
        Choose(guest, "ability-call-shop", "0");
        Assert.Equal("shop", guest.ScreenId);
        Assert.Equal(fieldLocation, guest.Data.Location);
        Assert.Equal(vendorHeading, guest.Data.ShopHeading);
        Assert.Equal((long)startingGil, guest.Data.Currency);
        MenuItem offered = Assert.Single(guest.Data.Items, row => row.Id == $"item-{item}");
        Assert.Equal((int)price, offered.Price);
        Assert.Equal((int)proceeds, offered.SalePrice);

        CombinedSessionSave opened = scene.Capture();
        GameplaySaveComponentDocument openedGuest = CrossoverSaveAdapter.ReadFf8(opened);
        int calls = 2 * definitions.Catalogs[0].Count(entry => entry.ItemId != 0);
        Assert.Equal(startRandom.Advance(calls), openedGuest.Progression!.Clocks.MenuRandom);
        NativeShopHistory history = assets.ReadNewGameShopHistory() with { Bytes = document.Progression!.Collections.ShopHistory!.Value };
        Assert.Equal(history.Refresh(definitions, 0, shopAbilities).Bytes.ToArray(), openedGuest.Progression.Collections.ShopHistory!.Value.ToArray());
        guest.Execute(new("shop-buy", $"item-{item}", Value: "2"));
        Assert.Equal(startingGil, session.Progress.Gil);
        Assert.Equal(opened.Ff8Payload, scene.Capture().Ff8Payload);

        guest.Execute(new("shop-buy", $"item-{item}", Value: "1"));
        CombinedSessionSave bought = scene.Capture();
        Assert.Equal(startingGil - price, bought.Ff7!.Progress.Gil);
        Assert.Equal(originalStock + 1, CountStock(bought));
        guest.Execute(new("shop-sell", $"item-{item}", Value: "1"));
        CombinedSessionSave sold = scene.Capture();
        Assert.Equal(startingGil - price + proceeds, sold.Ff7!.Progress.Gil);
        Assert.Equal(originalStock, CountStock(sold));
        guest.Navigate(MenuInput.Cancel);
        Assert.Equal("ability-call-shop", guest.ScreenId);
        Assert.Equal(sold.Ff8Payload, scene.Capture().Ff8Payload);
        Assert.Equal(sold.Ff7.Progress.Gil, session.Progress.Gil);

        CombinedSessionSave restoredPurchase = RoundTrip(bought);
        Assert.Equal(startingGil - price, restoredPurchase.Ff7!.Progress.Gil);
        Assert.Equal(originalStock + 1, CountStock(restoredPurchase));
        CombinedSessionSave restored = RoundTrip(scene.Capture());
        Assert.Equal(sold.Ff7.Progress.Gil, restored.Ff7!.Progress.Gil);
        GameplaySaveEconomy restoredEconomy = CrossoverSaveAdapter.ReadFf8(restored).Economy;
        Assert.Equal((document.Economy.Gil, document.Economy.PastGil, document.Economy.EventBankGil, document.Economy.EventBankPastGil), (restoredEconomy.Gil, restoredEconomy.PastGil, restoredEconomy.EventBankGil, restoredEconomy.EventBankPastGil));
        Assert.Equal(originalStock, CountStock(restored));

        Choose(guest, "ability-call-shop", "0");
        guest.Execute(new("shop-buy", $"item-{item}", Value: "1"));
        Assert.Equal(originalStock + 1, CountStock(scene.Capture()));
        uint current = session.Progress.Gil;
        Assert.True(session.TryExchangeMenuGil(current, (long)uint.MaxValue - 1 - current));
        guest.InvalidateLiveData();
        Assert.Equal((long)uint.MaxValue - 1, guest.Data.Currency);
        guest.Execute(new("shop-sell", $"item-{item}", Value: "1"));
        CombinedSessionSave saturated = RoundTrip(scene.Capture());
        Assert.Equal(uint.MaxValue, saturated.Ff7!.Progress.Gil);
        Assert.Equal(originalStock, CountStock(saturated));

        guest.Back();
        Assert.Equal("ability-call-shop", guest.ScreenId);
        guest.Execute(new("call-shop-open", "0"));
        Assert.Equal("shop", guest.ScreenId);
        Choose(guest, "shop", "shop-buy");
        guest.Back();
        Assert.Equal("shop", guest.ScreenId);
        Assert.Contains("ability-shop-close", guest.Data.SupportedActions);
        guest.Close();
        Assert.False(guest.IsOpen);
        CombinedSessionSave closed = scene.Capture();
        guest.Execute(new("call-shop-open", "0"));
        Assert.Equal(closed.Ff8Payload, scene.Capture().Ff8Payload);
        guest.Open("ability-call-shop");
        Assert.Equal("0", Assert.Single(guest.Entries).Id);

        static int CountStock(CombinedSessionSave save) => CrossoverSaveAdapter.ReadFf8(save).Economy.Items.Where(stock => stock.ItemId == item).Sum(stock => stock.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void JunkShopRemodelRequiresFf7GilAndCommitsFf8MaterialsAndEquipment(bool affordable)
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        using GameAssets assets = new(ff8Root!);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, false);
        NativeCharacterVitals characters = document.RestoreCharacterVitals(assets.ReadNewGameCharacterVitals());
        characters.GuardianForces[0] = characters.GuardianForces[0] with { Flags = 1, LearnedBank = new(0, 1UL << (NativeShopMenuAbilities.JunkShop - 64)) };
        NativeWeaponRecipe recipe = assets.ReadNativeWeaponShopDefinitions().Recipes[1];
        NativeItemStock[] materials = recipe.Materials.Where(material => material.ItemId != 0).ToArray();
        NativeEconomy economy = document.Economy.Restore(assets.ReadNewGameEconomy());
        foreach (NativeItemStock material in materials)
        {
            economy = economy.AddItem(material.ItemId, material.Count, out _);
        }
        GameplaySaveProgression progress = document.Progression!;
        NativeWeaponRecipes recipes = assets.ReadNewGameWeaponRecipes();
        document = document with
        {
            Characters = GameplaySaveCharacters.Capture(characters),
            Economy = GameplaySaveEconomy.Capture(economy),
            Progression = progress with { Collections = progress.Collections with { Recipes = new(recipes.Bits | 2, recipes.ObtainedWeaponsBits, recipes.MagazineRecipeBits) } }
        };
        uint price = checked((uint)recipe.CostBase * 10);
        uint startingGil = affordable ? price : price - 1;
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false);
        MenuController guest = OpenGuestMenu(scene, batch, installation, ff8Root!, document, startingGil);
        Choose(guest, "main", "ability");
        Choose(guest, "ability", "ability-96");
        Assert.Equal("shop-junk", guest.ScreenId);
        Assert.Equal((long)startingGil, guest.Data.Currency);
        Choose(guest, "shop-junk", "character-0");
        MenuEntry offer = Assert.Single(guest.Entries, entry => entry.Id == "weapon-1");
        Assert.Equal(affordable, offer.Enabled);
        guest.SelectEntry("shop-junk", offer.Id, allowDisabled: !affordable);
        Assert.Equal(offer.Id, guest.SelectedEntry?.Id);
        guest.Navigate(MenuInput.Confirm);
        if (!affordable)
        {
            Assert.Equal(offer.DisabledReason ?? offer.Help, guest.Message);
        }
        CombinedSessionSave restored = RoundTrip(scene.Capture());
        GameplaySaveComponentDocument upgraded = CrossoverSaveAdapter.ReadFf8(restored);
        Assert.Equal(affordable ? startingGil - price : startingGil, restored.Ff7!.Progress.Gil);
        Assert.Equal(affordable ? (byte)1 : characters.Records[0].Weapon, upgraded.Characters.Records[0].Weapon);
        Assert.Equal(document.Economy.Gil, upgraded.Economy.Gil);
        foreach (NativeItemStock material in materials)
        {
            int previous = economy.Items.Where(item => item.ItemId == material.ItemId).Sum(item => item.Count);
            Assert.Equal(affordable ? previous - material.Count : previous, upgraded.Economy.Items.Where(item => item.ItemId == material.ItemId).Sum(item => item.Count));
        }
    }

    private static MenuController OpenGuestMenu(Ff7Scene scene, SpriteBatch batch, Ff7Installation installation, string ff8Root, GameplaySaveComponentDocument document, uint gil)
    {
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7SessionSave initial = original.Capture();
        CombinedSessionSave source = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff7,
            Ff7 = initial with { Progress = initial.Progress with { Gil = gil, Party = [0, 255, 255] } },
            Mappings = [new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, Ff7ModelAppearance.GeneralFieldProfileVersion)],
            MixedCombat = new(0)
        }, document);
        Ff7ProfileTestResources.Configure(scene, ff8Root);
        scene.ConfigureCharacterIdentity(ff8Root);
        scene.ConfigureSharedDialogueDefaults(batch, ff8Root, Path.Combine(TestResources.ArtifactDirectory, Guid.NewGuid().ToString("N")));
        scene.Continue(source);
        Ff7Session session = scene.Session!;
        FieldHostRequest request = new(1L << 40, session.Host.Process.Actors.First().Entity, 6, 0, new FieldMenuCommand(9, 0));
        Assert.True(session.Host.Execute(request).Completed);
        scene.Update(new GameTime(), default);
        MenuController ff7 = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        Choose(ff7, "main", "switch-party-menu");
        return Assert.IsType<MenuController>(scene.ActivePlayerMenu);
    }

    private static void Choose(MenuController menu, string screen, string id, bool allowDisabled = false)
    {
        menu.SelectEntry(screen, id, allowDisabled);
        menu.Navigate(MenuInput.Confirm);
    }

    private static CombinedSessionSave RoundTrip(CombinedSessionSave save)
    {
        using MemoryStream snapshot = new();
        CombinedSessionCodec.Write(snapshot, save);
        snapshot.Position = 0;
        return CombinedSessionCodec.Read(snapshot);
    }
}
