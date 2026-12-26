using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime.Tests;

public static partial class UnityTests
{
    private static void TestCardSheets()
    {
        UnityTexture2D texture = new("sheet", 2, 2, 4, 1, new byte[16]);
        byte[] sheet = """
            {
              "meta":{"image":"sheet.png","size":{"w":4,"h":4},"scale":"1"},
              "frames":{"test.png":{"frame":{"x":1,"y":1,"w":2,"h":2},"rotated":false,
                        "spriteSourceSize":{"x":1,"y":0,"w":2,"h":2},"sourceSize":{"w":4,"h":3}}}
            }
            """u8.ToArray();
        UnityTexturePacker atlas = UnityTexturePacker.Read(texture, sheet);
        Require(atlas.TexelRect("test.png") == new Vector4(0.5f, 0.5f, 1, 1) && atlas.Sprites["test.png"].Padding == new UnityInsets(1, 1, 0, 1), "imported atlas scale and trim");
        Expect<InvalidDataException>(() => UnityTexturePacker.Read(texture with { Height = 1 }, sheet));
        Expect<InvalidDataException>(() => UnityTexturePacker.Read(texture, sheet.AsMemory(0, 10)));
        Expect<InvalidDataException>(() => new QuadMistDecks([], [], []));
        byte[] levels = new byte[1024];
        levels[^1] = 100;
        Expect<InvalidDataException>(() => new QuadMistDecks(new byte[500], levels, new byte[512]));
    }

    private static void TestInstalledCards(Ff9Resources resources)
    {
        UnityTexturePacker text = resources.ReadCardAtlas(CardAtlas.QuadMistText);
        Require(text.Sprites.Count == (resources.Language == "US" ? 63 : 61) && text.Sprites.ContainsKey("arrow.png"), "localized card game text");
        if (resources.Language != "US")
        {
            return;
        }

        QuadMistDecks decks = resources.QuadMist;
        Require(decks.Cards.Count == 100 && decks.Cards[0] == new QuadMistCard(7, 0, 9, 4, 10), "card maximum stats");
        Require(decks.Stages[255] == new QuadMistStage(63, 0) && decks.Candidates(255)[15] == 92 && decks.Stages[3].Wisdom == 3, "opponent level and card slots");
        Require(resources.ReadCardAtlas(CardAtlas.QuadMistInterface).Sprites.Count == 115, "card game interface");
        UnityTexturePacker artwork = resources.ReadCardAtlas(CardAtlas.QuadMistCards);
        Require(artwork.Sprites.Count == decks.Cards.Count && Enumerable.Range(0, decks.Cards.Count).All(i => artwork.Sprites.ContainsKey($"card_{i:D2}.png")), "all card faces");
        Require(resources.ReadCardAtlas(CardAtlas.EndgameCards).Sprites.Count == 72, "endgame sheet");
        UnityTexturePacker endgame = resources.ReadCardAtlas(CardAtlas.EndgameText);
        Require(endgame.Sprites.Count == 10 && endgame.TexelRect("card_draw.png") == new Vector4(0, 111.5f, 326, 96), "downsampled endgame text texture");
    }
}
