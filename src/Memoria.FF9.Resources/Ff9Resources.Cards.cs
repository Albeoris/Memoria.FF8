using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public enum CardAtlas
{
    QuadMistInterface,
    QuadMistCards,
    QuadMistText,
    EndgameCards,
    EndgameText
}

public sealed partial class Ff9Resources
{
    private QuadMistDecks? quadMist;

    public QuadMistDecks QuadMist => quadMist ??= ReadQuadMist();

    private QuadMistDecks ReadQuadMist()
    {
        UnityArchive embedded = Archive(Path.Combine(data, "resources.assets"));
        byte[] Table(string file) => ReadBytes(embedded, $"embeddedasset/quadmist/minigame_{file}_address");
        return new QuadMistDecks(Table("card_data"), Table("card_level"), Table("stage"));
    }

    public UnityTexturePacker ReadCardAtlas(CardAtlas sheet)
    {
        string name = sheet switch
        {
            CardAtlas.QuadMistInterface => "quadmist_image0",
            CardAtlas.QuadMistCards => "quadmist_image1",
            CardAtlas.QuadMistText => $"quadmist_text_{Language.ToLowerInvariant()}",
            CardAtlas.EndgameCards => "card_image",
            CardAtlas.EndgameText => "card_text_us",
            _ => throw new ArgumentOutOfRangeException(nameof(sheet))
        };
        string directory = sheet is CardAtlas.EndgameCards or CardAtlas.EndgameText ? "endgame" : "quadmist/atlas";
        string key = $"embeddedasset/{directory}/{name}";

        // Some resource paths refer to both a TextAsset and a Texture2D. Other textures are scene dependencies.
        UnityArchive embedded = Archive(Path.Combine(data, "resources.assets"));
        UnityObject? manifest = embedded.Entries.FirstOrDefault(pair => pair.Value.ClassId == UnityObject.TextAsset && pair.Key == key).Value;
        if (manifest == null)
        {
            throw new FileNotFoundException($"Missing card atlas layout '{name}'.");
        }
        foreach (string fileName in new[] { "resources.assets", "sharedassets2.assets" })
        {
            UnityArchive source = Archive(Path.Combine(data, fileName));
            foreach (UnityObject item in source.Objects.Values)
            {
                if (item.ClassId == UnityObject.Texture2D && source.ReadName(item) == name)
                {
                    return UnityTexturePacker.Read(source.ReadTexture2D(item), embedded.ReadTextAsset(manifest));
                }
            }
        }
        throw new FileNotFoundException($"Missing card atlas texture '{name}'.");
    }
}
