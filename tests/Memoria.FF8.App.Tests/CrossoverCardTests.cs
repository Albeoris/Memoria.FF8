using System.Text.Json;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverCardTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CardModCompletesOnlyWithTheFullOutputInItsOwnInventory(bool ff7)
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        NativeEconomy economy = assets.ReadNewGameEconomy();
        CrossoverCardKey key = new(282);
        ushort itemId = ff7 ? (ushort)0 : (ushort)1;
        CrossoverCardDefinition definition = new("Guest monster", 3, 5, 6, 8, 4, TripleTriadElement.Earth, new(ff7, itemId, 2, 3));
        NativeCardInventory original = NativeCardInventory.CreateNewGame();
        Assert.Null(JsonSerializer.Deserialize<NativeCardInventory>(JsonSerializer.Serialize(original))!.CrossoverCards);
        NativeCardInventory cards = original.AcquireCrossoverCard(key, definition, out int acquired).AcquireCrossoverCard(key, definition, out int acquiredSecond);
        Assert.Equal(0, acquired);
        Assert.Equal(0, acquiredSecond);
        cards = JsonSerializer.Deserialize<NativeCardInventory>(JsonSerializer.Serialize(cards))!;
        cards.Validate();
        Assert.Equal(original.Cards, cards.Cards);
        Assert.Equal(original.ObtainedRareCards, cards.ObtainedRareCards);
        Assert.Equal(definition, cards.CrossoverCards![key.EnemyId].Definition);
        Assert.Equal(2, cards.PlayableCount(key.MatchId));

        Ff7InventorySlot[] ff7Inventory = ff7 ? [new(itemId, 97)] : [new(0, 3)];
        if (!ff7)
        {
            economy = economy.AddItem(itemId, 98 - CrossoverCards.OutputStock(definition.Recipe, economy, null), out _);
        }
        Assert.False(CrossoverCards.TryRefine(cards, economy, ff7Inventory, key, false, 1, out NativeCardInventory rejected, out NativeEconomy rejectedEconomy, out Ff7InventorySlot[]? rejectedFf7));
        Assert.Same(cards, rejected);
        Assert.Same(economy, rejectedEconomy);
        Assert.Null(rejectedFf7);
        Ff7InventorySlot[] fullFf7 = Enumerable.Range(1, Ff7NativeInventory.SlotCount).Select(id => new Ff7InventorySlot(id, 1)).ToArray();
        if (ff7)
        {
            Assert.False(CrossoverCards.TryRefine(cards, economy, fullFf7, key, false, 1, out _, out _, out _));
        }
        ff7Inventory = [new(0, 1)];
        economy = assets.ReadNewGameEconomy();
        int before = CrossoverCards.OutputStock(definition.Recipe, economy, ff7Inventory);
        Assert.True(CrossoverCards.TryRefine(cards, economy, ff7Inventory, key, false, 1, out NativeCardInventory after, out NativeEconomy afterEconomy, out Ff7InventorySlot[]? afterFf7));
        Assert.Equal(0, after.PlayableCount(key.MatchId));
        Assert.Equal(before + 3, CrossoverCards.OutputStock(definition.Recipe, afterEconomy, afterFf7));
        Assert.Equal(ff7, afterFf7 is not null);
        if (ff7)
        {
            Assert.Same(economy, afterEconomy);
        }
        Assert.False(CrossoverCards.TryRefine(after, afterEconomy, afterFf7 ?? ff7Inventory, key, false, 1, out _, out _, out _));
        Assert.True(CrossoverCards.TryRefine(cards, economy, ff7Inventory, key, true, 1, out NativeCardInventory once, out _, out _));
        Assert.Equal(2, once.PlayableCount(key.MatchId));
        Assert.False(CrossoverCards.TryRefine(once, economy, ff7Inventory, key, true, 1, out _, out _, out _));
    }

    [Fact]
    public void FullCollectionStacksAndDirectTradeKeepExtendedOwnershipSeparate()
    {
        CrossoverCardKey key = new(282);
        CrossoverCardDefinition definition = new("Guest monster", 3, 5, 6, 8, 4, TripleTriadElement.Earth, new(true, 0, 1, 1));
        Assert.False((definition with { Recipe = definition.Recipe with { Quantity = 100 } }).IsValid);
        NativeCardInventory resident = NativeCardInventory.CreateNewGame().Acquire(0, out _).Acquire(1, out _);
        NativeCardInventory cards = resident;
        for (int copy = 0; copy < CrossoverCardKey.MaximumCopies; copy++)
        {
            cards = cards.AcquireCrossoverCard(key, definition, out int result);
            Assert.Equal(0, result);
        }
        Assert.Same(cards, cards.AcquireCrossoverCard(key, definition, out int full));
        Assert.Equal(-1, full);
        Assert.Equal(resident.Cards, cards.Cards);
        int[] player = [key.MatchId, 0];
        int[] opponent = [3, 4];
        TripleTriadTradeResult trade = TripleTriadTrade.Settle(cards, player, opponent, [1, 0, 0, 1], TripleTriadTradeRule.Direct, 10, [true, true, true, true]);
        Assert.Equal(CrossoverCardKey.MaximumCopies - 1, trade.Inventory.PlayableCount(key.MatchId));
        Assert.Equal(new[] { key.MatchId }, trade.LostCardIds);
        Assert.Equal(new[] { 3 }, trade.GainedCardIds);
        Assert.Equal(resident.AvailableCount(0), trade.Inventory.AvailableCount(0));
        Assert.Equal(resident.ObtainedRareCards, trade.Inventory.ObtainedRareCards);
        TripleTriadPreparedHand random = TripleTriadPreparation.SelectRandomHand(trade.Inventory, 1);
        Assert.Contains(key.MatchId, random.Cards);
        Assert.Equal(random.Cards, TripleTriadPreparation.SelectRandomHand(trade.Inventory, 1).Cards);
    }

    [Theory]
    [InlineData(18, "Mono Drive")]
    [InlineData(84, "Ark Dragon")]
    [InlineData(320, "Iron Man")]
    [InlineData(23, "Grashtrike")]
    [InlineData(117, "Grand Horn")]
    public void InstalledModelFitsTheSharedCardFace(int enemyId, string name)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7), "Select an original FFVII installation.");
        CrossoverCardKey key = new(enemyId);
        using CrossoverCardArtwork artwork = new(Ff7Installation.Discover(ff7!));
        PixelImage front = Assert.IsType<PixelImage>(artwork.Read(key));
        var painted = front.Pixels.Select((color, index) => (color, index)).Where(pair => pair.color.A > 0).Select(pair => (X: pair.index % front.Width, Y: pair.index / front.Width)).ToArray();
        Assert.True(painted.Length > 2500);
        Assert.InRange(painted.Min(pixel => pixel.X), 8, 200);
        Assert.InRange(painted.Max(pixel => pixel.X), 56, 248);
        Assert.InRange(painted.Min(pixel => pixel.Y), 58, 160);
        Assert.InRange(painted.Max(pixel => pixel.Y), 150, 244);
        using GameAssets assets = new(TestResources.GameDirectory);
        Ff7EnemyCollectibleCard authored = ReadInstalledCatalog().Enemies.Single(entry => entry.EnemyId == enemyId).Card!;
        Assert.Equal(name, authored.Name);
        CrossoverCardDefinition definition = new(authored.Name, authored.Level, authored.Top, authored.Right, authored.Bottom, authored.Left, Enum.Parse<TripleTriadElement>(authored.Element, ignoreCase: true), new(authored.Recipe.World == "ff7", authored.Recipe.ItemId, authored.Recipe.Cards, authored.Recipe.Quantity));
        MenuArtworkProvider provider = new(assets.GameDirectory, assets.Resources, readCrossoverCardArt: id => id == key.MatchId ? (definition, front) : null);
        PixelImage collection = provider.Read(new(UiImageKind.Card, key.MatchId));
        PixelImage deck = provider.Read(new(UiImageKind.CardFace, key.MatchId));
        PixelImage table = provider.Read(new(UiImageKind.CardFace, key.MatchId, 1));
        Assert.Same(collection, deck);
        Assert.NotEqual(deck[10, 10], table[10, 10]);
        var opaque = painted.First(pixel => front[pixel.X, pixel.Y].A == 255);
        Assert.Equal(deck[opaque.X, opaque.Y], table[opaque.X, opaque.Y]);
        PixelImage noInstalledArtwork = new MenuArtworkProvider(assets.GameDirectory, assets.Resources, readCrossoverCardArt: _ => (definition, null)).Read(new(UiImageKind.CardFace, key.MatchId));
        Assert.Equal(deck[34, 30], noInstalledArtwork[34, 30]);
        if (Environment.GetEnvironmentVariable("MEMORIA_TEST_RENDER_OUTPUT") is { Length: > 0 } output)
        {
            Directory.CreateDirectory(output);
            using SKBitmap bitmap = new(deck.Width, deck.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            bitmap.Pixels = deck.Pixels.Select(color => new SKColor(color.R, color.G, color.B, color.A)).ToArray();
            using SKData png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            using FileStream stream = File.Create(Path.Combine(output, $"{enemyId:D3}.png"));
            png.SaveTo(stream);
        }
    }

    [Fact]
    public void InstalledCatalogModelsRenderNonemptyFullBodyArt()
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7), "Select an original FFVII installation.");
        using CrossoverCardArtwork artwork = new(Ff7Installation.Discover(ff7!));
        Ff7EnemyExtensionDelta[] cards = ReadInstalledCatalog().Enemies.Where(entry => entry.Card is not null).ToArray();
        Assert.NotEmpty(cards);
        List<string> missing = [];
        foreach (Ff7EnemyExtensionDelta entry in cards)
        {
            PixelImage? image = artwork.Read(new(entry.EnemyId));
            if (image is null || !image.Pixels.Any(pixel => pixel.A > 0))
            {
                missing.Add($"{entry.EnemyId} {entry.Card!.Name}");
            }
        }
        Assert.True(missing.Count == 0, "Missing installed model card art: " + string.Join(", ", missing));
    }

    private static Ff7EnemyExtensionDocument ReadInstalledCatalog()
    {
        string file = Path.Combine(AppContext.BaseDirectory, "BundledMods", "Memoria", "FF7EnemyIntegration", "ff7", "gameplay", "enemy-extensions", "enemies.json");
        return Ff7EnemyExtensionDocument.Parse(File.ReadAllText(file));
    }
}
