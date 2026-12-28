using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed record WorldTitleGraphic(UnityTexture2D Text, UnityTexture2D Shadow);

public sealed partial class Ff9Resources
{
    private readonly Dictionary<string, UnityTexture2D> interfaceGraphics = new(StringComparer.Ordinal);

    public WorldTitleGraphic ReadWorldTitle(int index)
    {
        string region = index switch
        {
            0 => "mist",
            1 => "outer",
            2 => "forgotten",
            3 => "lost",
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
        string language = Language == "UK" ? "us" : Language.ToLowerInvariant();
        string prefix = $"title_world_{region}";
        return new WorldTitleGraphic(ReadInterfaceGraphic($"{prefix}_{language}"), ReadInterfaceGraphic($"{prefix}_shadow_{language}"));
    }

    public UnityTexture2D ReadWorldMap(bool expanded) => ReadInterfaceGraphic(expanded ? "world_map_full_all" : "world_map_full_mistcontinent");

    private UnityTexture2D ReadInterfaceGraphic(string name, UnityAssetSet? links = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (interfaceGraphics.TryGetValue(name, out UnityTexture2D? graphic))
        {
            return graphic;
        }

        // The default sprites referenced by the HUD live with the shared scene assets.
        foreach (string fileName in new[] { "resources.assets", "sharedassets2.assets" })
        {
            UnityArchive file = Archive(Path.Combine(data, fileName));
            foreach (UnityObject item in file.Objects.Values)
            {
                if (item.ClassId != 213 || file.ReadName(item) != name)
                {
                    continue;
                }

                graphic = file.ReadStandaloneSprite(item, links);
                interfaceGraphics.Add(name, graphic);
                return graphic;
            }
        }
        throw new FileNotFoundException($"Missing interface sprite {name}.");
    }
}
